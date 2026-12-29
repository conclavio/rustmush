using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Character;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace TacSim.World
{
    public enum BridgeHoloMode
    {
        Auto = 0,
        LocalBubble = 1,
        SolarSystem = 2
    }

    public enum ShipAlertLevel
    {
        Normal = 0,
        Caution = 1,
        RedAlert = 2
    }

    public sealed class BridgeHoloMarker : MonoBehaviour
    {
        public string TargetId = string.Empty;
        public string DisplayLabel = string.Empty;
        public bool IsSolarBody;
        public bool IsRock;
    }

    /// <summary>
    /// Builds and drives the walkable multi-deck ship interior
    /// (Airlock, Central Passage, Bridge, Crew Compartment, Cargo Hold, Engineering Access, and Dray-P Vehicle Bay)
    /// from crates/tacsim/content/units/*.json, with stairwell cutouts, normal-mapped URP bulkheads/decks/ceilings,
    /// panoramic Bridge canopy, live 3D Holo-Tank contacts, co-op crewmate avatars, and the Bridge Helm Couch.
    /// </summary>
    public sealed class ShipInteriorController : MonoBehaviour
    {
        public static readonly Vector3 ShipInteriorWorldOrigin = new Vector3(0f, 160f, 0f);

        public TacSimAssetCatalog Catalog;
        public Transform PlayerTransform;
        public ShipUnitTemplate Template { get; private set; }
        public string LoadedUnitId { get; private set; } = string.Empty;
        public Transform BridgeCameraAnchor { get; private set; }
        public Transform BridgeHoloCenter { get; private set; }
        public Transform HelmSeatStandSpot { get; private set; }
        public Transform HelmDismountSpot { get; private set; }
        public string ActiveCompartmentId { get; private set; } = "airlock";

        public event Action<WorldInteractable> OnInteractableTriggered;
        public event Action<ExitPortalTrigger, string, string> OnPortalCrossed;
        public event Action OnInteriorRebuilt;
        public event Action<string, bool> OnHoloContactClicked; // (contactOrRockId, isRock)
        public event Action<string> OnHoloPlanetClicked;        // (bodyOrPortId)
        public event Action<ShipAlertLevel> OnAlertLevelChanged;

        private readonly Dictionary<string, TextMeshPro> _gaugeDisplays = new Dictionary<string, TextMeshPro>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<string>> _gaugeLines = new Dictionary<string, List<string>>(StringComparer.Ordinal);
        private readonly Dictionary<string, GameObject> _crewActors = new Dictionary<string, GameObject>(StringComparer.Ordinal);
        private readonly Dictionary<string, CharacterVisualSpawner> _crewSpawners = new Dictionary<string, CharacterVisualSpawner>(StringComparer.Ordinal);
        private readonly Dictionary<string, TacSimAvatarProfile> _remotePlayerAvatars = new Dictionary<string, TacSimAvatarProfile>(StringComparer.Ordinal);
        private readonly Dictionary<string, string> _crewDisplayNames = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, Vector3> _crewTargetPositions = new Dictionary<string, Vector3>(StringComparer.Ordinal);
        private readonly Dictionary<string, WorldBillboard> _crewBillboards = new Dictionary<string, WorldBillboard>(StringComparer.Ordinal);
        private readonly List<BridgeHoloMarker> _holoClickNodes = new List<BridgeHoloMarker>();
        private Transform _crewActorsContainer;
        /// <summary>The compartment that each figure stands in, and the door it walks through first when it changed.</summary>
        private readonly Dictionary<string, string> _crewRooms = new Dictionary<string, string>(StringComparer.Ordinal);
        private readonly Dictionary<string, Vector3> _crewVia = new Dictionary<string, Vector3>(StringComparer.Ordinal);

        /// <summary>Who is in the compartments beside the player's own. Their figures stand there, and nothing can be done with them.</summary>
        public IReadOnlyList<MushRoomView> NextPeople { get; set; } = Array.Empty<MushRoomView>();

        private Transform _holotankBlipsRoot;
        private Transform _holotankTacticalOverlayRoot;
        private Transform _holotankCombatVfxRoot;
        private LineRenderer _holoWeaponBeamLine;
        private LineRenderer _holoPdcRingLine;
        private GameObject _holoImpactBurstSphere;
        private MeshRenderer _holoImpactBurstRenderer;
        private float _holoWeaponPulseRemainingSec;
        private float _holoWeaponPulseDurationSec = 1f;
        private float _holoPdcPulseRemainingSec;
        private float _holoImpactPulseRemainingSec;
        private bool _holoImpactPulseIsKill;
        private readonly Dictionary<string, Vector3> _holoContactLocalPositions = new Dictionary<string, Vector3>(StringComparer.OrdinalIgnoreCase);
        private bool _hasHoloLockedLocalPos;
        private Vector3 _holoLockedLocalPos;
        private TextMeshPro _holotankStatusText;
        private Transform _holoGridRoot;
        private Transform _holoSolarOrbitRingsRoot;
        private Transform _holoSweepArm;
        private readonly List<LineRenderer> _holoGridLines = new List<LineRenderer>(8);
        private Transform _cargoPalletsRoot;
        private WorldInteractable _airlockLeaveInteractable;
        private Light _bridgeMainLight;
        private MeshRenderer _bridgeAlertStripRenderer;
        private MeshRenderer _vistaPlanetRenderer;
        private Transform _vistaPlanetTransform;
        /// <summary>The body, or the name without one, whose surface that planet has.</summary>
        private string _vistaBodyShown;
        private float _holoSpinDeg;
        private JsonNode _lastHolotankFeed;
        private TacSimSolarChartFrame _lastSolarChart;
        private bool _holoShowingTacticalContacts;
        private bool _holoHullWrecked;
        private bool _holoTransitUnderWay;
        private string _holoTransitOrigin = string.Empty;
        private string _holoTransitDest = string.Empty;
        private float _holoTransitProgress01;
        /// <summary>How much of the passage is over when she begins to brake for the last time.</summary>
        private float _holoBrakes01 = 0.5f;
        private int _holoTransitLastQuantizedPct = -1;
        private Transform _holoTransitShipMarker;

        public BridgeHoloMode ActiveHoloMode { get; private set; } = BridgeHoloMode.Auto;
        public ShipAlertLevel ActiveAlertLevel { get; private set; } = ShipAlertLevel.Normal;
        public string ActiveVistaPortSlug { get; private set; } = "ceres";
        public bool HasBridgeExteriorPlanet => _vistaPlanetTransform != null;
        public bool IsHoloShowingSolarSystem => !_holoShowingTacticalContacts && _lastSolarChart != null && _lastSolarChart.Bodies.Count > 0;
        public bool IsHoloShowingTransitArc { get; private set; }
        public bool HasHoloFlipMidpointMarker { get; private set; }
        public float HoloTransitProgress01 => _holoTransitProgress01;

        public static string ClassifyTransitBurnPhase(float progress01)
        {
            float p = Mathf.Clamp01(progress01);
            if (p < 0.46f) return "Accel Burn";
            if (p <= 0.54f) return "Flip & Turnover";
            return "Decel Burn";
        }
        public string HoloTransitRouteLabel => _holoTransitUnderWay
            ? $"{(string.IsNullOrEmpty(_holoTransitOrigin) ? "ORIGIN" : _holoTransitOrigin)} -> {(string.IsNullOrEmpty(_holoTransitDest) ? "CORRIDOR" : _holoTransitDest)}"
            : string.Empty;
        public int ClickableHoloNodeCount => _holoClickNodes.Count;
        public int HoloGridRingCount { get; private set; }
        public int HoloSolarOrbitRingCount => _holoSolarOrbitRingsRoot != null ? _holoSolarOrbitRingsRoot.childCount : 0;
        public bool HasHoloSweepArm => _holoSweepArm != null;
        public string QuestDestinationPortId { get; private set; } = string.Empty;
        public bool HasHoloQuestDestinationRing { get; private set; }
        public string HoloStatusBannerText => _holotankStatusText != null ? _holotankStatusText.text : string.Empty;
        public bool HasHoloPdcEnvelopeRing { get; private set; }
        public bool IsHoloPdcIntrusionAlert { get; private set; }
        public bool HasHoloLockTether { get; private set; }
        public string HoloLockTetherState { get; private set; } = string.Empty;
        public string HoloLockedContactLabel { get; private set; } = string.Empty;
        public bool IsHoloLockedContactInPdc { get; private set; }
        public int HoloInboundTorpedoCount { get; private set; }
        public int HoloMinInboundTorpedoTtiSeconds { get; private set; } = -1;
        public int HoloTorpedoTrajectoryCount { get; private set; }
        public bool IsHoloCombatBeamActive => _holoWeaponBeamLine != null && _holoWeaponBeamLine.gameObject.activeSelf && _holoWeaponPulseRemainingSec > 0f;
        public string LastHoloCombatPulseKind { get; private set; } = string.Empty;
        public bool IsHoloPdcPulseActive => _holoPdcRingLine != null && _holoPdcRingLine.gameObject.activeSelf && _holoPdcPulseRemainingSec > 0f;
        public bool IsHoloImpactBurstActive => _holoImpactBurstSphere != null && _holoImpactBurstSphere.activeSelf && _holoImpactPulseRemainingSec > 0f;
        public bool LastHoloImpactWasKill => _holoImpactPulseIsKill;

        // Companionway stairwell openings in ship local X/Z so climbing between Passage (Y=0),
        // Bridge (Y=+3.4m), and Cargo Hold (Y=-3.6m) has full head & capsule clearance.
        private static readonly Rect BridgeStairwellXZ = new Rect(-2.45f, 2.15f, 1.70f, 4.05f); // X [-2.45, -0.75], Z [2.15, 6.20]
        private static readonly Rect HoldStairwellXZ = new Rect(0.75f, -0.10f, 1.70f, 3.60f);   // X [0.75, 2.45],  Z [-0.10, 3.50]

        // The two ends of each companionway ramp.
        private static readonly Vector3 BridgeRampFoot = new Vector3(-1.6f, -1.6f, 2.5f);
        private static readonly Vector3 BridgeRampHead = new Vector3(-1.6f, 1.8f, 6.2f);
        private static readonly Vector3 HoldRampFoot = new Vector3(1.6f, -5.3f, 0.2f);
        private static readonly Vector3 HoldRampHead = new Vector3(1.6f, -1.6f, 3.5f);
        private const float RampWidthM = 1.6f;

        private bool TryGetCompartmentDef(string compartmentId, out ShipCompartmentDef comp)
        {
            comp = null;
            if (Template == null) return false;
            string key = string.IsNullOrEmpty(compartmentId) ? "airlock" : compartmentId;
            if (Template.Compartments.TryGetValue(key, out comp))
                return true;
            if (string.Equals(key, "corridor", StringComparison.OrdinalIgnoreCase) &&
                Template.Compartments.TryGetValue("passage", out comp))
                return true;
            if (string.Equals(key, "passage", StringComparison.OrdinalIgnoreCase) &&
                Template.Compartments.TryGetValue("corridor", out comp))
                return true;
            return false;
        }

        public Vector3 GetCompartmentSpawnWorldPos(string compartmentId)
        {
            if (TryGetCompartmentDef(compartmentId, out var comp))
            {
                // The tank stands in the middle of the bridge, and the way down is to port of here.
                var clear = comp.Id == "bridge" ? new Vector2(0.9f, -1.9f) : Vector2.zero;
                return ShipInteriorWorldOrigin + new Vector3(comp.LocalCenter.x + clear.x, comp.LocalCenter.y - comp.LocalSize.y * 0.5f + 0.2f, comp.LocalCenter.z + clear.y);
            }
            return ShipInteriorWorldOrigin + new Vector3(0f, -1.4f, 13f);
        }

        public string TryFindContainingCompartment(Vector3 worldPos, string currentCompId, float hysteresisM = 0.35f)
        {
            if (Template == null) return ActiveCompartmentId;
            Vector3 lp = worldPos - ShipInteriorWorldOrigin;

            // Keep vertical tolerance strictly below the 0.20 m inter-deck gap (passage ceiling +1.6 vs bridge floor +1.8;
            // hold ceiling -1.9 vs passage floor -1.6) so lower decks NEVER trap players climbing to an upper deck!
            const float StickyVertTolM = 0.10f;
            const float MatchVertTolM = 0.14f;

            // 1. Find the closest-deck compartment strictly containing lp horizontally (preferring nearest vertical center).
            string bestExact = null;
            float bestExactVertDist = float.MaxValue;
            foreach (var kv in Template.Compartments)
            {
                var c = kv.Value;
                Vector3 half = c.LocalSize * 0.5f;
                float dy = Mathf.Abs(lp.y - c.LocalCenter.y);
                if (Mathf.Abs(lp.x - c.LocalCenter.x) <= half.x &&
                    dy <= half.y + MatchVertTolM &&
                    Mathf.Abs(lp.z - c.LocalCenter.z) <= half.z)
                {
                    if (dy < bestExactVertDist)
                    {
                        bestExactVertDist = dy;
                        bestExact = kv.Key;
                    }
                }
            }

            // 2. Apply horizontal-only hysteresis on the SAME deck (never retaining across vertical deck boundaries).
            if (!string.IsNullOrEmpty(currentCompId) && hysteresisM > 0f &&
                TryGetCompartmentDef(currentCompId, out var cur))
            {
                Vector3 half = cur.LocalSize * 0.5f;
                float curDy = Mathf.Abs(lp.y - cur.LocalCenter.y);
                bool sameDeck = bestExact == null ||
                                !TryGetCompartmentDef(bestExact, out var exactComp) ||
                                Mathf.Abs(exactComp.LocalCenter.y - cur.LocalCenter.y) < 0.5f;
                if (sameDeck &&
                    Mathf.Abs(lp.x - cur.LocalCenter.x) <= half.x + hysteresisM &&
                    curDy <= half.y + StickyVertTolM &&
                    Mathf.Abs(lp.z - cur.LocalCenter.z) <= half.z + hysteresisM)
                {
                    return currentCompId;
                }
            }

            if (!string.IsNullOrEmpty(bestExact))
                return bestExact;

            // 3. Companionway mid-gap fallback: pick horizontally containing compartment with nearest vertical center.
            string nearest = null;
            float nearestDy = float.MaxValue;
            foreach (var kv in Template.Compartments)
            {
                var c = kv.Value;
                Vector3 half = c.LocalSize * 0.5f;
                float dy = Mathf.Abs(lp.y - c.LocalCenter.y);
                if (Mathf.Abs(lp.x - c.LocalCenter.x) <= half.x + hysteresisM &&
                    Mathf.Abs(lp.z - c.LocalCenter.z) <= half.z + hysteresisM &&
                    dy <= half.y + 0.65f &&
                    dy < nearestDy)
                {
                    nearestDy = dy;
                    nearest = kv.Key;
                }
            }
            return nearest ?? currentCompId ?? ActiveCompartmentId;
        }

        public void ResetSessionState()
        {
            ClearCrewActors();
            ClearRemoteAvatars();
            NextPeople = Array.Empty<MushRoomView>();
            ActiveCompartmentId = "airlock";
            _holoHullWrecked = false;
            _lastHolotankFeed = null;
            _lastSolarChart = null;
            _holoShowingTacticalContacts = false;
            _holoTransitUnderWay = false;
            _holoTransitOrigin = string.Empty;
            _holoTransitDest = string.Empty;
            _holoTransitProgress01 = 0f;
            _holoTransitLastQuantizedPct = -1;
            _holoTransitShipMarker = null;
            IsHoloShowingTransitArc = false;
            HasHoloFlipMidpointMarker = false;
            ClearHoloCombatVfx();
            SetAlertLevel(ShipAlertLevel.Normal);
            PopulateHoloBlips(null);
        }

        public List<(string command, string targetCompartment)> FindExitPath(string fromComp, string toComp)
        {
            if (Template == null) return new List<(string, string)>();
            string normFrom = TryGetCompartmentDef(fromComp, out var cFrom) ? cFrom.Id : fromComp;
            string normTo = TryGetCompartmentDef(toComp, out var cTo) ? cTo.Id : toComp;
            return Template.FindExitPath(normFrom, normTo);
        }

        /// <summary>The way on foot from one compartment to another, with one leg for each exit. Empty when there is none.</summary>
        internal List<FootLeg> FootRoute(string fromComp, string toComp)
        {
            var legs = new List<FootLeg>();
            if (!TryGetCompartmentDef(fromComp, out var at)) return legs;
            foreach (var (command, next) in FindExitPath(fromComp, toComp))
            {
                var to = Template.Compartments[next];
                legs.Add(FootLegBetween(at, to, command));
                at = to;
            }
            return legs;
        }

        private static float FloorOf(ShipCompartmentDef comp) => comp.LocalCenter.y - comp.LocalSize.y * 0.5f;
        private static bool IsPassage(ShipCompartmentDef comp) => comp.Id == "passage" || comp.Id == "corridor";
        private static Rect? HoleIn(ShipCompartmentDef comp) =>
            IsPassage(comp) ? HoldStairwellXZ : comp.Id == "bridge" ? BridgeStairwellXZ : (Rect?)null;

        private FootLeg FootLegBetween(ShipCompartmentDef from, ShipCompartmentDef to, string command)
        {
            FootLeg OnFoot(Vector3 near, Vector3 far) =>
                new FootLeg(from.Id, to.Id, command, ShipInteriorWorldOrigin + near, ShipInteriorWorldOrigin + far, onFoot: true);
            foreach (string deck in new[] { "bridge", "hold" })
            {
                if (IsPassage(from) && to.Id == deck) return OnFoot(RampEnd(deck, inPassage: true), RampEnd(deck, inPassage: false));
                if (IsPassage(to) && from.Id == deck) return OnFoot(RampEnd(deck, inPassage: false), RampEnd(deck, inPassage: true));
            }

            Vector3 mid = ComputeCompartmentBoundaryMidpoint(from, to, out bool spansAlongZ, out float spanW, out bool touches);
            if (!touches)
                return new FootLeg(from.Id, to.Id, command, GetCompartmentSpawnWorldPos(from.Id), GetCompartmentSpawnWorldPos(to.Id), onFoot: false);

            Vector3 ahead = spansAlongZ
                ? new Vector3(0f, 0f, to.LocalCenter.z > mid.z ? 1f : -1f)
                : new Vector3(to.LocalCenter.x > mid.x ? 1f : -1f, 0f, 0f);
            Vector3 aside = spansAlongZ ? Vector3.right : Vector3.forward;
            mid.y = FloorOf(from) + 0.2f;
            Vector3 near = mid - ahead * TacSimFootPath.BeforeM;
            Vector3 far = mid + ahead * TacSimFootPath.BehindM;

            // A hole in the floor close to the hatch (the relay of the Halcyon): cross beside it.
            float free = HatchWidth(spanW) * 0.5f - TacSimFootPath.BodyM;
            for (float slide = 0f; slide <= free; slide += 0.05f)
            {
                foreach (float side in new[] { slide, -slide })
                {
                    if (IsOverHole(from, near + aside * side) || IsOverHole(to, far + aside * side)) continue;
                    return OnFoot(near + aside * side, far + aside * side);
                }
            }
            return OnFoot(near, far);
        }

        private static bool IsOverHole(ShipCompartmentDef comp, Vector3 local)
        {
            var hole = HoleIn(comp);
            return hole.HasValue && TacSimFootPath.Grown(hole.Value).Contains(new Vector2(local.x, local.z));
        }

        /// <summary>Where a body stands before the ramp to the bridge or to the hold, in the passage or on the other deck.</summary>
        private static Vector3 RampEnd(string deck, bool inPassage)
        {
            Vector3 stands = deck == "bridge"
                ? inPassage ? BridgeRampFoot + Vector3.back * 0.6f : BridgeRampHead + Vector3.forward * 0.7f
                : inPassage ? HoldRampHead + Vector3.forward * 0.45f : HoldRampFoot + Vector3.back * 0.6f;
            return stands + Vector3.up * 0.2f;
        }

        /// <summary>The way around what stands in one compartment, or null when there is none.</summary>
        internal List<Vector2> FootPathIn(string compartmentId, Vector3 from, Vector3 to)
        {
            if (!TryGetCompartmentDef(compartmentId, out var comp)) return null;
            Vector3 lp = from - ShipInteriorWorldOrigin;
            var local = new Vector2(lp.x, lp.z);
            var hole = HoleIn(comp);

            // From a ramp the way leads to the end of it on this deck first.
            string ramp = null;
            if (hole.HasValue && hole.Value.Contains(local))
                ramp = IsPassage(comp) ? "hold" : "bridge";
            else if (lp.y > FloorOf(comp) + TacSimFootPath.StepM)
            {
                Vector3 foot = IsPassage(comp) ? BridgeRampFoot : HoldRampFoot;
                Vector3 head = IsPassage(comp) ? BridgeRampHead : HoldRampHead;
                if ((IsPassage(comp) || comp.Id == "hold") && Mathf.Abs(local.x - foot.x) <= RampWidthM * 0.5f && local.y >= foot.z - 0.28f && local.y <= head.z + 0.28f)
                    ramp = IsPassage(comp) ? "bridge" : "hold";
            }
            Vector2 OnTheGround(Vector3 p) => new Vector2(p.x + ShipInteriorWorldOrigin.x, p.z + ShipInteriorWorldOrigin.z);
            Vector2? offRamp = ramp != null ? OnTheGround(RampEnd(ramp, IsPassage(comp))) : (Vector2?)null;

            Vector2 origin = OnTheGround(Vector3.zero);
            var room = new Rect(origin + new Vector2(comp.LocalCenter.x - comp.LocalSize.x * 0.5f, comp.LocalCenter.z - comp.LocalSize.z * 0.5f), new Vector2(comp.LocalSize.x, comp.LocalSize.z));
            if (hole.HasValue) hole = new Rect(origin + hole.Value.min, hole.Value.size);
            return TacSimFootPath.InRoom(transform, room, ShipInteriorWorldOrigin.y + FloorOf(comp), hole, offRamp, new Vector2(from.x, from.z), new Vector2(to.x, to.z));
        }

        /// <summary>The compartment of this hull that a quest means: the hold when it has no bay. Null when it has none.</summary>
        internal string QuestCompartmentOf(string targetComp)
        {
            if (Template.Compartments.ContainsKey(targetComp)) return targetComp;
            return string.Equals(targetComp, "bay", StringComparison.OrdinalIgnoreCase) && Template.Compartments.ContainsKey("hold") ? "hold" : null;
        }

        public bool TryGetNextQuestCompartmentBreadcrumb(
            string fromComp,
            string targetComp,
            out string nextCompId,
            out string nextCompName,
            out string nextCommand,
            out int hopCount)
        {
            nextCompId = string.Empty;
            nextCompName = string.Empty;
            nextCommand = string.Empty;
            hopCount = 0;

            if (Template == null || string.IsNullOrEmpty(fromComp) || string.IsNullOrEmpty(targetComp))
                return false;

            string resolvedTarget = QuestCompartmentOf(targetComp);
            if (resolvedTarget == null) return false;

            string normFrom = TryGetCompartmentDef(fromComp, out var cFrom) ? cFrom.Id : fromComp;
            if (string.Equals(normFrom, resolvedTarget, StringComparison.OrdinalIgnoreCase))
            {
                if (string.Equals(resolvedTarget, "airlock", StringComparison.OrdinalIgnoreCase))
                {
                    nextCompId = "ashore";
                    nextCompName = "Cycle Ashore";
                    nextCommand = "+ship/leave";
                    hopCount = 1;
                    return true;
                }
                return false;
            }

            var path = FindExitPath(normFrom, resolvedTarget);
            if (path == null || path.Count == 0)
                return false;

            nextCommand = path[0].command ?? string.Empty;
            nextCompId = path[0].targetCompartment ?? string.Empty;
            hopCount = string.Equals(resolvedTarget, "airlock", StringComparison.OrdinalIgnoreCase)
                ? path.Count + 1
                : path.Count;
            if (Template.Compartments.TryGetValue(nextCompId, out var nextDef) && !string.IsNullOrEmpty(nextDef.Name))
                nextCompName = nextDef.Name;
            else
                nextCompName = nextCompId;
            return !string.IsNullOrEmpty(nextCommand);
        }

        public void BuildInterior(TacSimAssetCatalog catalog, string unitId = "tacsim.unit.dray")
        {
            Catalog = catalog;
            Template = TacSimContentLoader.LoadShipTemplate(unitId);
            LoadedUnitId = Template.UnitId;

            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                var childTr = transform.GetChild(i);
                // Preserve persistent BridgeCameraAnchor & BridgeHoloCenter across hull rebuilds so TacSimCameraRig never dangles!
                if ((BridgeCameraAnchor != null && childTr == BridgeCameraAnchor) ||
                    (BridgeHoloCenter != null && childTr == BridgeHoloCenter))
                    continue;
                var ch = childTr.gameObject;
                if (Application.isPlaying) Destroy(ch);
                else DestroyImmediate(ch);
            }
            _gaugeDisplays.Clear();
            _gaugeLines.Clear();
            ClearCrewActors();

            transform.position = ShipInteriorWorldOrigin;

            _crewActorsContainer = new GameObject("LiveShipCrewActors").transform;
            _crewActorsContainer.SetParent(transform, false);

            Material rampMat = UrpMaterialFactory.GetTiledPbrSurface(
                "ShipLadderRamp", null, null, null,
                new Color(0.26f, 0.30f, 0.35f), new Vector2(1f, 1f),
                isFloor: true, smoothness: 0.32f, metallic: 0.55f);
            Material railMat = UrpMaterialFactory.GetOpaque("ShipHandrail", new Color(0.38f, 0.43f, 0.49f), 0.52f, 0.72f);

            foreach (var kv in Template.Compartments)
            {
                var comp = kv.Value;
                var cRoot = new GameObject($"Compartment_{comp.Id}").transform;
                cRoot.SetParent(transform, false);

                float floorY = comp.LocalCenter.y - comp.LocalSize.y * 0.5f;
                float ceilY = comp.LocalCenter.y + comp.LocalSize.y * 0.5f;
                float minX = comp.LocalCenter.x - comp.LocalSize.x * 0.5f;
                float maxX = comp.LocalCenter.x + comp.LocalSize.x * 0.5f;
                float minZ = comp.LocalCenter.z - comp.LocalSize.z * 0.5f;
                float maxZ = comp.LocalCenter.z + comp.LocalSize.z * 0.5f;

                Color deckTint = comp.Id == "hold" || comp.Id == "bay"
                    ? new Color(0.16f, 0.20f, 0.27f)
                    : new Color(0.20f, 0.24f, 0.29f);
                Material flMat = UrpMaterialFactory.GetTiledPbrSurface(
                    $"ShipDeck_{comp.Id}", null, null, null, deckTint,
                    new Vector2(Mathf.Max(1f, Mathf.Round(comp.LocalSize.x / 2.6f)), Mathf.Max(1f, Mathf.Round(comp.LocalSize.z / 2.6f))),
                    isFloor: true, smoothness: 0.36f, metallic: 0.48f);

                Material sideBulkheadMat = UrpMaterialFactory.GetTiledPbrSurface(
                    $"ShipSideBulkhead_{comp.Id}", null, null, null, new Color(0.26f, 0.30f, 0.35f),
                    new Vector2(Mathf.Max(1f, Mathf.Round(comp.LocalSize.z / 3.8f)), 1f),
                    isFloor: false, smoothness: 0.30f, metallic: 0.38f);

                Material endBulkheadMat = UrpMaterialFactory.GetTiledPbrSurface(
                    $"ShipEndBulkhead_{comp.Id}", null, null, null, new Color(0.26f, 0.30f, 0.35f),
                    new Vector2(Mathf.Max(1f, Mathf.Round(comp.LocalSize.x / 3.8f)), 1f),
                    isFloor: false, smoothness: 0.30f, metallic: 0.38f);

                // Deck plate with companionway stairwell cutouts (Passage -> Hold down-well; Bridge <- Passage up-well)
                Rect? floorCutout = null;
                if (comp.Id == "passage" || comp.Id == "corridor")
                    floorCutout = new Rect(HoldStairwellXZ.xMin, HoldStairwellXZ.yMin, HoldStairwellXZ.width, HoldStairwellXZ.height - 0.06f);
                else if (comp.Id == "bridge")
                    floorCutout = new Rect(BridgeStairwellXZ.xMin, minZ, BridgeStairwellXZ.width, (BridgeStairwellXZ.yMax - 0.06f) - minZ);

                CreateHorizontalSlabWithCutout(cRoot, "DeckPlate", floorY - 0.12f, 0.24f, minX, maxX, minZ, maxZ, floorCutout, flMat, collider: true);

                // Matte coffered compartment ceiling with companionway head-clearance cutouts
                Rect? ceilCutout = null;
                if (comp.Id == "passage" || comp.Id == "corridor")
                    ceilCutout = BridgeStairwellXZ;
                else if (comp.Id == "hold")
                    ceilCutout = HoldStairwellXZ;

                Material ceilMat = UrpMaterialFactory.GetStationCeilingMaterial(
                    $"ShipCeil_{comp.Id}", new Color(0.30f, 0.34f, 0.40f),
                    new Vector2(Mathf.Max(1f, Mathf.Round(comp.LocalSize.x / 3.2f)), Mathf.Max(1f, Mathf.Round(comp.LocalSize.z / 3.2f))));
                CreateHorizontalSlabWithCutout(cRoot, "CompartmentCeiling", ceilY + 0.06f, 0.12f, minX, maxX, minZ, maxZ, ceilCutout, ceilMat, collider: false);

                // Port & Starboard bulkheads (cut starboard doorway in passage when Halcyon 'relay' compartment is present)
                if (comp.Id != "relay")
                {
                    CreateLocalBox(cRoot, "PortBulkhead", new Vector3(minX, comp.LocalCenter.y, comp.LocalCenter.z), new Vector3(0.22f, comp.LocalSize.y, comp.LocalSize.z), sideBulkheadMat, true);
                }

                ShipCompartmentDef relayComp = null;
                bool hasStarboardRelayDoor = (comp.Id == "passage" || comp.Id == "corridor") &&
                                             Template.Compartments.TryGetValue("relay", out relayComp);
                if (hasStarboardRelayDoor)
                {
                    float doorMinZ = Mathf.Clamp(relayComp.LocalCenter.z - 1.35f, minZ + 0.4f, maxZ - 0.4f);
                    float doorMaxZ = Mathf.Clamp(relayComp.LocalCenter.z + 1.35f, minZ + 0.4f, maxZ - 0.4f);
                    float doorH = Mathf.Min(2.45f, comp.LocalSize.y - 0.35f);
                    if (doorMinZ - minZ > 0.1f)
                        CreateLocalBox(cRoot, "StarboardBulkhead_Aft", new Vector3(maxX, comp.LocalCenter.y, (minZ + doorMinZ) * 0.5f), new Vector3(0.22f, comp.LocalSize.y, doorMinZ - minZ), sideBulkheadMat, true);
                    if (maxZ - doorMaxZ > 0.1f)
                        CreateLocalBox(cRoot, "StarboardBulkhead_Fwd", new Vector3(maxX, comp.LocalCenter.y, (doorMaxZ + maxZ) * 0.5f), new Vector3(0.22f, comp.LocalSize.y, maxZ - doorMaxZ), sideBulkheadMat, true);
                    float lintelH = Mathf.Max(0.25f, comp.LocalSize.y - doorH);
                    CreateLocalBox(cRoot, "StarboardBulkhead_Lintel", new Vector3(maxX, floorY + doorH + lintelH * 0.5f, (doorMinZ + doorMaxZ) * 0.5f), new Vector3(0.22f, lintelH, doorMaxZ - doorMinZ), sideBulkheadMat, true);
                }
                else
                {
                    CreateLocalBox(cRoot, "StarboardBulkhead", new Vector3(maxX, comp.LocalCenter.y, comp.LocalCenter.z), new Vector3(0.22f, comp.LocalSize.y, comp.LocalSize.z), sideBulkheadMat, true);
                }

                // Outer endcaps, width-transition shoulder bulkheads, & panoramic Bridge forward canopy
                if (comp.Id == "airlock" || comp.Id == "hold" || comp.Id == "relay" || comp.Id == "cab")
                {
                    CreateLocalBox(cRoot, "ForwardBulkhead", new Vector3(comp.LocalCenter.x, comp.LocalCenter.y, maxZ), new Vector3(comp.LocalSize.x, comp.LocalSize.y, 0.25f), endBulkheadMat, true);
                }
                else if (comp.Id == "bridge")
                {
                    BuildBridgeForwardCanopy(cRoot, comp, floorY, ceilY, maxZ, endBulkheadMat, railMat);
                    // Split colliding AftBulkhead cleanly around BridgeStairwellXZ so companionway ramp is clear AND players cannot fall into the void!
                    float holeMinX = Mathf.Clamp(BridgeStairwellXZ.xMin, minX, maxX);
                    float holeMaxX = Mathf.Clamp(BridgeStairwellXZ.xMax, minX, maxX);
                    if (holeMinX - minX > 0.1f)
                    {
                        CreateLocalBox(cRoot, "AftBulkhead_Port", new Vector3((minX + holeMinX) * 0.5f, comp.LocalCenter.y, minZ),
                            new Vector3(holeMinX - minX, comp.LocalSize.y, 0.24f), endBulkheadMat, true);
                    }
                    if (maxX - holeMaxX > 0.1f)
                    {
                        CreateLocalBox(cRoot, "AftBulkhead_Stbd", new Vector3((holeMaxX + maxX) * 0.5f, comp.LocalCenter.y, minZ),
                            new Vector3(maxX - holeMaxX, comp.LocalSize.y, 0.24f), endBulkheadMat, true);
                    }
                }

                // Width-transition shoulder bulkheads sealing steps between wider and narrower adjacent spine rooms
                if (comp.Id == "crew" && TryGetCompartmentDef("passage", out var passComp))
                {
                    BuildWidthShoulderWall(cRoot, "CrewFwdShoulder", maxZ, minX, maxX, passComp.LocalCenter.x - passComp.LocalSize.x * 0.5f, passComp.LocalCenter.x + passComp.LocalSize.x * 0.5f, comp.LocalCenter.y, comp.LocalSize.y, endBulkheadMat);
                }
                if (comp.Id == "hold" && TryGetCompartmentDef("engineering", out var engComp))
                {
                    BuildWidthShoulderWall(cRoot, "HoldAftShoulder", minZ, minX, maxX, engComp.LocalCenter.x - engComp.LocalSize.x * 0.5f, engComp.LocalCenter.x + engComp.LocalSize.x * 0.5f, comp.LocalCenter.y, comp.LocalSize.y, endBulkheadMat);
                }
                if (comp.Id == "bay" && TryGetCompartmentDef("engineering", out var engComp2))
                {
                    BuildWidthShoulderWall(cRoot, "BayFwdShoulder", maxZ, minX, maxX, engComp2.LocalCenter.x - engComp2.LocalSize.x * 0.5f, engComp2.LocalCenter.x + engComp2.LocalSize.x * 0.5f, comp.LocalCenter.y, comp.LocalSize.y, endBulkheadMat);
                }

                if (comp.Id == "crew" || comp.Id == "relay" || comp.Id == "cab" ||
                    (comp.Id == "engineering" && !Template.Compartments.ContainsKey("bay")) || comp.Id == "bay")
                {
                    CreateLocalBox(cRoot, "AftBulkhead", new Vector3(comp.LocalCenter.x, comp.LocalCenter.y, minZ), new Vector3(comp.LocalSize.x, comp.LocalSize.y, 0.25f), endBulkheadMat, true);
                }

                // Compartment lighting + recessed luminaire fixture matching dray.json prose
                Color lightCol = comp.Id == "hold" ? new Color(0.45f, 0.72f, 1.0f)
                               : (comp.Id == "crew" || comp.Id == "engineering" ? new Color(1.0f, 0.78f, 0.52f) : new Color(0.85f, 0.94f, 1.0f));

                var bezelMat = UrpMaterialFactory.GetOpaque("ShipLightBezel", new Color(0.12f, 0.14f, 0.18f), 0.35f, 0.55f);
                var diffMat = UrpMaterialFactory.GetEmissive($"ShipLightDiff_{comp.Id}", lightCol * 0.55f, lightCol * 2.0f);
                CreateLocalBox(cRoot, "CeilingFixtureHousing", new Vector3(comp.LocalCenter.x, ceilY - 0.03f, comp.LocalCenter.z), new Vector3(0.68f, 0.06f, 2.05f), bezelMat, false);
                CreateLocalBox(cRoot, "CeilingLightDiffuser", new Vector3(comp.LocalCenter.x, ceilY - 0.06f, comp.LocalCenter.z), new Vector3(0.44f, 0.03f, 1.82f), diffMat, false);

                var ltGo = new GameObject("CompartmentLight");
                ltGo.transform.SetParent(cRoot, false);
                ltGo.transform.localPosition = new Vector3(comp.LocalCenter.x, ceilY - 0.38f, comp.LocalCenter.z);
                var lt = ltGo.AddComponent<Light>();
                lt.type = LightType.Point;
                lt.range = 13f;
                lt.intensity = InteriorLighting.ShipLamp;
                lt.color = lightCol;
                if (comp.Id == "bridge")
                    _bridgeMainLight = lt;

                // Uniform-scale GaugeRoot so GaugeText is never stretched by GaugeSlate's (0.08, 1.15, 2.45) box scale!
                var gaugeRoot = new GameObject("GaugeRoot").transform;
                gaugeRoot.SetParent(cRoot, false);
                gaugeRoot.localPosition = new Vector3(minX + 0.16f, floorY + 1.65f, comp.LocalCenter.z);
                gaugeRoot.localScale = Vector3.one;

                CreateLocalBox(gaugeRoot, "GaugeSlate", Vector3.zero, new Vector3(0.06f, 1.15f, 2.45f),
                    UrpMaterialFactory.GetOpaque("Slate", new Color(0.05f, 0.09f, 0.14f), 0.55f, 0.3f), false);
                string safeName = MushProtocol.EscapeUnityRichText(comp.Name.ToUpperInvariant());
                string safeShort = MushProtocol.EscapeUnityRichText(comp.ShortDesc);
                var tmp = CreateLocalTmp(gaugeRoot, new Vector3(0.045f, 0f, 0f), Quaternion.Euler(0f, -90f, 0f), $"{safeName}\n<size=70%>{safeShort}</size>", 1.42f, allowRichText: true);
                _gaugeDisplays[comp.Id] = tmp;
                _gaugeLines[comp.Id] = new List<string> { safeName, $"<size=70%>{safeShort}</size>" };

                DressShipCompartment(cRoot, comp, floorY);
            }

            // Walkable inclined companionway ramps + safety handrails connecting Passage <-> Bridge (+3.4m) and Passage <-> Hold (-3.6m)
            BuildCompanionwayRamp(transform, BridgeRampFoot, BridgeRampHead, RampWidthM, rampMat, railMat, "BridgeCompanionway");
            BuildCompanionwayRamp(transform, HoldRampHead, HoldRampFoot, RampWidthM, rampMat, railMat, "HoldCompanionway");

            // Ship ExitPortalTriggers matching dray.json exits
            BuildShipExitTriggers();

            // Airlock Outer Door (+ship/leave)
            BuildAirlockOuterHatch();

            // Bridge 3D Holo-Tank & Helm Couch
            BuildBridgeHoloAndHelm();

            OnInteriorRebuilt?.Invoke();
        }

        private static void BuildWidthShoulderWall(
            Transform parent,
            string prefix,
            float zCoord,
            float wideMinX,
            float wideMaxX,
            float narrowMinX,
            float narrowMaxX,
            float centerY,
            float height,
            Material mat)
        {
            if (narrowMinX - wideMinX > 0.1f)
            {
                float w = narrowMinX - wideMinX;
                CreateLocalBox(parent, $"{prefix}_Port", new Vector3((wideMinX + narrowMinX) * 0.5f, centerY, zCoord), new Vector3(w, height, 0.24f), mat, true);
            }
            if (wideMaxX - narrowMaxX > 0.1f)
            {
                float w = wideMaxX - narrowMaxX;
                CreateLocalBox(parent, $"{prefix}_Stbd", new Vector3((narrowMaxX + wideMaxX) * 0.5f, centerY, zCoord), new Vector3(w, height, 0.24f), mat, true);
            }
        }

        private static void CreateHorizontalSlabWithCutout(
            Transform parent,
            string baseName,
            float yCenter,
            float thickness,
            float minX,
            float maxX,
            float minZ,
            float maxZ,
            Rect? cutoutXZ,
            Material mat,
            bool collider)
        {
            if (!cutoutXZ.HasValue)
            {
                CreateLocalBox(
                    parent,
                    baseName,
                    new Vector3((minX + maxX) * 0.5f, yCenter, (minZ + maxZ) * 0.5f),
                    new Vector3(maxX - minX, thickness, maxZ - minZ),
                    mat,
                    collider);
                return;
            }

            Rect cut = cutoutXZ.Value;
            float cMinX = Mathf.Clamp(cut.xMin, minX, maxX);
            float cMaxX = Mathf.Clamp(cut.xMax, minX, maxX);
            float cMinZ = Mathf.Clamp(cut.yMin, minZ, maxZ);
            float cMaxZ = Mathf.Clamp(cut.yMax, minZ, maxZ);

            if (cMaxX - cMinX < 0.05f || cMaxZ - cMinZ < 0.05f)
            {
                CreateLocalBox(
                    parent,
                    baseName,
                    new Vector3((minX + maxX) * 0.5f, yCenter, (minZ + maxZ) * 0.5f),
                    new Vector3(maxX - minX, thickness, maxZ - minZ),
                    mat,
                    collider);
                return;
            }

            if (cMinZ - minZ > 0.05f)
            {
                CreateLocalBox(parent, $"{baseName}_Aft",
                    new Vector3((minX + maxX) * 0.5f, yCenter, (minZ + cMinZ) * 0.5f),
                    new Vector3(maxX - minX, thickness, cMinZ - minZ), mat, collider);
            }
            if (maxZ - cMaxZ > 0.05f)
            {
                CreateLocalBox(parent, $"{baseName}_Fwd",
                    new Vector3((minX + maxX) * 0.5f, yCenter, (cMaxZ + maxZ) * 0.5f),
                    new Vector3(maxX - minX, thickness, maxZ - cMaxZ), mat, collider);
            }
            if (cMinX - minX > 0.05f)
            {
                CreateLocalBox(parent, $"{baseName}_Port",
                    new Vector3((minX + cMinX) * 0.5f, yCenter, (cMinZ + cMaxZ) * 0.5f),
                    new Vector3(cMinX - minX, thickness, cMaxZ - cMinZ), mat, collider);
            }
            if (maxX - cMaxX > 0.05f)
            {
                CreateLocalBox(parent, $"{baseName}_Stbd",
                    new Vector3((cMaxX + maxX) * 0.5f, yCenter, (cMinZ + cMaxZ) * 0.5f),
                    new Vector3(maxX - cMaxX, thickness, cMaxZ - cMinZ), mat, collider);
            }
        }

        private void BuildBridgeForwardCanopy(
            Transform cRoot,
            ShipCompartmentDef comp,
            float floorY,
            float ceilY,
            float maxZ,
            Material bulkheadMat,
            Material frameMat)
        {
            float w = comp.LocalSize.x;
            float h = comp.LocalSize.y;
            float kneeH = 0.92f;
            float headerH = 0.48f;
            float glassH = Mathf.Max(1.0f, h - kneeH - headerH);
            float glassCenterY = floorY + kneeH + glassH * 0.5f;

            // Armored lower coaming, upper brow header, and physics barrier
            CreateLocalBox(cRoot, "BridgeForwardApron", new Vector3(comp.LocalCenter.x, floorY + kneeH * 0.5f, maxZ), new Vector3(w, kneeH, 0.26f), bulkheadMat, false);
            CreateLocalBox(cRoot, "BridgeForwardHeader", new Vector3(comp.LocalCenter.x, ceilY - headerH * 0.5f, maxZ), new Vector3(w, headerH, 0.26f), bulkheadMat, false);

            var glassMat = UrpMaterialFactory.GetArmourglass("BridgeCanopy", new Color(0.52f, 0.80f, 0.98f, 0.14f));
            var canopyGo = CreateLocalBox(cRoot, "BridgeCanopyGlass", new Vector3(comp.LocalCenter.x, glassCenterY, maxZ), new Vector3(w - 0.30f, glassH, 0.12f), glassMat, false);
            var barrier = canopyGo.AddComponent<BoxCollider>();
            barrier.size = new Vector3(1.05f, h / glassH, 2.0f);

            // Structural canopy mullions
            float[] mullionX = { -w * 0.48f, -w * 0.18f, w * 0.18f, w * 0.48f };
            for (int i = 0; i < mullionX.Length; i++)
            {
                CreateLocalBox(cRoot, $"BridgeCanopyMullion_{i}", new Vector3(comp.LocalCenter.x + mullionX[i], glassCenterY, maxZ - 0.02f), new Vector3(0.14f, glassH + 0.08f, 0.22f), frameMat, false);
            }

            // Exterior bow nose fairing + subtle deep-space starfield & navigational beacon vista beyond the Bridge glass
            var vistaRoot = new GameObject("BridgeExteriorVista").transform;
            vistaRoot.SetParent(cRoot, false);
            CreateLocalBox(vistaRoot, "BowForedeckCowling", new Vector3(comp.LocalCenter.x, floorY + 0.35f, maxZ + 2.4f), new Vector3(w * 0.68f, 0.45f, 4.2f), frameMat, false);

            Material starWarm = UrpMaterialFactory.GetEmissive("BridgeVistaStarWarm", Color.white, new Color(1.0f, 0.94f, 0.84f) * 2.2f);
            Material starCool = UrpMaterialFactory.GetEmissive("BridgeVistaStarCool", Color.white, new Color(0.75f, 0.90f, 1.0f) * 2.4f);
            for (int s = 0; s < 28; s++)
            {
                float sx = ((s * 37) % 44) - 22f;
                float sy = floorY - 2.0f + ((s * 19) % 18) * 0.85f;
                float sz = maxZ + 18f + ((s * 29) % 34);
                float dia = 0.06f + (s % 3) * 0.03f;
                CreateHoloSphere(vistaRoot, new Vector3(sx, sy, sz), dia, (s % 2 == 0) ? starCool : starWarm);
            }

            // The alert strip in its housing: dark when all is well, lit by ApplyAlertLightingVisuals for amber and red.
            CreateLocalBox(cRoot, "BridgeAlertStripHousing", new Vector3(comp.LocalCenter.x, ceilY - 0.14f, maxZ - 0.15f), new Vector3(w * 0.72f + 0.08f, 0.12f, 0.08f), frameMat, false);
            var alertBar = CreateLocalBox(
                cRoot,
                "BridgeAlertStatusStrip",
                new Vector3(comp.LocalCenter.x, ceilY - 0.14f, maxZ - 0.16f),
                new Vector3(w * 0.72f, 0.06f, 0.08f),
                AlertStripDark(),
                false);
            _bridgeAlertStripRenderer = alertBar.GetComponent<MeshRenderer>();

            // Distant Local Planet / Horizon Body visible outside the Bridge Forward Canopy
            var planetGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            planetGo.name = "BridgeVistaPrimaryBody";
            planetGo.transform.SetParent(vistaRoot, false);
            planetGo.transform.localPosition = new Vector3(comp.LocalCenter.x + 11.5f, floorY - 3.8f, maxZ + 38f);
            planetGo.transform.localScale = Vector3.one * 18f;
            var pCol = planetGo.GetComponent<Collider>();
            if (pCol != null) { if (Application.isPlaying) Destroy(pCol); else DestroyImmediate(pCol); }
            _vistaPlanetTransform = planetGo.transform;
            _vistaPlanetRenderer = planetGo.GetComponent<MeshRenderer>();
            _vistaBodyShown = null;
            ApplyVistaPortTheme(ActiveVistaPortSlug);
            ApplyAlertLightingVisuals();
        }

        private void DressShipCompartment(Transform cRoot, ShipCompartmentDef comp, float floorY)
        {
            Vector3 worldFloorCenter = ShipInteriorWorldOrigin + new Vector3(comp.LocalCenter.x, floorY, comp.LocalCenter.z);

            switch (comp.Id)
            {
                case "hold":
                    _cargoPalletsRoot = new GameObject("DynamicCargoPallets").transform;
                    _cargoPalletsRoot.SetParent(cRoot, false);
                    // Low-profile sidewall utility pipes tucked strictly inside the Hold envelope
                    // (never protruding above the Hold ceiling into the Central Passage stairs!)
                    if (Catalog != null && Catalog.stationPipeProp != null)
                    {
                        PrefabFittingHelper.SpawnCentered(Catalog.stationPipeProp, cRoot, "HoldSideConduit_Port", worldFloorCenter + new Vector3(-4.05f, 1.85f, -1.5f), Quaternion.Euler(0f, 90f, 0f), 1.65f, false, scaleUpToTarget: false);
                        PrefabFittingHelper.SpawnCentered(Catalog.stationPipeProp, cRoot, "HoldSideConduit_Stbd", worldFloorCenter + new Vector3(4.05f, 1.85f, -1.5f), Quaternion.Euler(0f, -90f, 0f), 1.65f, false, scaleUpToTarget: false);
                    }
                    UpdateCargoVisualFill(20); // Default light dunnage until live +ship/hold arrives
                    // Wave 199: Interactive Cargo Hold Manifest Console bolted beside the forward port walkway
                    BuildShipUtilityTerminal(
                        cRoot,
                        "HoldManifestConsole",
                        new Vector3(comp.LocalCenter.x - 1.55f, floorY, comp.LocalCenter.z + 3.4f),
                        155f,
                        "HOLD MANIFEST",
                        "Cargo Hold Manifest & Stowage Console",
                        "Inspect cargo lots, reaction mass, provisions & market headroom (+ship/hold)",
                        "desk:ship_hold");
                    break;

                case "engineering":
                    if (Catalog != null && Catalog.stationPowerConsoleProp != null)
                    {
                        StationWorldController.SpawnWallAlignedConsoleProp(Catalog.stationPowerConsoleProp, cRoot, "ReactorControlBus_P", worldFloorCenter + new Vector3(-2.6f, 0f, -2.2f), inwardYawDeg: 90f, targetHeightM: 2.1f, maxDimensionM: 2.2f);
                        StationWorldController.SpawnWallAlignedConsoleProp(Catalog.stationPowerConsoleProp, cRoot, "ReactorControlBus_S", worldFloorCenter + new Vector3(2.6f, 0f, -2.2f), inwardYawDeg: -90f, targetHeightM: 2.1f, maxDimensionM: 2.2f);
                    }
                    if (Catalog != null && Catalog.stationPipeProp != null)
                    {
                        PrefabFittingHelper.SpawnCentered(Catalog.stationPipeProp, cRoot, "CoolantManifold", worldFloorCenter + new Vector3(0f, 2.6f, -3.2f), Quaternion.identity, 6.2f, false, scaleUpToTarget: false);
                    }
                    if (Catalog != null && Catalog.shipVentMistPrefab != null)
                    {
                        var mist = Instantiate(Catalog.shipVentMistPrefab, worldFloorCenter + new Vector3(0f, 0.35f, -3.4f), Quaternion.identity, cRoot);
                        mist.name = "EngineeringCoolantMist";
                    }
                    // Wave 196: Onboard Engineering Combat Simulator Bay — two hull-isolated armored
                    // training pods + interactive tactical tournament console tucked into the forward
                    // engineering alcoves so pilots can train during long interplanetary transits.
                    BuildEngineeringSimulatorBay(cRoot, comp, floorY);
                    break;

                case "crew":
                    // Starboard crew bunks (commercial Heavy Station Kit beds when present, or framed two-tier sci-fi bunks with mattresses/pillows/ladder)
                    if (Catalog != null && Catalog.crewBunkPrefab != null)
                    {
                        PrefabFittingHelper.SpawnGrounded(Catalog.crewBunkPrefab, cRoot, "CrewBunk_Stbd_Fwd", worldFloorCenter + new Vector3(2.35f, 0f, 1.15f), Quaternion.Euler(0f, -90f, 0f), 1.20f, 2.35f, keepColliders: true);
                        PrefabFittingHelper.SpawnGrounded(Catalog.crewBunkPrefab, cRoot, "CrewBunk_Stbd_Aft", worldFloorCenter + new Vector3(2.35f, 0f, -1.65f), Quaternion.Euler(0f, -90f, 0f), 1.20f, 2.35f, keepColliders: true);
                    }
                    else
                    {
                        BuildDetailedCrewBunkUnit(cRoot, comp.LocalCenter.x + 2.45f, floorY, comp.LocalCenter.z - 0.9f);
                    }
                    // Fold-down port galley table + provisions locker
                    if (Catalog != null && Catalog.crewTablePrefab != null)
                    {
                        PrefabFittingHelper.SpawnGrounded(Catalog.crewTablePrefab, cRoot, "CrewGalleyTable", worldFloorCenter + new Vector3(-2.35f, 0f, 0.75f), Quaternion.Euler(0f, 90f, 0f), 0.92f, 1.85f, keepColliders: true);
                    }
                    else
                    {
                        Material tableMat = UrpMaterialFactory.GetOpaque("GalleyTable", new Color(0.24f, 0.28f, 0.34f), 0.45f, 0.55f);
                        CreateLocalBox(cRoot, "CrewGalleyTableTop", new Vector3(comp.LocalCenter.x - 2.45f, floorY + 0.78f, comp.LocalCenter.z + 0.75f), new Vector3(1.10f, 0.08f, 1.75f), tableMat, true);
                        CreateLocalBox(cRoot, "CrewGalleyTableLeg", new Vector3(comp.LocalCenter.x - 2.45f, floorY + 0.39f, comp.LocalCenter.z + 0.75f), new Vector3(0.22f, 0.76f, 0.22f), tableMat, false);
                    }
                    if (Catalog != null && Catalog.stationCrateProp != null)
                        PrefabFittingHelper.SpawnGrounded(Catalog.stationCrateProp, cRoot, "ProvisionsLocker", worldFloorCenter + new Vector3(-2.4f, 0f, -2.2f), Quaternion.Euler(0f, 20f, 0f), 0.95f, 1.4f, true);
                    // Wave 199: Interactive Crew Quarters Ship Log & Async Tournament Desk
                    BuildShipUtilityTerminal(
                        cRoot,
                        "CrewLogTerminal",
                        new Vector3(comp.LocalCenter.x - 2.35f, floorY, comp.LocalCenter.z - 0.55f),
                        90f,
                        "SHIP LOG",
                        "Crew Quarters Ship Log & Tournament Desk",
                        "Review voyage orders, hull status & Co-op Async Sim Tournament records",
                        "desk:ship_log");
                    break;

                case "bay":
                    // Dray-P 2-Rig Stern Vehicle Bay: RIG 1 & RIG 2 cradles + stern ramp launch console
                    Material cautionMat = UrpMaterialFactory.GetEmissive("RampCaution", new Color(0.75f, 0.52f, 0.10f), new Color(0.95f, 0.62f, 0.12f) * 1.1f);
                    CreateLocalBox(cRoot, "SternRampThreshold", new Vector3(comp.LocalCenter.x, floorY + 0.05f, comp.LocalCenter.z - comp.LocalSize.z * 0.5f + 0.65f), new Vector3(6.8f, 0.10f, 0.55f), cautionMat, false);

                    for (int rSlot = 1; rSlot <= 2; rSlot++)
                    {
                        float rx = rSlot == 1 ? -2.25f : 2.25f;
                        Vector3 rigWorld = ShipInteriorWorldOrigin + new Vector3(rx, floorY, comp.LocalCenter.z - 0.6f);
                        // The cradle stays where it is, and the rig in it comes and goes.
                        var cradle = new GameObject($"Cradle {rSlot}");
                        cradle.transform.SetParent(cRoot, false);
                        cradle.transform.SetPositionAndRotation(rigWorld, Quaternion.Euler(0f, 180f, 0f));
                        _cradleRigs[rSlot] = TacSimVehicleVisualFactory.SpawnSurfaceRover(Catalog, cradle.transform, $"RIG {rSlot}", rigWorld, 180f, isEscort: rSlot == 2).Root;
                        var col = cradle.AddComponent<BoxCollider>();
                        col.size = new Vector3(2.8f, 2.4f, 5.0f);
                        col.center = new Vector3(0f, 1.2f, 0f);

                        var rWi = cradle.AddComponent<WorldInteractable>();
                        rWi.kind = InteractableKind.VehicleBayRig;
                        rWi.promptTitle = $"Operate Rig {rSlot} (Dray-P Cradle)";
                        rWi.promptSubtitle = "Launch down stern ramp, lease rig, or open Surface Quarry HUD";
                        rWi.commandOrKey = $"rig:{rSlot}";
                        rWi.maxInteractDistance = 4.4f;
                        rWi.OnInteracted = item => OnInteractableTriggered?.Invoke(item);
                    }
                    break;
            }
        }

        private readonly Dictionary<int, GameObject> _cradleRigs = new Dictionary<int, GameObject>();

        /// <summary>A cradle of the bay holds a rig only while one stands in it. While nobody has said, both do.</summary>
        public void ShowRigs(TacSimRigBoard rigs)
        {
            foreach (var cradle in _cradleRigs)
                if (cradle.Value != null) cradle.Value.SetActive(!rigs.IsKnown || rigs.Rigs.Any(rig => rig.Slot == cradle.Key && rig.InBay));
        }

        private void BuildShipUtilityTerminal(
            Transform cRoot,
            string terminalName,
            Vector3 localFloorPos,
            float yawDeg,
            string screenTitle,
            string promptTitle,
            string promptSubtitle,
            string deskKey)
        {
            var termGo = new GameObject(terminalName);
            termGo.transform.SetParent(cRoot, false);
            termGo.transform.position = ShipInteriorWorldOrigin + localFloorPos;
            termGo.transform.rotation = Quaternion.Euler(0f, yawDeg, 0f);
            BuildConsoleBody(termGo.transform, yawDeg, 1.10f, screenTitle);

            var col = termGo.AddComponent<BoxCollider>();
            col.size = new Vector3(1.1f, 1.8f, 1.0f);
            col.center = new Vector3(0f, 0.9f, 0f);

            var wi = termGo.AddComponent<WorldInteractable>();
            wi.kind = InteractableKind.StationServiceDesk;
            wi.promptTitle = promptTitle;
            wi.promptSubtitle = promptSubtitle;
            wi.commandOrKey = deskKey;
            wi.maxInteractDistance = 3.8f;
            wi.OnInteracted = item => OnInteractableTriggered?.Invoke(item);
        }

        /// <summary>The console that the desks of the station and the bridge use. Without the bought model: a gray box whose dark screen says what it is.</summary>
        private void BuildConsoleBody(Transform console, float yawDeg, float widthM, string screenTitle)
        {
            if (Catalog != null && Catalog.stationConsoleProp != null)
            {
                StationWorldController.SpawnWallAlignedConsoleProp(Catalog.stationConsoleProp, console, "ConsoleDesk", console.position, inwardYawDeg: yawDeg, targetHeightM: 1.05f, maxDimensionM: widthM);
                return;
            }
            Material bodyMat = UrpMaterialFactory.GetOpaque("ShipConsoleBody", new Color(0.16f, 0.20f, 0.26f), 0.55f, 0.50f);
            Material screenMat = UrpMaterialFactory.GetOpaque("ShipConsoleScreenDark", new Color(0.03f, 0.05f, 0.08f), 0.60f, 0.20f);
            CreateChildBox(console, "ConsolePedestal", new Vector3(0f, 0.52f, 0f), new Vector3(widthM, 1.04f, 0.48f), bodyMat, false);
            CreateChildBox(console, "ConsoleScreen", new Vector3(0f, 1.25f, 0.14f), new Vector3(widthM * 0.9f, 0.42f, 0.08f), screenMat, false);
            // A 3D text is read from behind its own forward axis, so it turns around to face the reader.
            var title = CreateLocalTmp(console, new Vector3(0f, 1.25f, 0.19f), Quaternion.Euler(0f, 180f, 0f), screenTitle, 0.72f);
            title.name = "ConsoleTitle";
            title.alignment = TextAlignmentOptions.Center;
            title.rectTransform.sizeDelta = new Vector2(widthM * 0.85f, 0.38f);
        }

        private void BuildEngineeringSimulatorBay(Transform cRoot, ShipCompartmentDef comp, float floorY)
        {
            var bayRoot = new GameObject("EngineeringCombatSimBay").transform;
            bayRoot.SetParent(cRoot, false);

            Material shellMat = UrpMaterialFactory.GetOpaque("SimPodShell", new Color(0.16f, 0.20f, 0.26f), 0.55f, 0.48f);
            Material trimMat = UrpMaterialFactory.GetOpaque("SimPodTrim", new Color(0.10f, 0.13f, 0.18f), 0.40f, 0.52f);
            Material beaconAmberMat = UrpMaterialFactory.GetEmissive("SimPodBeaconAmber", new Color(0.85f, 0.52f, 0.10f), new Color(1.0f, 0.72f, 0.22f) * 1.35f);

            // Two angled hull-isolated armored combat simulator pods flanking forward Engineering
            for (int podIdx = 1; podIdx <= 2; podIdx++)
            {
                bool portSide = podIdx == 1;
                float xOff = portSide ? -2.35f : 2.35f;
                float zOff = 1.45f;
                float yaw = portSide ? 125f : -125f;

                var podGo = new GameObject($"ShipSimPod_{podIdx}");
                podGo.transform.SetParent(bayRoot, false);
                podGo.transform.position = ShipInteriorWorldOrigin + new Vector3(comp.LocalCenter.x + xOff, floorY, comp.LocalCenter.z + zOff);
                podGo.transform.rotation = Quaternion.Euler(0f, yaw, 0f);

                // Recessed armored cradle plinth
                CreateChildBox(podGo.transform, "PodBase", new Vector3(0f, 0.12f, 0f), new Vector3(1.18f, 0.24f, 1.56f), shellMat, false);
                // Side bolster walls + armrests
                CreateChildBox(podGo.transform, "PodSideL", new Vector3(-0.52f, 0.62f, -0.04f), new Vector3(0.14f, 0.86f, 1.36f), trimMat, false);
                CreateChildBox(podGo.transform, "PodSideR", new Vector3(0.52f, 0.62f, -0.04f), new Vector3(0.14f, 0.86f, 1.36f), trimMat, false);
                // Back shroud & upper acoustic cowl
                CreateChildBox(podGo.transform, "PodBackCowl", new Vector3(0f, 0.96f, -0.62f), new Vector3(1.16f, 1.46f, 0.18f), shellMat, false);
                CreateChildBox(podGo.transform, "PodCanopyHood", new Vector3(0f, 1.62f, -0.18f), new Vector3(1.14f, 0.14f, 0.96f), shellMat, false);
                CreateChildBox(podGo.transform, "PodStatusLed", new Vector3(0.44f, 1.64f, 0.31f), new Vector3(0.05f, 0.05f, 0.03f), beaconAmberMat, false);

                if (Catalog != null && Catalog.shipHelmSeatPrefab != null)
                {
                    PrefabFittingHelper.SpawnGrounded(
                        Catalog.shipHelmSeatPrefab,
                        podGo.transform,
                        $"SimPodSeat_{podIdx}",
                        podGo.transform.position + podGo.transform.rotation * new Vector3(0f, 0.24f, -0.16f),
                        podGo.transform.rotation,
                        0.95f,
                        1.10f,
                        keepColliders: false);
                }
                else
                {
                    CreateChildBox(podGo.transform, "PodSeatPan", new Vector3(0f, 0.48f, -0.12f), new Vector3(0.74f, 0.14f, 0.72f), trimMat, false);
                    CreateChildBox(podGo.transform, "PodSeatBack", new Vector3(0f, 0.98f, -0.44f), new Vector3(0.72f, 0.92f, 0.14f), trimMat, false);
                }

                var col = podGo.AddComponent<BoxCollider>();
                col.size = new Vector3(1.30f, 1.80f, 1.65f);
                col.center = new Vector3(0f, 0.90f, 0f);

                var wi = podGo.AddComponent<WorldInteractable>();
                wi.kind = InteractableKind.StationServiceDesk;
                wi.promptTitle = $"Combat Sim Pod #{podIdx} (Engineering)";
                wi.promptSubtitle = "Hull-isolated combat training & Async Tournaments — [E] Open Sim Bay";
                wi.commandOrKey = "desk:ship_sim";
                wi.maxInteractDistance = 3.8f;
                wi.OnInteracted = item => OnInteractableTriggered?.Invoke(item);
            }

            // Dedicated Engineering Tactical Simulator & Async Tournament Console
            var consoleGo = new GameObject("ShipSimBayConsole");
            consoleGo.transform.SetParent(bayRoot, false);
            consoleGo.transform.position = ShipInteriorWorldOrigin + new Vector3(comp.LocalCenter.x + 2.65f, floorY, comp.LocalCenter.z - 0.35f);
            const float consoleYawDeg = -90f;
            consoleGo.transform.rotation = Quaternion.Euler(0f, consoleYawDeg, 0f);
            BuildConsoleBody(consoleGo.transform, consoleYawDeg, 1.35f, "SIM BAY");

            var cCol = consoleGo.AddComponent<BoxCollider>();
            cCol.size = new Vector3(1.45f, 1.70f, 0.78f);
            cCol.center = new Vector3(0f, 0.85f, 0f);

            var cWi = consoleGo.AddComponent<WorldInteractable>();
            cWi.kind = InteractableKind.StationServiceDesk;
            cWi.promptTitle = "Engineering Combat Simulator & Async Tournament Console";
            cWi.promptSubtitle = "Launch solo drills, co-op AI skirmishes, or view Co-op Leaderboard [E]";
            cWi.commandOrKey = "desk:ship_sim";
            cWi.maxInteractDistance = 3.8f;
            cWi.OnInteracted = item => OnInteractableTriggered?.Invoke(item);
        }

        private static GameObject CreateChildBox(Transform parent, string name, Vector3 localPos, Vector3 localScale, Material mat, bool keepCollider)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            var r = go.GetComponent<Renderer>();
            if (r != null && mat != null) r.sharedMaterial = mat;
            if (!keepCollider)
            {
                var c = go.GetComponent<Collider>();
                if (c != null)
                {
                    if (Application.isPlaying) Destroy(c);
                    else DestroyImmediate(c);
                }
            }
            return go;
        }

        public void UpdateCargoVisualFill(int loadedTonnes)
        {
            if (_cargoPalletsRoot == null || Catalog == null || !Template.Compartments.TryGetValue("hold", out var hold))
                return;

            for (int i = _cargoPalletsRoot.childCount - 1; i >= 0; i--)
            {
                var ch = _cargoPalletsRoot.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(ch);
                else DestroyImmediate(ch);
            }

            int stacks = Mathf.Clamp((loadedTonnes + 11) / 12, 0, 8);
            float floorY = hold.LocalCenter.y - hold.LocalSize.y * 0.5f;
            for (int i = 0; i < stacks; i++)
            {
                float sideX = (i % 2 == 0) ? -2.85f : 2.85f;
                float zOff = -3.6f + (i / 2) * 2.4f;
                Vector3 palletWorld = ShipInteriorWorldOrigin + new Vector3(sideX, floorY, hold.LocalCenter.z + zOff);
                GameObject prefab = (i % 3 == 2 && Catalog.stationBarrelProp != null) ? Catalog.stationBarrelProp : Catalog.stationCrateProp;
                if (prefab != null)
                {
                    PrefabFittingHelper.SpawnGrounded(prefab, _cargoPalletsRoot, $"CargoLot_{i}", palletWorld, Quaternion.Euler(0f, (i * 25f) % 90f, 0f), 1.15f, 1.85f, keepColliders: true);
                }
            }
        }

        private void BuildCompanionwayRamp(Transform parent, Vector3 localBottom, Vector3 localTop, float width, Material mat, Material railMat, string name)
        {
            var root = new GameObject(name).transform;
            root.SetParent(parent, false);
            int steps = 12;
            for (int i = 0; i < steps; i++)
            {
                float t = (i + 0.5f) / steps;
                Vector3 p = Vector3.Lerp(localBottom, localTop, t);
                CreateLocalBox(root, $"Step_{i}", p, new Vector3(width, 0.26f, 0.55f), mat, true);
            }

            // Port & Starboard sloped safety handrails + stanchions (visual only so narrow companionways never snag capsules)
            Vector3 railBottom = localBottom + new Vector3(0f, 0.96f, 0f);
            Vector3 railTop = localTop + new Vector3(0f, 0.96f, 0f);
            Vector3 delta = railTop - railBottom;
            float railLen = delta.magnitude;
            if (railLen > 0.2f)
            {
                Quaternion railRot = Quaternion.LookRotation(delta.normalized, Vector3.up);
                Vector3 mid = (railBottom + railTop) * 0.5f;
                float sideX = width * 0.5f + 0.04f;

                var railL = CreateLocalBox(root, "RampRail_L", mid + new Vector3(-sideX, 0f, 0f), new Vector3(0.05f, 0.05f, railLen), railMat, false);
                railL.transform.localRotation = railRot;
                var railR = CreateLocalBox(root, "RampRail_R", mid + new Vector3(sideX, 0f, 0f), new Vector3(0.05f, 0.05f, railLen), railMat, false);
                railR.transform.localRotation = railRot;

                for (int pIdx = 0; pIdx <= 2; pIdx++)
                {
                    float pt = pIdx * 0.5f;
                    Vector3 basePt = Vector3.Lerp(localBottom, localTop, pt);
                    CreateLocalBox(root, $"RampStanchion_L_{pIdx}", basePt + new Vector3(-sideX, 0.48f, 0f), new Vector3(0.04f, 0.96f, 0.04f), railMat, false);
                    CreateLocalBox(root, $"RampStanchion_R_{pIdx}", basePt + new Vector3(sideX, 0.48f, 0f), new Vector3(0.04f, 0.96f, 0.04f), railMat, false);
                }
            }
        }

        private static void BuildDetailedCrewBunkUnit(Transform cRoot, float x, float floorY, float z)
        {
            Material frameMat = UrpMaterialFactory.GetOpaque("BunkSteelFrame", new Color(0.18f, 0.22f, 0.27f), 0.55f, 0.70f);
            Material mattressMat = UrpMaterialFactory.GetOpaque("BunkMattress", new Color(0.24f, 0.30f, 0.40f), 0.14f, 0.04f);
            Material blanketMat = UrpMaterialFactory.GetOpaque("BunkBlanket", new Color(0.19f, 0.36f, 0.34f), 0.12f, 0.02f);
            Material pillowMat = UrpMaterialFactory.GetOpaque("BunkPillow", new Color(0.76f, 0.80f, 0.84f), 0.10f, 0.02f);
            Material sconceMat = UrpMaterialFactory.GetEmissive("BunkReadingLight", new Color(0.95f, 0.84f, 0.62f), new Color(1.0f, 0.86f, 0.58f) * 1.4f);

            // 4 floor-to-ceiling vertical steel stanchions anchoring the bunk frame
            float halfW = 0.62f, halfL = 1.15f;
            CreateLocalBox(cRoot, "CrewBunkPost_FL", new Vector3(x - halfW, floorY + 1.55f, z + halfL), new Vector3(0.08f, 3.10f, 0.08f), frameMat, false);
            CreateLocalBox(cRoot, "CrewBunkPost_FR", new Vector3(x + halfW, floorY + 1.55f, z + halfL), new Vector3(0.08f, 3.10f, 0.08f), frameMat, false);
            CreateLocalBox(cRoot, "CrewBunkPost_AL", new Vector3(x - halfW, floorY + 1.55f, z - halfL), new Vector3(0.08f, 3.10f, 0.08f), frameMat, false);
            CreateLocalBox(cRoot, "CrewBunkPost_AR", new Vector3(x + halfW, floorY + 1.55f, z - halfL), new Vector3(0.08f, 3.10f, 0.08f), frameMat, false);

            // Lower & Upper bunks with bedpan, mattress, folded blanket, pillow, and reading sconce
            float[] bunkHeights = { 0.46f, 1.56f };
            for (int b = 0; b < bunkHeights.Length; b++)
            {
                float by = floorY + bunkHeights[b];
                string tag = b == 0 ? "Lower" : "Upper";
                CreateLocalBox(cRoot, $"CrewBunk_{tag}_Pan", new Vector3(x, by, z), new Vector3(1.26f, 0.14f, 2.30f), frameMat, b == 0);
                CreateLocalBox(cRoot, $"CrewBunk_{tag}_Mattress", new Vector3(x, by + 0.15f, z), new Vector3(1.14f, 0.18f, 2.16f), mattressMat, false);
                CreateLocalBox(cRoot, $"CrewBunk_{tag}_Blanket", new Vector3(x, by + 0.25f, z - 0.34f), new Vector3(1.16f, 0.05f, 1.38f), blanketMat, false);
                CreateLocalBox(cRoot, $"CrewBunk_{tag}_Pillow", new Vector3(x, by + 0.28f, z + 0.78f), new Vector3(0.84f, 0.12f, 0.42f), pillowMat, false);
                CreateLocalBox(cRoot, $"CrewBunk_{tag}_Light", new Vector3(x + 0.54f, by + 0.62f, z + 0.84f), new Vector3(0.08f, 0.08f, 0.28f), sconceMat, false);
            }
            // Upper bunk safety guard rail + access ladder rungs
            CreateLocalBox(cRoot, "CrewBunk_UpperGuardRail", new Vector3(x - halfW, floorY + 1.88f, z - 0.15f), new Vector3(0.05f, 0.16f, 1.55f), frameMat, false);
            for (int r = 0; r < 5; r++)
                CreateLocalBox(cRoot, $"CrewBunk_LadderRung_{r}", new Vector3(x - halfW - 0.04f, floorY + 0.32f + r * 0.32f, z + 0.72f), new Vector3(0.04f, 0.04f, 0.44f), frameMat, false);
        }

        /// <summary>How wide the opening is in a wall between two compartments.</summary>
        private static float HatchWidth(float sharedSpanWidth) => Mathf.Clamp(sharedSpanWidth - 1.4f, 2.3f, 2.8f);

        private static Vector3 ComputeCompartmentBoundaryMidpoint(ShipCompartmentDef cA, ShipCompartmentDef cB, out bool spansAlongZ, out float sharedSpanWidth, out bool touches)
        {
            touches = false;
            spansAlongZ = true;
            sharedSpanWidth = Mathf.Min(cA.LocalSize.x, cB.LocalSize.x);
            if (Mathf.Abs(cA.LocalCenter.y - cB.LocalCenter.y) >= 0.5f)
                return (cA.LocalCenter + cB.LocalCenter) * 0.5f;

            float aMinX = cA.LocalCenter.x - cA.LocalSize.x * 0.5f;
            float aMaxX = cA.LocalCenter.x + cA.LocalSize.x * 0.5f;
            float aMinZ = cA.LocalCenter.z - cA.LocalSize.z * 0.5f;
            float aMaxZ = cA.LocalCenter.z + cA.LocalSize.z * 0.5f;

            float bMinX = cB.LocalCenter.x - cB.LocalSize.x * 0.5f;
            float bMaxX = cB.LocalCenter.x + cB.LocalSize.x * 0.5f;
            float bMinZ = cB.LocalCenter.z - cB.LocalSize.z * 0.5f;
            float bMaxZ = cB.LocalCenter.z + cB.LocalSize.z * 0.5f;

            float yMid = (cA.LocalCenter.y + cB.LocalCenter.y) * 0.5f;

            // Touching along Z plane (e.g. Airlock <-> Passage at Z=10, Passage <-> Crew at Z=-2, Hold <-> Engineering at Z=-4)
            if (Mathf.Abs(aMaxZ - bMinZ) < 0.6f || Mathf.Abs(aMinZ - bMaxZ) < 0.6f)
            {
                touches = true;
                spansAlongZ = true;
                float seamZ = Mathf.Abs(aMaxZ - bMinZ) < 0.6f ? (aMaxZ + bMinZ) * 0.5f : (aMinZ + bMaxZ) * 0.5f;
                float oxMin = Mathf.Max(aMinX, bMinX);
                float oxMax = Mathf.Min(aMaxX, bMaxX);
                sharedSpanWidth = Mathf.Max(2.8f, oxMax - oxMin);
                return new Vector3((oxMin + oxMax) * 0.5f, yMid, seamZ);
            }

            // Touching along X plane (e.g. Passage <-> Relay at X=+2.75)
            if (Mathf.Abs(aMaxX - bMinX) < 0.6f || Mathf.Abs(aMinX - bMaxX) < 0.6f)
            {
                touches = true;
                spansAlongZ = false;
                float seamX = Mathf.Abs(aMaxX - bMinX) < 0.6f ? (aMaxX + bMinX) * 0.5f : (aMinX + bMaxX) * 0.5f;
                float ozMin = Mathf.Max(aMinZ, bMinZ);
                float ozMax = Mathf.Min(aMaxZ, bMaxZ);
                sharedSpanWidth = Mathf.Max(2.8f, ozMax - ozMin);
                return new Vector3(seamX, yMid, (ozMin + ozMax) * 0.5f);
            }

            return (cA.LocalCenter + cB.LocalCenter) * 0.5f;
        }

        private void BuildShipExitTriggers()
        {
            Material frameBulkheadMat = UrpMaterialFactory.GetOpaque("ShipDoorBulkhead", new Color(0.24f, 0.28f, 0.34f), 0.45f, 0.60f);
            Material trimMat = UrpMaterialFactory.GetOpaque("ShipDoorTrim", new Color(0.16f, 0.20f, 0.25f), 0.60f, 0.72f);

            foreach (var ex in Template.Exits)
            {
                if (!Template.Compartments.TryGetValue(ex.From, out var cA) || !Template.Compartments.TryGetValue(ex.To, out var cB))
                    continue;

                bool sameDeck = Mathf.Abs(cA.LocalCenter.y - cB.LocalCenter.y) < 0.5f;
                Vector3 mid = ComputeCompartmentBoundaryMidpoint(cA, cB, out bool spansAlongZ, out float spanW, out _);
                Vector3 axis = (cB.LocalCenter - cA.LocalCenter).normalized;

                var go = new GameObject($"ShipPortal_{ex.From}_{ex.To}");
                go.transform.SetParent(transform, false);
                go.transform.localPosition = mid;

                var bc = go.AddComponent<BoxCollider>();
                bc.isTrigger = true;
                bc.size = spansAlongZ ? new Vector3(3.2f, 2.8f, 1.8f) : new Vector3(1.8f, 2.8f, 3.2f);

                var trig = go.AddComponent<ExitPortalTrigger>();
                trig.roomA = ex.From;
                trig.roomB = ex.To;
                trig.commandAToB = TacSimContentLoader.FormatShipTraversalCommand(ex.ForwardCommand, ex.IsStaticAction) ?? string.Empty;
                trig.commandBToA = TacSimContentLoader.FormatShipTraversalCommand(ex.ReverseCommand, ex.IsStaticAction) ?? string.Empty;
                trig.labelAToB = ex.ForwardLabel;
                trig.labelBToA = ex.ReverseLabel;
                trig.axisAToB = axis;
                trig.OnPortalCrossed = (p, target, cmd) => OnPortalCrossed?.Invoke(p, target, cmd);

                float flY = Mathf.Min(cA.LocalCenter.y - cA.LocalSize.y * 0.5f, cB.LocalCenter.y - cB.LocalSize.y * 0.5f);
                float deckH = Mathf.Min(cA.LocalSize.y, cB.LocalSize.y);
                float localFloorY = flY - mid.y;

                // Flush floor threshold strip (never floating at chest height!)
                if (sameDeck)
                {
                    float doorW = HatchWidth(spanW);
                    float doorH = Mathf.Min(2.48f, deckH - 0.35f);
                    Vector3 stripSize = spansAlongZ ? new Vector3(doorW, 0.04f, 0.18f) : new Vector3(0.18f, 0.04f, doorW);
                    CreateLocalBox(go.transform, "HatchStrip", new Vector3(0f, localFloorY + 0.02f, 0f), stripSize, trimMat, false);

                    // Flush full-height architectural bulkhead frame sealing cleanly to both sidewalls and ceiling
                    float sideW = Mathf.Max(0.25f, (spanW - doorW) * 0.5f);
                    float lintelH = Mathf.Max(0.24f, deckH - doorH);
                    float thickness = 0.24f;
                    if (spansAlongZ)
                    {
                        CreateLocalBox(go.transform, "BulkheadJamb_Port", new Vector3(-(doorW * 0.5f + sideW * 0.5f), localFloorY + deckH * 0.5f, 0f), new Vector3(sideW, deckH, thickness), frameBulkheadMat, true);
                        CreateLocalBox(go.transform, "BulkheadJamb_Stbd", new Vector3(doorW * 0.5f + sideW * 0.5f, localFloorY + deckH * 0.5f, 0f), new Vector3(sideW, deckH, thickness), frameBulkheadMat, true);
                        CreateLocalBox(go.transform, "BulkheadLintel", new Vector3(0f, localFloorY + doorH + lintelH * 0.5f, 0f), new Vector3(doorW + 0.16f, lintelH, thickness), frameBulkheadMat, false);
                        CreateLocalBox(go.transform, "DoorTrim_Port", new Vector3(-doorW * 0.5f, localFloorY + doorH * 0.5f, 0f), new Vector3(0.12f, doorH, thickness + 0.06f), trimMat, false);
                        CreateLocalBox(go.transform, "DoorTrim_Stbd", new Vector3(doorW * 0.5f, localFloorY + doorH * 0.5f, 0f), new Vector3(0.12f, doorH, thickness + 0.06f), trimMat, false);
                        CreateLocalBox(go.transform, "DoorTrim_Top", new Vector3(0f, localFloorY + doorH, 0f), new Vector3(doorW + 0.14f, 0.12f, thickness + 0.06f), trimMat, false);
                    }
                    else
                    {
                        CreateLocalBox(go.transform, "BulkheadJamb_Aft", new Vector3(0f, localFloorY + deckH * 0.5f, -(doorW * 0.5f + sideW * 0.5f)), new Vector3(thickness, deckH, sideW), frameBulkheadMat, true);
                        CreateLocalBox(go.transform, "BulkheadJamb_Fwd", new Vector3(0f, localFloorY + deckH * 0.5f, doorW * 0.5f + sideW * 0.5f), new Vector3(thickness, deckH, sideW), frameBulkheadMat, true);
                        CreateLocalBox(go.transform, "BulkheadLintel", new Vector3(0f, localFloorY + doorH + lintelH * 0.5f, 0f), new Vector3(thickness, lintelH, doorW + 0.16f), frameBulkheadMat, false);
                        CreateLocalBox(go.transform, "DoorTrim_Aft", new Vector3(0f, localFloorY + doorH * 0.5f, -doorW * 0.5f), new Vector3(thickness + 0.06f, doorH, 0.12f), trimMat, false);
                        CreateLocalBox(go.transform, "DoorTrim_Fwd", new Vector3(0f, localFloorY + doorH * 0.5f, doorW * 0.5f), new Vector3(thickness + 0.06f, doorH, 0.12f), trimMat, false);
                        CreateLocalBox(go.transform, "DoorTrim_Top", new Vector3(0f, localFloorY + doorH, 0f), new Vector3(thickness + 0.06f, 0.12f, doorW + 0.14f), trimMat, false);
                    }
                }
            }
        }

        private const string StepAshoreLine = "Step out into the Berth Gallery (+ship/leave)";

        private void BuildAirlockOuterHatch()
        {
            if (!Template.Compartments.TryGetValue("airlock", out var airlock)) return;
            float floorY = airlock.LocalCenter.y - airlock.LocalSize.y * 0.5f;
            Vector3 localPos = new Vector3(0f, floorY + 1.5f, airlock.LocalCenter.z + airlock.LocalSize.z * 0.5f - 0.25f);

            // Uniform-scale (1,1,1) root so child VattalusOuterLock prefab never inherits (2.2, 2.6, 0.35) cube distortion!
            var hatchRoot = new GameObject("OuterAirlockDoor");
            hatchRoot.transform.SetParent(transform, false);
            hatchRoot.transform.localPosition = localPos;
            hatchRoot.transform.localScale = Vector3.one;

            var bc = hatchRoot.AddComponent<BoxCollider>();
            bc.size = new Vector3(2.2f, 2.6f, 0.35f);

            CreateLocalBox(hatchRoot.transform, "OuterAirlockLeaf", Vector3.zero, new Vector3(2.2f, 2.6f, 0.35f),
                UrpMaterialFactory.GetEmissive("AirlockSeal", new Color(0.18f, 0.32f, 0.22f), new Color(0.15f, 0.9f, 0.45f) * 1.2f), false);

            if (Catalog != null && Catalog.shipAirlockDoorPrefab != null)
            {
                Vector3 doorWorldFloor = ShipInteriorWorldOrigin + new Vector3(0f, floorY, airlock.LocalCenter.z + airlock.LocalSize.z * 0.5f - 0.32f);
                PrefabFittingHelper.SpawnGrounded(Catalog.shipAirlockDoorPrefab, hatchRoot.transform, "VattalusOuterLock", doorWorldFloor, Quaternion.identity, 2.95f, 3.4f, keepColliders: false);
            }

            _airlockLeaveInteractable = hatchRoot.AddComponent<WorldInteractable>();
            _airlockLeaveInteractable.kind = InteractableKind.AirlockDisembark;
            _airlockLeaveInteractable.promptTitle = "Cycle Outer Lock Ashore";
            _airlockLeaveInteractable.promptSubtitle = StepAshoreLine;
            _airlockLeaveInteractable.commandOrKey = "+ship/leave";
            _airlockLeaveInteractable.maxInteractDistance = 3.8f;
            _airlockLeaveInteractable.OnInteracted = item => OnInteractableTriggered?.Invoke(item);
        }

        private void BuildBridgeHoloAndHelm()
        {
            if (!Template.Compartments.TryGetValue("bridge", out var bridge)) return;
            float floorY = bridge.LocalCenter.y - bridge.LocalSize.y * 0.5f;

            // Uniform-scale (1,1,1) HoloTankPedestal root so HoloProjectorDisc & HoloTankContacts blips are never stretched by (1.8, 1.1, 1.8)!
            var holoRoot = new GameObject("HoloTankPedestal");
            holoRoot.transform.SetParent(transform, false);
            holoRoot.transform.localPosition = new Vector3(0f, floorY + 0.55f, bridge.LocalCenter.z + 0.5f);
            holoRoot.transform.localScale = Vector3.one;

            CreateLocalBox(holoRoot.transform, "HoloTankPedestalBase", Vector3.zero, new Vector3(1.8f, 1.1f, 1.8f),
                UrpMaterialFactory.GetOpaque("HoloBase", new Color(0.12f, 0.16f, 0.22f), 0.6f, 0.6f), true);

            var holoDisc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            holoDisc.name = "HoloProjectorDisc";
            holoDisc.transform.SetParent(holoRoot.transform, false);
            holoDisc.transform.localPosition = new Vector3(0f, 0.58f, 0f);
            holoDisc.transform.localScale = new Vector3(1.52f, 0.04f, 1.52f);
            var discCol = holoDisc.GetComponent<Collider>();
            if (discCol != null) { if (Application.isPlaying) Destroy(discCol); else DestroyImmediate(discCol); }
            // Dark smoked-glass projector lens well so planets, orbits & labels pop with crisp contrast instead of a solid flat cyan glare
            holoDisc.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetOpaque("HoloLensWell", new Color(0.03f, 0.09f, 0.14f), 0.72f, 0.55f);

            // Crisp luminous projector emitter rim around the recessed lens well
            var rimGo = new GameObject("HoloEmitterRimRing");
            rimGo.transform.SetParent(holoRoot.transform, false);
            rimGo.transform.localPosition = new Vector3(0f, 0.625f, 0f);
            var rimLr = rimGo.AddComponent<LineRenderer>();
            rimLr.useWorldSpace = false;
            rimLr.loop = true;
            rimLr.startWidth = 0.018f;
            rimLr.endWidth = 0.018f;
            rimLr.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("HoloRimGlow", new Color(0.22f, 0.86f, 1.0f, 0.85f));
            const int RimSegs = 48;
            rimLr.positionCount = RimSegs;
            for (int rs = 0; rs < RimSegs; rs++)
            {
                float a = (rs / (float)RimSegs) * Mathf.PI * 2f;
                rimLr.SetPosition(rs, new Vector3(Mathf.Cos(a) * 0.77f, 0f, Mathf.Sin(a) * 0.77f));
            }

            _holotankBlipsRoot = new GameObject("HoloTankContacts").transform;
            _holotankBlipsRoot.SetParent(holoRoot.transform, false);
            _holotankBlipsRoot.localPosition = new Vector3(0f, 1.05f, 0f);
            _holotankBlipsRoot.localScale = Vector3.one;

            _holotankTacticalOverlayRoot = new GameObject("HoloTankTacticalOverlays").transform;
            _holotankTacticalOverlayRoot.SetParent(holoRoot.transform, false);
            _holotankTacticalOverlayRoot.localPosition = new Vector3(0f, 1.05f, 0f);
            _holotankTacticalOverlayRoot.localScale = Vector3.one;

            _holotankCombatVfxRoot = new GameObject("HoloTankCombatVfx").transform;
            _holotankCombatVfxRoot.SetParent(holoRoot.transform, false);
            _holotankCombatVfxRoot.localPosition = new Vector3(0f, 1.05f, 0f);
            _holotankCombatVfxRoot.localScale = Vector3.one;
            BuildHoloCombatVfxPrimitives(_holotankCombatVfxRoot);

            var statusBbGo = new GameObject("HoloTankStatusBanner");
            statusBbGo.transform.SetParent(holoRoot.transform, false);
            statusBbGo.transform.localPosition = new Vector3(0f, 1.56f, 0f);
            var statusBb = statusBbGo.AddComponent<WorldBillboard>();
            var statusTxtGo = new GameObject("StatusText");
            statusTxtGo.transform.SetParent(statusBbGo.transform, false);
            _holotankStatusText = statusTxtGo.AddComponent<TextMeshPro>();
            _holotankStatusText.richText = false;
            _holotankStatusText.text = "HOLOTANK STANDBY — NO TELEMETRY";
            _holotankStatusText.fontSize = 0.62f;
            _holotankStatusText.color = new Color(0.55f, 0.88f, 1.0f, 0.92f);
            _holotankStatusText.alignment = TextAlignmentOptions.Center;
            _holotankStatusText.textWrappingMode = TextWrappingModes.NoWrap;
            _holotankStatusText.rectTransform.sizeDelta = new Vector2(2.6f, 0.24f);
            statusBb.NameplateText = _holotankStatusText;

            if (BridgeHoloCenter == null)
            {
                BridgeHoloCenter = new GameObject("BridgeHoloCenterPivot").transform;
                BridgeHoloCenter.SetParent(transform, false);
            }
            BridgeHoloCenter.localPosition = holoRoot.transform.localPosition + new Vector3(0f, 1.05f, 0f);
            BridgeHoloCenter.localRotation = Quaternion.identity;

            BuildBridgeHoloProjectorGrid(holoRoot.transform);

            // Seed default holo sun/Ceres + ship blip until live space.holotank arrives
            PopulateHoloBlips(null);

            // Forward Acceleration Couch (Helm Station) + Vattalus VA_Seat01_Red_Prefab dual command/ops seats & forward consoles
            var helmCouch = CreateLocalBox(transform, "HelmAccelerationCouch", new Vector3(0f, floorY + 0.42f, bridge.LocalCenter.z + 2.5f), new Vector3(1.1f, 0.82f, 1.1f),
                UrpMaterialFactory.GetEmissive("HelmSeat", new Color(0.18f, 0.26f, 0.36f), new Color(0.12f, 0.55f, 0.9f) * 0.45f), true);

            if (Catalog != null)
            {
                Vector3 helmFloorWorld = ShipInteriorWorldOrigin + new Vector3(0f, floorY, bridge.LocalCenter.z + 2.5f);
                if (Catalog.shipHelmSeatPrefab != null)
                {
                    var mr = helmCouch.GetComponent<MeshRenderer>();
                    if (mr != null) mr.enabled = false; // Hide placeholder cube when commercial Vattalus crash couch is present
                    PrefabFittingHelper.SpawnGrounded(Catalog.shipHelmSeatPrefab, transform, "CommandCrashCouch", helmFloorWorld, Quaternion.identity, 1.32f, 1.5f, keepColliders: false);
                    PrefabFittingHelper.SpawnGrounded(Catalog.shipHelmSeatPrefab, transform, "OpsCrashCouch", helmFloorWorld + new Vector3(-1.65f, 0f, -0.15f), Quaternion.Euler(0f, 10f, 0f), 1.32f, 1.5f, keepColliders: false);
                }
                if (Catalog.stationConsoleProp != null)
                {
                    StationWorldController.SpawnWallAlignedConsoleProp(Catalog.stationConsoleProp, transform, "HelmFlightDesk", helmFloorWorld + new Vector3(0f, 0f, 1.15f), inwardYawDeg: 180f, targetHeightM: 1.05f, maxDimensionM: 1.6f);
                    StationWorldController.SpawnWallAlignedConsoleProp(Catalog.stationConsoleProp, transform, "OpsSensorDesk", helmFloorWorld + new Vector3(-1.65f, 0f, 1.0f), inwardYawDeg: 190f, targetHeightM: 1.05f, maxDimensionM: 1.6f);
                }
            }

            HelmSeatStandSpot = new GameObject("HelmStandSpot").transform;
            HelmSeatStandSpot.SetParent(transform, false);
            HelmSeatStandSpot.localPosition = new Vector3(0f, floorY + 0.15f, bridge.LocalCenter.z + 2.5f);

            // Clear bridge deck spot beside/aft of the helm chair so standing up never lands on top of the chair collider
            HelmDismountSpot = new GameObject("HelmDismountSpot").transform;
            HelmDismountSpot.SetParent(transform, false);
            HelmDismountSpot.localPosition = new Vector3(1.45f, floorY + 0.08f, bridge.LocalCenter.z + 1.85f);

            if (BridgeCameraAnchor == null)
            {
                BridgeCameraAnchor = new GameObject("BridgeHoloCameraAnchor").transform;
                BridgeCameraAnchor.SetParent(transform, false);
            }
            BridgeCameraAnchor.localPosition = new Vector3(2.4f, floorY + 2.4f, bridge.LocalCenter.z - 1.2f);
            BridgeCameraAnchor.localRotation = Quaternion.Euler(24f, -32f, 0f);

            var helmWi = helmCouch.AddComponent<WorldInteractable>();
            helmWi.kind = InteractableKind.BridgeHelmSeat;
            helmWi.promptTitle = "Take Bridge Helm & Orbital Canopy";
            helmWi.promptSubtitle = "Switch to 3D Space Flight / Undock / 6-DOF Docking";
            helmWi.commandOrKey = "seat:helm";
            helmWi.maxInteractDistance = 3.8f;
            helmWi.OnInteracted = item => OnInteractableTriggered?.Invoke(item);
        }

        private void BuildBridgeHoloProjectorGrid(Transform holoRoot)
        {
            _holoGridLines.Clear();
            HoloGridRingCount = 0;

            var gridGo = new GameObject("HoloProjectorGrid");
            gridGo.transform.SetParent(holoRoot, false);
            gridGo.transform.localPosition = new Vector3(0f, 1.05f, 0f);
            _holoGridRoot = gridGo.transform;

            Material ringMat = UrpMaterialFactory.GetHologramUnlit("BridgeHoloGrid_Normal", new Color(0.22f, 0.82f, 1.0f, 0.34f));
            float[] radii = { 0.24f, 0.48f, 0.72f };
            const int Segments = 40;
            for (int r = 0; r < radii.Length; r++)
            {
                var rGo = new GameObject($"HoloRangeRing_{r}");
                rGo.transform.SetParent(_holoGridRoot, false);
                var lr = rGo.AddComponent<LineRenderer>();
                lr.useWorldSpace = false;
                lr.loop = true;
                lr.startWidth = 0.008f;
                lr.endWidth = 0.008f;
                lr.sharedMaterial = ringMat;
                lr.positionCount = Segments;
                float rad = radii[r];
                for (int s = 0; s < Segments; s++)
                {
                    float ang = (s / (float)Segments) * Mathf.PI * 2f;
                    lr.SetPosition(s, new Vector3(Mathf.Cos(ang) * rad, 0f, Mathf.Sin(ang) * rad));
                }
                _holoGridLines.Add(lr);
                HoloGridRingCount++;
            }

            // Cardinal reticle axes across the holo projection plane
            for (int a = 0; a < 2; a++)
            {
                var axGo = new GameObject(a == 0 ? "HoloAxisX" : "HoloAxisZ");
                axGo.transform.SetParent(_holoGridRoot, false);
                var lr = axGo.AddComponent<LineRenderer>();
                lr.useWorldSpace = false;
                lr.positionCount = 2;
                lr.startWidth = 0.006f;
                lr.endWidth = 0.006f;
                lr.sharedMaterial = ringMat;
                if (a == 0)
                {
                    lr.SetPosition(0, new Vector3(-0.74f, 0f, 0f));
                    lr.SetPosition(1, new Vector3(0.74f, 0f, 0f));
                }
                else
                {
                    lr.SetPosition(0, new Vector3(0f, 0f, -0.74f));
                    lr.SetPosition(1, new Vector3(0f, 0f, 0.74f));
                }
                _holoGridLines.Add(lr);
            }

            // Rotating radar sweep beam
            var sweepGo = new GameObject("HoloSweepArm");
            sweepGo.transform.SetParent(_holoGridRoot, false);
            var sweepLr = sweepGo.AddComponent<LineRenderer>();
            sweepLr.useWorldSpace = false;
            sweepLr.positionCount = 2;
            sweepLr.startWidth = 0.012f;
            sweepLr.endWidth = 0.004f;
            sweepLr.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("BridgeHoloSweepMat", new Color(0.35f, 0.96f, 1.0f, 0.62f));
            sweepLr.SetPosition(0, Vector3.zero);
            sweepLr.SetPosition(1, new Vector3(0f, 0f, 0.72f));
            _holoSweepArm = sweepGo.transform;

            var solarRingsGo = new GameObject("HoloSolarOrbitRings");
            solarRingsGo.transform.SetParent(_holoGridRoot, false);
            _holoSolarOrbitRingsRoot = solarRingsGo.transform;
        }

        private void ClearHoloSolarOrbitRings()
        {
            if (_holoSolarOrbitRingsRoot == null) return;
            for (int i = _holoSolarOrbitRingsRoot.childCount - 1; i >= 0; i--)
            {
                var ch = _holoSolarOrbitRingsRoot.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(ch);
                else DestroyImmediate(ch);
            }
        }

        private void Update()
        {
            if (_vistaPlanetTransform != null)
                _vistaPlanetTransform.Rotate(Vector3.up, Time.deltaTime * 1.1f, UnityEngine.Space.Self);

            if (_holoSweepArm != null)
                _holoSweepArm.Rotate(0f, Time.deltaTime * 44f, 0f, UnityEngine.Space.Self);

            if (_bridgeMainLight != null && ActiveAlertLevel != ShipAlertLevel.Normal)
            {
                float rate = ActiveAlertLevel == ShipAlertLevel.RedAlert ? 6.5f : 2.8f;
                float pulse = 0.65f + 0.35f * Mathf.Sin(Time.time * rate);
                _bridgeMainLight.intensity = InteriorLighting.ShipLamp * (ActiveAlertLevel == ShipAlertLevel.RedAlert ? (0.77f + 0.63f * pulse) : (0.88f + 0.25f * pulse));
            }

            if (_holotankBlipsRoot != null)
            {
                _holoSpinDeg = (_holoSpinDeg + Time.deltaTime * 16f) % 360f;
                var holoRot = Quaternion.Euler(0f, _holoSpinDeg, 0f);
                _holotankBlipsRoot.localRotation = holoRot;
                if (_holotankTacticalOverlayRoot != null)
                    _holotankTacticalOverlayRoot.localRotation = holoRot;
                if (_holotankCombatVfxRoot != null)
                    _holotankCombatVfxRoot.localRotation = holoRot;
                StepHoloCombatVfx(Time.deltaTime);

                if (_holoTransitShipMarker != null)
                {
                    float pulse = 0.095f * (1f + 0.16f * Mathf.Sin(Time.time * 4.2f));
                    _holoTransitShipMarker.localScale = Vector3.one * pulse;
                }

                bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
                if (!overUi && Input.GetMouseButtonDown(0) && _holoClickNodes.Count > 0)
                {
                    Camera cam = Camera.main;
                    if (cam != null && Vector3.Distance(cam.transform.position, _holotankBlipsRoot.position) < 16f)
                    {
                        Ray ray = cam.ScreenPointToRay(Input.mousePosition);
                        if (Physics.Raycast(ray, out RaycastHit hit, 18f))
                        {
                            var marker = hit.transform.GetComponentInParent<BridgeHoloMarker>();
                            if (marker != null)
                                TryHandleHoloMarkerClick(marker);
                        }
                    }
                }
            }

            float dt = Mathf.Max(0.001f, Time.deltaTime);
            foreach (var kv in _crewActors)
            {
                var actorGo = kv.Value;
                if (actorGo == null || !_crewTargetPositions.TryGetValue(kv.Key, out Vector3 targetPos))
                    continue;

                Vector3 curPos = actorGo.transform.position;
                if (_crewVia.TryGetValue(kv.Key, out Vector3 door))
                {
                    if ((door - curPos).magnitude > 0.02f) targetPos = door;
                    else _crewVia.Remove(kv.Key);
                }
                Vector3 delta = targetPos - curPos;
                float dist = delta.magnitude;
                _crewSpawners.TryGetValue(kv.Key, out var spawner);

                if (dist > 0.02f)
                {
                    float stepSpeed = Gait.PaceOver(dist);
                    actorGo.transform.position = Vector3.MoveTowards(curPos, targetPos, stepSpeed * dt);
                    Vector3 flat = new Vector3(delta.x, 0f, delta.z);
                    if (flat.sqrMagnitude > 0.001f)
                    {
                        Quaternion face = Quaternion.LookRotation(flat.normalized, Vector3.up);
                        actorGo.transform.rotation = Quaternion.Slerp(actorGo.transform.rotation, face, dt * 8f);
                    }
                    spawner?.UpdateLocomotion(stepSpeed, false, false, dt);
                }
                else
                {
                    actorGo.transform.position = targetPos;
                    float crewLookYaw = 0f;
                    float crewLookPitch = 0f;
                    bool isSpeaking = _crewBillboards.TryGetValue(kv.Key, out var speechBb) && speechBb != null && speechBb.IsSpeechActive;
                    if (PlayerTransform != null)
                    {
                        float curYaw = actorGo.transform.eulerAngles.y;
                        CharacterVisualSpawner.ComputeConversationalAttention(
                            curYaw,
                            targetPos,
                            PlayerTransform.position,
                            isSpeaking,
                            dt,
                            out float nextBodyYaw,
                            out crewLookYaw,
                            out crewLookPitch);
                        if (Mathf.Abs(Mathf.DeltaAngle(curYaw, nextBodyYaw)) > 0.05f)
                            actorGo.transform.rotation = Quaternion.Euler(0f, nextBodyYaw, 0f);
                    }
                    spawner?.UpdateLocomotion(0f, false, false, dt, 0f, 0f, crewLookYaw, 0f, crewLookPitch);
                }
            }
        }

        private static string NormalizeUnitId(string unitId)
        {
            if (string.IsNullOrWhiteSpace(unitId))
                return "tacsim.unit.dray";
            string trimmed = unitId.Trim().ToLowerInvariant();
            return trimmed.StartsWith("tacsim.unit.", StringComparison.Ordinal)
                ? trimmed
                : "tacsim.unit." + trimmed;
        }

        public bool TryResolveCompartmentFromRoomView(MushRoomView rv, out string compartmentId)
        {
            compartmentId = null;
            if (rv == null) return false;
            if (rv.TacSim != null && rv.TacSim.Mode == "interior" && !string.IsNullOrEmpty(rv.TacSim.RoomTemplateId))
            {
                if (!string.IsNullOrEmpty(rv.TacSim.Unit))
                {
                    string normalizedUnit = NormalizeUnitId(rv.TacSim.Unit);
                    if (!string.Equals(NormalizeUnitId(LoadedUnitId), normalizedUnit, StringComparison.OrdinalIgnoreCase))
                    {
                        BuildInterior(Catalog, normalizedUnit);
                    }
                }
                compartmentId = rv.TacSim.RoomTemplateId;
                return true;
            }

            // Fallback match by Dray compartment name/description for servers not yet publishing ambient["tacsim"]
            if (Template != null && !string.IsNullOrEmpty(rv.Name))
            {
                string trimmed = rv.Name.Trim();
                foreach (var kv in Template.Compartments)
                {
                    if (string.Equals(kv.Value.Name, trimmed, StringComparison.OrdinalIgnoreCase) ||
                        trimmed.EndsWith(" - " + kv.Value.Name, StringComparison.OrdinalIgnoreCase) ||
                        trimmed.EndsWith(" — " + kv.Value.Name, StringComparison.OrdinalIgnoreCase))
                    {
                        compartmentId = kv.Key;
                        return true;
                    }
                }
            }
            return false;
        }

        public void ApplyRoomView(MushRoomView rv)
        {
            ApplyRoomView(rv, null);
        }

        public void ApplyRoomView(MushRoomView rv, string selfActorId)
        {
            if (!TryResolveCompartmentFromRoomView(rv, out string resolvedComp))
                return;

            ActiveCompartmentId = resolvedComp;
            if (_airlockLeaveInteractable != null)
            {
                _airlockLeaveInteractable.promptSubtitle = StepAshoreLine;
                _airlockLeaveInteractable.commandOrKey = "+ship/leave";
                if (rv.TacSim == null)
                {
                    _airlockLeaveInteractable.promptTitle = "Cycle Outer Airlock (+ship/leave)";
                }
                else if (rv.TacSim.SettledPad)
                {
                    // On a pad the ship is docked too, and nobody steps out.
                    TacSimTradeAndShipState.VenueNamed(rv.TacSim.Port, out string port);
                    _airlockLeaveInteractable.promptTitle = TacSim.UI.TacSimPadRule.LockTitle;
                    _airlockLeaveInteractable.promptSubtitle = TacSim.UI.TacSimPadRule.LockLine(port, Template.Compartments.ContainsKey("bay"));
                    _airlockLeaveInteractable.commandOrKey = string.Empty;
                }
                else
                {
                    _airlockLeaveInteractable.promptTitle = rv.TacSim.Docked
                        ? $"Disembark {rv.TacSim.HullName} to {rv.TacSim.Port}"
                        : "Outer Airlock Sealed (Under Way)";
                }
            }

            if (rv.TacSim != null && !string.IsNullOrEmpty(rv.TacSim.Port))
                ApplyVistaPortTheme(rv.TacSim.Port);

            SyncPeople(rv, selfActorId);
        }

        /// <summary>The figures of the people in the compartment where the player stands, and nothing else of the view.</summary>
        public void SyncPeople(MushRoomView rv, string selfActorId) =>
            SyncCompartmentOccupants(rv, selfActorId, ActiveCompartmentId);

        public void SetAlertLevel(ShipAlertLevel level)
        {
            if (ActiveAlertLevel == level) return;
            ActiveAlertLevel = level;
            ApplyAlertLightingVisuals();
            OnAlertLevelChanged?.Invoke(level);
        }

        private static Material AlertStripDark() =>
            UrpMaterialFactory.GetOpaque("BridgeAlert_Off", new Color(0.07f, 0.10f, 0.14f), 0.35f, 0.30f);

        private void ApplyAlertLightingVisuals()
        {
            if (_bridgeMainLight != null)
            {
                switch (ActiveAlertLevel)
                {
                    case ShipAlertLevel.RedAlert:
                        _bridgeMainLight.color = new Color(1.0f, 0.24f, 0.18f);
                        _bridgeMainLight.intensity = InteriorLighting.ShipLamp * 1.2f;
                        break;
                    case ShipAlertLevel.Caution:
                        _bridgeMainLight.color = new Color(1.0f, 0.74f, 0.32f);
                        _bridgeMainLight.intensity = InteriorLighting.ShipLamp * 1.05f;
                        break;
                    default:
                        _bridgeMainLight.color = new Color(0.85f, 0.94f, 1.0f);
                        _bridgeMainLight.intensity = InteriorLighting.ShipLamp;
                        break;
                }
            }
            if (_bridgeAlertStripRenderer != null)
            {
                Material m = ActiveAlertLevel == ShipAlertLevel.RedAlert
                    ? UrpMaterialFactory.GetEmissive("BridgeAlert_Red", new Color(0.85f, 0.14f, 0.12f), new Color(1.0f, 0.22f, 0.16f) * 2.4f)
                    : (ActiveAlertLevel == ShipAlertLevel.Caution
                        ? UrpMaterialFactory.GetEmissive("BridgeAlert_Amber", new Color(0.82f, 0.54f, 0.12f), new Color(1.0f, 0.72f, 0.20f) * 1.8f)
                        : AlertStripDark());
                _bridgeAlertStripRenderer.sharedMaterial = m;
            }
            if (_holoGridLines.Count > 0)
            {
                Material gm = ActiveAlertLevel == ShipAlertLevel.RedAlert
                    ? UrpMaterialFactory.GetHologramUnlit("BridgeHoloGrid_Red", new Color(1.0f, 0.28f, 0.22f, 0.44f))
                    : (ActiveAlertLevel == ShipAlertLevel.Caution
                        ? UrpMaterialFactory.GetHologramUnlit("BridgeHoloGrid_Amber", new Color(1.0f, 0.74f, 0.24f, 0.38f))
                        : UrpMaterialFactory.GetHologramUnlit("BridgeHoloGrid_Normal", new Color(0.22f, 0.82f, 1.0f, 0.34f)));
                for (int i = 0; i < _holoGridLines.Count; i++)
                {
                    if (_holoGridLines[i] != null)
                        _holoGridLines[i].sharedMaterial = gm;
                }
            }
        }

        public void ApplyVistaPortTheme(string portOrVantage)
        {
            string low = string.IsNullOrWhiteSpace(portOrVantage) ? "ceres" : portOrVantage.Trim().ToLowerInvariant();
            ActiveVistaPortSlug = low;
            if (_vistaPlanetRenderer == null || _vistaPlanetTransform == null) return;

            // Each room view comes here, and each call for a surface makes a new material.
            string venue = TacSimTradeAndShipState.VenueNamed(low, out _);
            string body = venue.Length > 0 ? TacSimReference.Text("ports", venue, "body") : low;
            if (body == _vistaBodyShown) return;
            _vistaBodyShown = body;
            _vistaPlanetRenderer.sharedMaterial = VistaBodyMaterial(Catalog, body, out float scale);
            _vistaPlanetTransform.localScale = Vector3.one * scale;
        }

        private static bool SeesMars(string low) =>
            low.Contains("stickney") || low.Contains("mars") || low.Contains("phobos") || low.Contains("deimos") || low.Contains("voltaire");

        private static bool SeesTitan(string low) => low.Contains("titan") || low.Contains("ligeia") || low.Contains("saturn");

        /// <summary>
        /// The surface of the body that hangs in the sky of the port <paramref name="low"/> (a body, a name or a pack id in lower case),
        /// and its size outside a bridge. The windows of a station show the same body.
        /// </summary>
        internal static Material VistaBodyMaterial(TacSimAssetCatalog catalog, string low, out float scale)
        {
            Color bodyColor;
            if (SeesMars(low))
            {
                bodyColor = new Color(0.64f, 0.32f, 0.20f);
                scale = 22f;
            }
            else if (SeesTitan(low))
            {
                bodyColor = new Color(0.76f, 0.62f, 0.32f);
                scale = 24f;
            }
            else if (low.Contains("luna") || low.Contains("aitken") || low.Contains("earth"))
            {
                bodyColor = new Color(0.42f, 0.52f, 0.66f);
                scale = 20f;
            }
            else if (low.Contains("vesta") || low.Contains("rheasilvia"))
            {
                bodyColor = new Color(0.48f, 0.46f, 0.44f);
                scale = 16f;
            }
            else
            {
                bodyColor = new Color(0.36f, 0.38f, 0.42f);
                scale = 18f;
            }

            Texture2D planetTex = null;
            if (catalog != null)
            {
                if (SeesMars(low))
                    planetTex = catalog.marsSurfaceTex;
                else if (low.Contains("luna") || low.Contains("aitken") || low.Contains("earth"))
                    planetTex = catalog.moonSurfaceTex;
                // The bought planets have no Titan, which keeps its own color.
                else if (!SeesTitan(low))
                    planetTex = catalog.ceresSurfaceTex;
            }
            return planetTex != null
                ? UrpMaterialFactory.CreateTexturedLit($"BridgeVistaTex_{low}", planetTex, smoothness: 0.08f, metallic: 0.02f)
                : UrpMaterialFactory.GetOpaque($"BridgeVista_{low}", bodyColor, 0.14f, 0.10f);
        }

        private void ClearCrewActors()
        {
            foreach (var kv in _crewActors)
            {
                if (kv.Value != null)
                {
                    if (Application.isPlaying) Destroy(kv.Value);
                    else DestroyImmediate(kv.Value);
                }
            }
            _crewActors.Clear();
            _crewSpawners.Clear();
            _crewDisplayNames.Clear();
            _crewTargetPositions.Clear();
            _crewRooms.Clear();
            _crewVia.Clear();
            _crewBillboards.Clear();
        }

        /// <summary>The middle of the door that joins two compartments of one deck, at the floor.</summary>
        private bool TryGetDoorBetween(string from, ShipCompartmentDef to, out Vector3 door)
        {
            door = default;
            if (!TryGetCompartmentDef(from, out var comp) || Mathf.Abs(comp.LocalCenter.y - to.LocalCenter.y) >= 0.5f ||
                FindExitPath(comp.Id, to.Id).Count != 1)
                return false;
            door = ComputeCompartmentBoundaryMidpoint(comp, to, out _, out _, out bool touches);
            if (!touches) return false;
            door.y = to.LocalCenter.y - to.LocalSize.y * 0.5f;
            door += ShipInteriorWorldOrigin;
            return true;
        }

        private void SyncCompartmentOccupants(MushRoomView rv, string selfActorId, string compartmentId)
        {
            if (rv == null || !TryGetCompartmentDef(compartmentId, out var comp))
                return;

            if (_crewActorsContainer == null)
            {
                _crewActorsContainer = new GameObject("LiveShipCrewActors").transform;
                _crewActorsContainer.SetParent(transform, false);
            }

            bool hasAuthoritativeTyping = rv.ThingIds.Count > 0 || rv.PlayerIds.Count > 0 || rv.NpcIds.Count > 0;
            var seenIds = new HashSet<string>(StringComparer.Ordinal);
            int nextActors = 0;

            // The people of one compartment. The spot of each goes by the order of the list, as in the station.
            void Draw(MushRoomView view, ShipCompartmentDef there, bool own)
            {
                int slotIdx = 0;
                for (int i = 0; i < view.Contents.Count; i++)
                {
                    var item = view.Contents[i];
                    if (string.IsNullOrEmpty(item.Id)) continue;
                    if (!string.IsNullOrEmpty(selfActorId) && item.Id == selfActorId) continue;
                    if (!own && (seenIds.Contains(item.Id) || !(view.NpcIds.Contains(item.Id) || view.PlayerIds.Contains(item.Id)))) continue;
                    if (view.DormantNpcIds.Contains(item.Id) || view.ThingIds.Contains(item.Id)) continue;

                    bool isPlayer = view.PlayerIds.Contains(item.Id);
                    bool isNpc = view.NpcIds.Contains(item.Id);
                    if (!isPlayer && !isNpc)
                    {
                        if (hasAuthoritativeTyping || LooksLikeShipFixture(item.Name))
                            continue;
                    }

                    if (own ? slotIdx >= 32 : nextActors >= StationWorldController.MaxNextRoomActors)
                        break;
                    if (!own) nextActors++;

                    seenIds.Add(item.Id);
                    Vector3 targetPos = ComputeCrewStandSpot(there, slotIdx);
                    slotIdx++;
                    _crewTargetPositions[item.Id] = targetPos;

                    Vector3 minW = ShipInteriorWorldOrigin + there.LocalCenter - there.LocalSize * 0.5f;
                    Vector3 maxW = ShipInteriorWorldOrigin + there.LocalCenter + there.LocalSize * 0.5f;
                    if (_crewActors.TryGetValue(item.Id, out var existingGo) && existingGo != null)
                    {
                        existingGo.GetComponent<WorldInteractable>().enabled = own;
                        string from = _crewRooms[item.Id];
                        if (from == there.Id) continue;
                        _crewRooms[item.Id] = there.Id;
                        _crewBillboards[item.Id].SetRoomSafeBounds(minW.x, maxW.x, minW.z, maxW.z, wallMarginM: 1.05f);
                        if (TryGetDoorBetween(from, there, out Vector3 door))
                        {
                            _crewVia[item.Id] = door;
                        }
                        else
                        {
                            _crewVia.Remove(item.Id);
                            existingGo.transform.position = targetPos;
                        }
                        continue;
                    }

                    var actorGo = new GameObject($"ShipActor_{item.Id}_{item.Name}");
                    actorGo.transform.SetParent(_crewActorsContainer, true);
                    actorGo.transform.position = targetPos;

                    Vector3 compFloorWorld = ShipInteriorWorldOrigin + new Vector3(there.LocalCenter.x, targetPos.y - ShipInteriorWorldOrigin.y, there.LocalCenter.z);
                    Vector3 toCenter = compFloorWorld - targetPos;
                    toCenter.y = 0f;
                    actorGo.transform.rotation = toCenter.sqrMagnitude > 0.01f
                        ? Quaternion.LookRotation(toCenter.normalized, Vector3.up)
                        : Quaternion.Euler(0f, 180f, 0f);

                    var cap = actorGo.AddComponent<CapsuleCollider>();
                    cap.height = 1.8f;
                    cap.radius = 0.36f;
                    cap.center = new Vector3(0f, 0.9f, 0f);

                    var spawner = actorGo.AddComponent<CharacterVisualSpawner>();
                    bool isMale = TacSimContentLoader.InferIsMale(item.Name, null);
                    TacSimAvatarProfile remoteAvatar = null;
                    if (!isNpc && !string.IsNullOrEmpty(item.Id))
                        _remotePlayerAvatars.TryGetValue(item.Id, out remoteAvatar);
                    spawner.BuildNpcVisual(Catalog, item.Name, isRemotePlayer: !isNpc, isMale: isMale, remoteAvatar: remoteAvatar);

                    var bbGo = new GameObject("Billboard");
                    bbGo.transform.SetParent(actorGo.transform, false);
                    bbGo.transform.localPosition = new Vector3(0f, 2.04f, 0f);
                    var bb = bbGo.AddComponent<WorldBillboard>();
                    bb.AnchorLocalY = 2.04f;
                    bb.SetRoomSafeBounds(minW.x, maxW.x, minW.z, maxW.z, wallMarginM: 1.05f);

                    string safeActorName = MushProtocol.EscapeUnityRichText(item.Name);
                    string roleBadge = isNpc ? "<color=#88CCFF>[CREW / NPC]</color>" : "<color=#66EEAA>[CREW]</color>";
                    bb.NameplateText = CreateCrewBillboardTmp(bbGo.transform, "Nameplate", Vector3.zero, $"{safeActorName}\n<size=68%>{roleBadge}</size>", 1.26f, Color.white, allowRichText: true);
                    bb.NameplateText.rectTransform.sizeDelta = new Vector2(2.40f, 0.56f);

                    bb.SpeechBubbleText = CreateCrewBillboardTmp(bbGo.transform, "SpeechBubble", new Vector3(0f, 0.32f, 0f), string.Empty, 1.02f, new Color(1f, 0.95f, 0.65f), allowRichText: false);
                    bb.SpeechBubbleText.rectTransform.pivot = new Vector2(0.5f, 0.0f);
                    bb.SpeechBubbleText.rectTransform.sizeDelta = new Vector2(2.35f, 2.00f);
                    bb.SpeechBubbleText.alignment = TextAlignmentOptions.Bottom;
                    bb.SpeechBubbleText.gameObject.SetActive(false);

                    var wi = actorGo.AddComponent<WorldInteractable>();
                    wi.kind = InteractableKind.NpcActor;
                    wi.isRemotePlayer = !isNpc;
                    wi.actorId = item.Id ?? string.Empty;
                    wi.promptTitle = $"Talk to {safeActorName}";
                    wi.promptSubtitle = isNpc ? "Speak with crew member" : "Speak with co-op shipmate";
                    wi.commandOrKey = MushProtocol.TryValidateSafeKeywordOrName(item.Name, out string safeCrewName) ? safeCrewName : string.Empty;
                    wi.maxInteractDistance = 3.8f;
                    wi.OnInteracted = target => OnInteractableTriggered?.Invoke(target);
                    wi.enabled = own;

                    _crewActors[item.Id] = actorGo;
                    _crewRooms[item.Id] = there.Id;
                    _crewSpawners[item.Id] = spawner;
                    _crewDisplayNames[item.Id] = item.Name ?? string.Empty;
                    _crewBillboards[item.Id] = bb;
                }
            }

            Draw(rv, comp, own: true);
            foreach (var next in NextPeople)
            {
                // Aboard a row has no pack.
                if (string.IsNullOrEmpty(next.Atlas?.Pack) && !string.IsNullOrEmpty(next.Atlas?.Entry) &&
                    TryGetCompartmentDef(next.Atlas.Entry, out var beside) && beside != comp)
                    Draw(next, beside, own: false);
            }

            if (_crewActors.Count > seenIds.Count)
            {
                var departed = new List<string>();
                foreach (var kv in _crewActors)
                {
                    if (!seenIds.Contains(kv.Key))
                        departed.Add(kv.Key);
                }
                for (int i = 0; i < departed.Count; i++)
                {
                    string depId = departed[i];
                    if (_crewActors.TryGetValue(depId, out var depGo) && depGo != null)
                    {
                        if (Application.isPlaying) Destroy(depGo);
                        else DestroyImmediate(depGo);
                    }
                    _crewActors.Remove(depId);
                    _crewSpawners.Remove(depId);
                    _crewDisplayNames.Remove(depId);
                    _crewTargetPositions.Remove(depId);
                    _crewRooms.Remove(depId);
                    _crewVia.Remove(depId);
                    _crewBillboards.Remove(depId);
                }
            }
        }

        /// <summary>
        /// Returns all active targetable interactables in the current ship compartment (crew/pilots first,
        /// then helm/consoles/airlock) for WoW/EQ [Tab] target cycling aboard ship.
        /// </summary>
        public List<WorldInteractable> GetActiveCompartmentTargetables()
        {
            var result = new List<WorldInteractable>();
            var seen = new HashSet<WorldInteractable>();

            foreach (var kv in _crewActors)
            {
                if (kv.Value == null || !kv.Value.activeInHierarchy) continue;
                var wi = kv.Value.GetComponent<WorldInteractable>();
                if (wi != null && wi.isActiveAndEnabled && seen.Add(wi))
                    result.Add(wi);
            }

            var allItems = GetComponentsInChildren<WorldInteractable>(false);
            if (TryGetCompartmentDef(ActiveCompartmentId, out var comp))
            {
                Vector3 center = ShipInteriorWorldOrigin + comp.LocalCenter;
                float radius = Mathf.Max(comp.LocalSize.x, comp.LocalSize.z) * 0.65f + 2.5f;
                for (int i = 0; i < allItems.Length; i++)
                {
                    var wi = allItems[i];
                    if (wi == null || !wi.isActiveAndEnabled || !seen.Add(wi)) continue;
                    if (Vector3.Distance(wi.transform.position, center) <= radius)
                        result.Add(wi);
                }
            }
            return result;
        }

        private static Vector3 ComputeCrewStandSpot(ShipCompartmentDef comp, int idx)
        {
            float floorY = comp.LocalCenter.y - comp.LocalSize.y * 0.5f;
            float maxX = Mathf.Max(0.85f, comp.LocalSize.x * 0.5f - 0.95f);
            float maxZ = Mathf.Max(0.85f, comp.LocalSize.z * 0.5f - 1.10f);

            float sideSign = (idx % 2 == 0) ? 1f : -1f;
            float xOff = Mathf.Clamp(sideSign * (1.35f + (idx / 2) * 0.45f), -maxX, maxX);
            float zOff = Mathf.Clamp(((idx % 3) - 1) * 1.15f, -maxZ, maxZ);

            // Keep Ops crash couch spot clear on Bridge
            if (comp.Id == "bridge" && idx == 0)
            {
                xOff = -1.65f;
                zOff = 1.45f;
            }

            return ShipInteriorWorldOrigin + new Vector3(comp.LocalCenter.x + xOff, floorY, comp.LocalCenter.z + zOff);
        }

        private static bool LooksLikeShipFixture(string rawName)
        {
            if (string.IsNullOrWhiteSpace(rawName)) return true;
            string lower = rawName.ToLowerInvariant();
            return lower.Contains("slate") || lower.Contains("locker") || lower.Contains("bunk") ||
                   lower.Contains("couch") || lower.Contains("console") || lower.Contains("hatch") ||
                   lower.Contains("door") || lower.Contains("rig ") || lower.StartsWith("rig", StringComparison.Ordinal) ||
                   lower.Contains("tank") || lower.Contains("rom") || lower.Contains("still");
        }

        public void ShowActorSpeech(string actorId, string actorName, string text)
        {
            string safeText = MushProtocol.EscapeUnityRichText(text);
            if (!string.IsNullOrEmpty(actorId) && _crewBillboards.TryGetValue(actorId, out var bb) && bb != null)
            {
                bb.ShowSpeech(safeText);
                if (_crewSpawners.TryGetValue(actorId, out var sp) && sp != null)
                    sp.TriggerEmote(CharacterEmoteKind.Talk, 3.2f);
                return;
            }
            if (!string.IsNullOrWhiteSpace(actorName))
            {
                string trimmed = actorName.Trim();
                foreach (var kv in _crewDisplayNames)
                {
                    if (string.Equals(kv.Value, trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        if (_crewBillboards.TryGetValue(kv.Key, out var b2) && b2 != null)
                            b2.ShowSpeech(safeText);
                        if (_crewSpawners.TryGetValue(kv.Key, out var sp2) && sp2 != null)
                            sp2.TriggerEmote(CharacterEmoteKind.Talk, 3.2f);
                        break;
                    }
                }
            }
        }

        public void SetActorComposing(string actorId, string actorName, bool composing)
        {
            SetActorTransientBubble(actorId, actorName, composing, "...", 8.5f);
        }

        public int RemoteAvatarCountForTests => _remotePlayerAvatars.Count;
        public bool HasRemoteAvatarForTests(string actorId) =>
            !string.IsNullOrEmpty(actorId) && _remotePlayerAvatars.ContainsKey(actorId);

        public void ClearRemoteAvatars()
        {
            if (_remotePlayerAvatars.Count == 0) return;
            var ids = new List<string>(_remotePlayerAvatars.Keys);
            _remotePlayerAvatars.Clear();
            for (int i = 0; i < ids.Count; i++)
                ResetSpawnedRemoteAvatarVisual(ids[i]);
        }

        public void ReconcileRemoteAvatars(HashSet<string> keepActorIds)
        {
            if (_remotePlayerAvatars.Count == 0) return;
            var stale = new List<string>();
            foreach (var kv in _remotePlayerAvatars)
            {
                if (keepActorIds == null || !keepActorIds.Contains(kv.Key))
                    stale.Add(kv.Key);
            }
            for (int i = 0; i < stale.Count; i++)
            {
                _remotePlayerAvatars.Remove(stale[i]);
                ResetSpawnedRemoteAvatarVisual(stale[i]);
            }
        }

        private void ResetSpawnedRemoteAvatarVisual(string actorId)
        {
            if (_crewSpawners.TryGetValue(actorId, out var spawner) && spawner != null)
            {
                string displayName = _crewDisplayNames.TryGetValue(actorId, out var dn) ? dn : actorId;
                bool isMale = TacSimContentLoader.InferIsMale(displayName, null);
                spawner.BuildNpcVisual(Catalog, displayName, isRemotePlayer: true, isMale: isMale);
            }
        }

        public void ApplyRemoteAvatar(string actorId, TacSimAvatarProfile profile)
        {
            if (string.IsNullOrWhiteSpace(actorId)) return;
            // As in the station: to build the same figure anew is a flash.
            if (profile == null && !_remotePlayerAvatars.ContainsKey(actorId)) return;
            if (profile != null)
                _remotePlayerAvatars[actorId] = profile.Clone();
            else
                _remotePlayerAvatars.Remove(actorId);

            if (_crewSpawners.TryGetValue(actorId, out var spawner) && spawner != null)
            {
                if (profile != null)
                    spawner.BuildAvatarVisual(Catalog, profile);
                else
                    ResetSpawnedRemoteAvatarVisual(actorId);
            }
        }

        public void SetActorThinking(string actorId, string actorName, bool thinking)
        {
            SetActorTransientBubble(actorId, actorName, thinking, "thinking...", 18.0f);
            if (!string.IsNullOrEmpty(actorId) && _crewSpawners.TryGetValue(actorId, out var sp) && sp != null)
            {
                if (thinking) sp.TriggerEmote(CharacterEmoteKind.Think, 18.0f);
                else sp.ClearEmote(CharacterEmoteKind.Think);
                return;
            }
            if (!string.IsNullOrWhiteSpace(actorName))
            {
                string trimmed = actorName.Trim();
                foreach (var kv in _crewDisplayNames)
                {
                    if (string.Equals(kv.Value, trimmed, StringComparison.OrdinalIgnoreCase) &&
                        _crewSpawners.TryGetValue(kv.Key, out var sp2) && sp2 != null)
                    {
                        if (thinking) sp2.TriggerEmote(CharacterEmoteKind.Think, 18.0f);
                        else sp2.ClearEmote(CharacterEmoteKind.Think);
                        break;
                    }
                }
            }
        }

        public string GetActorSpeechText(string actorId)
        {
            if (!string.IsNullOrEmpty(actorId) &&
                _crewBillboards.TryGetValue(actorId, out var bb) &&
                bb != null && bb.IsSpeechActive)
            {
                return bb.CurrentSpeechText;
            }
            return string.Empty;
        }

        private void SetActorTransientBubble(string actorId, string actorName, bool active, string marker, float durationSec)
        {
            if (!string.IsNullOrEmpty(actorId) && _crewBillboards.TryGetValue(actorId, out var bb) && bb != null)
            {
                if (active)
                    bb.ShowSpeech(marker, durationSec);
                else if (bb.SpeechBubbleText != null && bb.SpeechBubbleText.text == marker)
                    bb.SpeechBubbleText.gameObject.SetActive(false);
                return;
            }
            if (!string.IsNullOrWhiteSpace(actorName))
            {
                string trimmed = actorName.Trim();
                foreach (var kv in _crewDisplayNames)
                {
                    if (string.Equals(kv.Value, trimmed, StringComparison.OrdinalIgnoreCase))
                    {
                        if (_crewBillboards.TryGetValue(kv.Key, out var b2) && b2 != null)
                        {
                            if (active) b2.ShowSpeech(marker, durationSec);
                            else if (b2.SpeechBubbleText != null && b2.SpeechBubbleText.text == marker) b2.SpeechBubbleText.gameObject.SetActive(false);
                        }
                        break;
                    }
                }
            }
        }

        public void UpdateGaugeText(string line)
        {
            if (string.IsNullOrWhiteSpace(line)) return;
            string key = TryGetCompartmentDef(ActiveCompartmentId, out var comp) ? comp.Id : ActiveCompartmentId;
            if (_gaugeDisplays.TryGetValue(key, out var tmp) && tmp != null)
            {
                if (!_gaugeLines.TryGetValue(key, out var lines))
                {
                    lines = new List<string>();
                    _gaugeLines[key] = lines;
                }
                lines.Add(MushProtocol.EscapeUnityRichText(line.Trim()));
                while (lines.Count > 6)
                    lines.RemoveAt(0);
                tmp.text = string.Join("\n", lines);
            }
        }

        public bool TryHandleHoloMarkerClick(BridgeHoloMarker marker)
        {
            if (marker == null || string.IsNullOrWhiteSpace(marker.TargetId))
                return false;
            if (!MushProtocol.TryValidateSafeCommandToken(marker.TargetId, out string safeId))
                return false;

            if (marker.IsSolarBody)
            {
                OnHoloPlanetClicked?.Invoke(safeId);
                return true;
            }
            OnHoloContactClicked?.Invoke(safeId, marker.IsRock);
            return true;
        }

        public void SetHoloDisplayMode(BridgeHoloMode mode)
        {
            ActiveHoloMode = mode;
            RebuildHoloTankProjection();
        }

        public BridgeHoloMode CycleHoloDisplayMode()
        {
            BridgeHoloMode next = ActiveHoloMode == BridgeHoloMode.Auto
                ? BridgeHoloMode.SolarSystem
                : (ActiveHoloMode == BridgeHoloMode.SolarSystem ? BridgeHoloMode.LocalBubble : BridgeHoloMode.Auto);
            SetHoloDisplayMode(next);
            return next;
        }

        public void PopulateHoloBlips(JsonNode holoFeed)
        {
            _lastHolotankFeed = holoFeed != null ? holoFeed.Clone() : null;
            UpdateAlertLevelFromHolotank(holoFeed);
            RebuildHoloTankProjection();
        }

        public void SetHoloHullWrecked(bool wrecked)
        {
            if (_holoHullWrecked == wrecked) return;
            _holoHullWrecked = wrecked;
            if (_holotankBlipsRoot != null)
                RebuildHoloTankProjection();
        }

        /// <summary>
        /// Projects the active corridor transit trajectory and live ownship progress onto the 3D Bridge Holo-Tank
        /// whenever the ship is under way without nearby tactical contacts (replaces static idle blips).
        /// </summary>
        public void ApplyVoyageTransitToHolotank(bool underWay, string originPort, string destinationPort, float progress01, TacSimFlight flight = null)
        {
            float brakes01 = flight?.LastBrake01 ?? 0.5f;
            string normOrigin = (originPort ?? string.Empty).Trim();
            string normDest = (destinationPort ?? string.Empty).Trim();
            float clamped = Mathf.Clamp01(progress01);
            int quantPct = underWay ? Mathf.RoundToInt(clamped * 100f) : -1;

            if (underWay == _holoTransitUnderWay &&
                quantPct == _holoTransitLastQuantizedPct &&
                brakes01 == _holoBrakes01 &&
                string.Equals(normOrigin, _holoTransitOrigin, StringComparison.OrdinalIgnoreCase) &&
                string.Equals(normDest, _holoTransitDest, StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            _holoTransitUnderWay = underWay;
            _holoBrakes01 = brakes01;
            _holoTransitOrigin = underWay ? normOrigin : string.Empty;
            _holoTransitDest = underWay ? normDest : string.Empty;
            _holoTransitProgress01 = underWay ? clamped : 0f;
            _holoTransitLastQuantizedPct = quantPct;

            if (_holotankBlipsRoot == null) return;
            if (ActiveHoloMode == BridgeHoloMode.LocalBubble) return;
            if (ActiveHoloMode == BridgeHoloMode.Auto && _holoShowingTacticalContacts) return;
            RebuildHoloTankProjection();
        }

        private static bool IsFriendlyRelation(string rel)
        {
            return string.Equals(rel, "friend", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(rel, "friendly", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(rel, "own", StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(rel, "ally", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsTorpedoOutbound(JsonNode torp, double obsXKm, double obsYKm, double obsZKm)
        {
            if (torp == null || !torp.IsObject) return false;
            string torpRel = torp.Str("relation", torp.Str("iff", string.Empty)).Trim();
            bool hasExplicitRel = torp.ContainsKey("friendly") || torp.ContainsKey("hostile") || !string.IsNullOrEmpty(torpRel);
            if (torp.Bool("friendly", false) || IsFriendlyRelation(torpRel))
                return true;
            // Review B-170 / B-12: When explicit relation/iff/friendly is present and not friendly,
            // never misclassify a hostile torpedo aimed at wingmen or an undetected target as outbound.
            if (hasExplicitRel)
                return false;
            if (torp.ContainsKey("target_x_km") || torp.ContainsKey("target_y_km") || torp.ContainsKey("target_z_km"))
            {
                double xKm = torp.Double("x_km", obsXKm);
                double yKm = torp.Double("y_km", obsYKm);
                double zKm = torp.Double("z_km", obsZKm);
                double tx = torp.Double("target_x_km", obsXKm);
                double ty = torp.Double("target_y_km", obsYKm);
                double tz = torp.Double("target_z_km", obsZKm);
                double distFromSelfKm = Math.Sqrt((tx - xKm) * (tx - xKm) + (ty - yKm) * (ty - yKm) + (tz - zKm) * (tz - zKm));
                if (double.IsNaN(distFromSelfKm) || double.IsInfinity(distFromSelfKm) || distFromSelfKm <= 0.05)
                    return false;
                double distToObsKm = Math.Sqrt((tx - obsXKm) * (tx - obsXKm) + (ty - obsYKm) * (ty - obsYKm) + (tz - obsZKm) * (tz - obsZKm));
                if (!double.IsNaN(distToObsKm) && !double.IsInfinity(distToObsKm) && distToObsKm > 1.0)
                    return true;
            }
            return false;
        }

        private void UpdateAlertLevelFromHolotank(JsonNode holoFeed)
        {
            if (holoFeed == null || !holoFeed.IsObject)
            {
                SetAlertLevel(ShipAlertLevel.Normal);
                return;
            }
            var contacts = holoFeed["contacts"].AsArray();
            double obsXKm = 0.0, obsYKm = 0.0, obsZKm = 0.0;
            if (contacts != null)
            {
                for (int i = 0; i < contacts.Count; i++)
                {
                    var c = contacts[i];
                    if (c.IsObject && c.Bool("you", false))
                    {
                        obsXKm = c.Double("x_km", 0.0);
                        obsYKm = c.Double("y_km", 0.0);
                        obsZKm = c.Double("z_km", 0.0);
                        break;
                    }
                }
            }
            var torps = holoFeed["torpedoes"].AsArray();
            if (torps != null)
            {
                for (int i = 0; i < torps.Count; i++)
                {
                    var t = torps[i];
                    if (t != null && t.IsObject && !IsTorpedoOutbound(t, obsXKm, obsYKm, obsZKm))
                    {
                        SetAlertLevel(ShipAlertLevel.RedAlert);
                        return;
                    }
                }
            }
            bool hasLiveHostile = false;
            if (contacts != null)
            {
                for (int i = 0; i < contacts.Count; i++)
                {
                    var c = contacts[i];
                    if (!c.IsObject || c.Bool("you", false)) continue;
                    string kind = c.Str("kind", "ship");
                    bool isInlineTorp = c.Bool("torpedo", false) ||
                                        string.Equals(kind, "torpedo", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(kind, "missile", StringComparison.OrdinalIgnoreCase);
                    if (isInlineTorp)
                    {
                        if (!IsTorpedoOutbound(c, obsXKm, obsYKm, obsZKm))
                        {
                            SetAlertLevel(ShipAlertLevel.RedAlert);
                            return;
                        }
                        continue;
                    }
                    if (string.Equals(kind, "derelict", StringComparison.OrdinalIgnoreCase) ||
                        c.Bool("derelict", false) || c.Bool("disabled", false) ||
                        string.Equals(kind, "rock", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(kind, "asteroid", StringComparison.OrdinalIgnoreCase))
                        continue;
                    string rel = c.Str("relation", c.Str("iff", "neutral"));
                    if (rel.IndexOf("hostile", StringComparison.OrdinalIgnoreCase) >= 0 ||
                        rel.IndexOf("enemy", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        hasLiveHostile = true;
                    }
                }
            }
            SetAlertLevel(hasLiveHostile ? ShipAlertLevel.Caution : ShipAlertLevel.Normal);
        }

        private void ClearHoloTacticalOverlays()
        {
            if (_holotankTacticalOverlayRoot != null)
            {
                for (int i = _holotankTacticalOverlayRoot.childCount - 1; i >= 0; i--)
                {
                    var ch = _holotankTacticalOverlayRoot.GetChild(i).gameObject;
                    if (Application.isPlaying) Destroy(ch);
                    else DestroyImmediate(ch);
                }
            }
            HasHoloPdcEnvelopeRing = false;
            IsHoloPdcIntrusionAlert = false;
            HasHoloLockTether = false;
            HoloLockTetherState = string.Empty;
            HoloLockedContactLabel = string.Empty;
            IsHoloLockedContactInPdc = false;
            HoloInboundTorpedoCount = 0;
            HoloMinInboundTorpedoTtiSeconds = -1;
            HoloTorpedoTrajectoryCount = 0;
        }

        private void SetHoloStatusBanner(string text, Color color)
        {
            if (_holotankStatusText == null) return;
            _holotankStatusText.text = text ?? string.Empty;
            _holotankStatusText.color = color;
        }

        private void RebuildHoloTankProjection()
        {
            if (_holotankBlipsRoot == null) return;
            for (int i = _holotankBlipsRoot.childCount - 1; i >= 0; i--)
            {
                var ch = _holotankBlipsRoot.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(ch);
                else DestroyImmediate(ch);
            }
            _holoClickNodes.Clear();
            _holoContactLocalPositions.Clear();
            _hasHoloLockedLocalPos = false;
            _holoLockedLocalPos = Vector3.zero;
            ClearHoloSolarOrbitRings();
            ClearHoloTacticalOverlays();
            HasHoloQuestDestinationRing = false;
            IsHoloShowingTransitArc = false;
            HasHoloFlipMidpointMarker = false;
            _holoTransitShipMarker = null;

            if (ActiveHoloMode == BridgeHoloMode.SolarSystem && _lastSolarChart != null && _lastSolarChart.Bodies.Count > 0)
            {
                _holoShowingTacticalContacts = false;
                RenderSolarSystemHoloIntoTank(_lastSolarChart);
                SetHoloStatusBanner($"HOLOTANK SOLAR — {_lastSolarChart.Bodies.Count} BODIES", new Color(0.55f, 0.90f, 1.0f, 0.92f));
                return;
            }

            JsonNode holoFeed = _lastHolotankFeed;

            Material selfMat = UrpMaterialFactory.GetHologramUnlit("BlipSelf", new Color(0.25f, 1.0f, 0.7f, 0.85f));
            Material friendlyMat = UrpMaterialFactory.GetHologramUnlit("BlipFriend", new Color(0.35f, 0.8f, 1.0f, 0.8f));
            Material hostileMat = UrpMaterialFactory.GetHologramUnlit("BlipHostile", new Color(1.0f, 0.35f, 0.3f, 0.9f));
            Material lockedMat = UrpMaterialFactory.GetHologramUnlit("BlipLocked", new Color(1.0f, 0.20f, 0.28f, 0.98f));
            Material derelictMat = UrpMaterialFactory.GetHologramUnlit("BlipDerelict", new Color(0.22f, 0.86f, 0.62f, 0.90f));
            Material rockMat = UrpMaterialFactory.GetHologramUnlit("BlipRock", new Color(1.0f, 0.78f, 0.3f, 0.85f));
            Material torpMat = UrpMaterialFactory.GetHologramUnlit("BlipTorpedo", new Color(1.0f, 0.45f, 0.12f, 0.95f));
            Material friendlyTorpMat = UrpMaterialFactory.GetHologramUnlit("BlipTorpedoFriendly", new Color(0.24f, 0.78f, 1.0f, 0.95f));
            Material stemMat = UrpMaterialFactory.GetHologramUnlit("HoloStem", new Color(0.35f, 0.86f, 1.0f, 0.35f));

            // Center own-ship marker (always index 0)
            CreateHoloSphere(_holotankBlipsRoot, Vector3.zero, 0.11f, selfMat, clickableId: null, isSolar: false, isRock: false, stemMat: null);

            var contacts = holoFeed != null && holoFeed.IsObject ? holoFeed["contacts"].AsArray() : null;
            var torpedoes = holoFeed != null && holoFeed.IsObject ? holoFeed["torpedoes"].AsArray() : null;
            double rangeKm = holoFeed != null && holoFeed.IsObject ? Math.Max(1.0, holoFeed.Double("range_km", 1000.0)) : 1000.0;
            double pdcRangeKm = holoFeed != null && holoFeed.IsObject ? Math.Max(0.0, holoFeed.Double("pdc_range_km", 0.0)) : 0.0;
            string lockedIdRaw = holoFeed != null && holoFeed.IsObject
                ? holoFeed.Str("lock", holoFeed.Str("locked_id", string.Empty)).Trim()
                : string.Empty;

            const float MaxRadialM = 0.68f;
            const float MaxVertM = 0.38f;

            // First pass: find observer ("you": true) so all contact & torpedo positions are centered on own ship!
            double obsXKm = 0.0, obsYKm = 0.0, obsZKm = 0.0;
            if (contacts != null)
            {
                for (int i = 0; i < contacts.Count; i++)
                {
                    var c = contacts[i];
                    if (c.IsObject && c.Bool("you", false))
                    {
                        obsXKm = c.Double("x_km", 0.0);
                        obsYKm = c.Double("y_km", 0.0);
                        obsZKm = c.Double("z_km", 0.0);
                        break;
                    }
                }
            }

            Vector3 MapToHoloDisc(double xKm, double yKm, double zKm)
            {
                // Match SpaceFlightController axis convention: (dy, dz, dx) -> Unity (X East, Y Up, Z Forward)
                double dx = xKm - obsXKm;
                double dy = yKm - obsYKm;
                double dz = zKm - obsZKm;
                float ux = (float)(dy / rangeKm) * MaxRadialM;
                float uz = (float)(dx / rangeKm) * MaxRadialM;
                float uy = Mathf.Clamp((float)(dz / rangeKm) * MaxVertM, -MaxVertM, MaxVertM);
                Vector2 flat = new Vector2(ux, uz);
                if (flat.magnitude > MaxRadialM)
                    flat = flat.normalized * MaxRadialM;
                return new Vector3(flat.x, uy, flat.y);
            }

            bool renderedAny = false;
            int plottedContacts = 0;
            int plottedHostiles = 0;
            int plottedDerelicts = 0;
            int plottedInboundTorps = 0;
            int plottedOutboundTorps = 0;
            int minInboundTtiS = -1;
            var seenTorpIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool pdcIntrusion = false;
            bool hasLockedBlip = false;
            Vector3 lockedBlipPos = Vector3.zero;
            string lockedLabel = string.Empty;
            string lockedKind = string.Empty;
            bool lockedIsFriendly = false;
            bool lockedIsNeutral = false;
            bool lockedInPdc = false;

            if (contacts != null && contacts.Count > 0)
            {
                for (int i = 0; i < contacts.Count; i++)
                {
                    var c = contacts[i];
                    if (!c.IsObject || c.Bool("you", false)) continue;
                    double cx = c.Double("x_km", 0.0);
                    double cy = c.Double("y_km", 0.0);
                    double cz = c.Double("z_km", 0.0);
                    double distKm = Math.Sqrt((cx - obsXKm) * (cx - obsXKm) + (cy - obsYKm) * (cy - obsYKm) + (cz - obsZKm) * (cz - obsZKm));
                    Vector3 blipPos = MapToHoloDisc(cx, cy, cz);
                    string kind = c.Str("kind", "ship");
                    string rel = c.Str("relation", c.Str("iff", "neutral"));
                    bool isRock = string.Equals(kind, "asteroid", StringComparison.OrdinalIgnoreCase) || string.Equals(kind, "rock", StringComparison.OrdinalIgnoreCase);
                    bool isDerelict = string.Equals(kind, "derelict", StringComparison.OrdinalIgnoreCase) ||
                                      c.Bool("derelict", false) || c.Bool("disabled", false);
                    bool isInlineTorp = c.Bool("torpedo", false) || string.Equals(kind, "torpedo", StringComparison.OrdinalIgnoreCase) || string.Equals(kind, "missile", StringComparison.OrdinalIgnoreCase);
                    string cid = c.Str("designator", c.Str("id", string.Empty));
                    string rawId = c.Str("id", cid);
                    bool isLocked = !isInlineTorp && (c.Bool("locked", false) ||
                        (!string.IsNullOrEmpty(lockedIdRaw) &&
                         (string.Equals(cid, lockedIdRaw, StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(rawId, lockedIdRaw, StringComparison.OrdinalIgnoreCase))));

                    if (isInlineTorp)
                    {
                        string torpKey = (!string.IsNullOrEmpty(rawId) ? rawId : cid).Trim();
                        if (!string.IsNullOrEmpty(torpKey) && !seenTorpIds.Add(torpKey))
                            continue;
                        bool isFriendlyTorp = IsTorpedoOutbound(c, obsXKm, obsYKm, obsZKm);
                        CreateHoloSphere(_holotankBlipsRoot, blipPos, 0.055f, isFriendlyTorp ? friendlyTorpMat : torpMat, clickableId: null, isSolar: false, isRock: false, stemMat: stemMat);
                        if (isFriendlyTorp) plottedOutboundTorps++;
                        else
                        {
                            plottedInboundTorps++;
                            int tti = c.Int("tti_s", -1);
                            if (tti >= 0 && (minInboundTtiS < 0 || tti < minInboundTtiS)) minInboundTtiS = tti;
                            if (pdcRangeKm > 0.0 && distKm <= pdcRangeKm) pdcIntrusion = true;
                            if (_holotankTacticalOverlayRoot != null)
                            {
                                Vector3 targetPos = c["target_x_km"] != null && c["target_y_km"] != null
                                    ? MapToHoloDisc(c.Double("target_x_km", obsXKm), c.Double("target_y_km", obsYKm), c.Double("target_z_km", obsZKm))
                                    : Vector3.zero;
                                if (Vector3.Distance(blipPos, targetPos) > 0.015f)
                                {
                                    var trajGo = new GameObject($"HoloInlineTorpedoTrajectory_{i}");
                                    trajGo.transform.SetParent(_holotankTacticalOverlayRoot, false);
                                    var trajLr = trajGo.AddComponent<LineRenderer>();
                                    trajLr.useWorldSpace = false;
                                    trajLr.loop = false;
                                    trajLr.startWidth = 0.008f;
                                    trajLr.endWidth = 0.004f;
                                    trajLr.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("HoloTorpTraj", new Color(1.0f, 0.36f, 0.16f, 0.80f));
                                    trajLr.positionCount = 2;
                                    trajLr.SetPosition(0, blipPos);
                                    trajLr.SetPosition(1, targetPos);
                                    HoloTorpedoTrajectoryCount++;
                                }
                            }
                        }
                    }
                    else
                    {
                        bool isHostileShip = !isDerelict && !isRock &&
                                             (rel.IndexOf("hostile", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                              rel.IndexOf("enemy", StringComparison.OrdinalIgnoreCase) >= 0);
                        bool isFriendlyShip = !isHostileShip && (c.Bool("friendly", false) || IsFriendlyRelation(rel));
                        bool isNeutralShip = !isDerelict && !isRock && !isHostileShip && !isFriendlyShip;
                        Material m = isDerelict
                            ? derelictMat
                            : (isRock
                                ? rockMat
                                : (isFriendlyShip || isNeutralShip
                                    ? friendlyMat
                                    : (isLocked
                                        ? lockedMat
                                        : hostileMat)));
                        CreateHoloSphere(_holotankBlipsRoot, blipPos, isLocked ? 0.10f : 0.08f, m, clickableId: cid, isSolar: false, isRock: isRock, stemMat: stemMat);
                        if (!string.IsNullOrEmpty(rawId)) _holoContactLocalPositions[rawId] = blipPos;
                        if (!string.IsNullOrEmpty(cid)) _holoContactLocalPositions[cid] = blipPos;
                        plottedContacts++;
                        if (isDerelict)
                            plottedDerelicts++;
                        else if (isHostileShip)
                            plottedHostiles++;
                        if (isLocked && !hasLockedBlip)
                        {
                            hasLockedBlip = true;
                            lockedBlipPos = blipPos;
                            _hasHoloLockedLocalPos = true;
                            _holoLockedLocalPos = blipPos;
                            lockedKind = isDerelict ? "derelict" : kind;
                            lockedIsFriendly = isFriendlyShip;
                            lockedIsNeutral = isNeutralShip;
                            string lbl = c.Str("label", c.Str("name", cid)).Trim();
                            lockedLabel = !string.IsNullOrEmpty(lbl) ? lbl : rawId;
                            lockedInPdc = !isDerelict && !isRock && !isFriendlyShip && !isNeutralShip && pdcRangeKm > 0.0 && distKm <= pdcRangeKm;
                        }
                    }
                    renderedAny = true;
                }
            }

            if (torpedoes != null && torpedoes.Count > 0)
            {
                for (int i = 0; i < torpedoes.Count; i++)
                {
                    var t = torpedoes[i];
                    if (!t.IsObject) continue;
                    string torpKey = t.Str("id", t.Str("designator", string.Empty)).Trim();
                    if (!string.IsNullOrEmpty(torpKey) && !seenTorpIds.Add(torpKey))
                        continue;
                    double tx = t.Double("x_km", 0.0);
                    double ty = t.Double("y_km", 0.0);
                    double tz = t.Double("z_km", 0.0);
                    double distKm = Math.Sqrt((tx - obsXKm) * (tx - obsXKm) + (ty - obsYKm) * (ty - obsYKm) + (tz - obsZKm) * (tz - obsZKm));
                    Vector3 blipPos = MapToHoloDisc(tx, ty, tz);
                    bool isFriendlyTorp = IsTorpedoOutbound(t, obsXKm, obsYKm, obsZKm);
                    CreateHoloSphere(_holotankBlipsRoot, blipPos, 0.055f, isFriendlyTorp ? friendlyTorpMat : torpMat, clickableId: null, isSolar: false, isRock: false, stemMat: stemMat);
                    if (isFriendlyTorp)
                    {
                        plottedOutboundTorps++;
                    }
                    else
                    {
                        plottedInboundTorps++;
                        int tti = t.Int("tti_s", -1);
                        if (tti >= 0 && (minInboundTtiS < 0 || tti < minInboundTtiS))
                            minInboundTtiS = tti;
                        if (pdcRangeKm > 0.0 && distKm <= pdcRangeKm)
                            pdcIntrusion = true;
                        if (_holotankTacticalOverlayRoot != null)
                        {
                            Vector3 targetPos = t["target_x_km"] != null && t["target_y_km"] != null
                                ? MapToHoloDisc(t.Double("target_x_km", obsXKm), t.Double("target_y_km", obsYKm), t.Double("target_z_km", obsZKm))
                                : Vector3.zero;
                            if (Vector3.Distance(blipPos, targetPos) > 0.015f)
                            {
                                var trajGo = new GameObject($"HoloTorpedoTrajectory_{i}");
                                trajGo.transform.SetParent(_holotankTacticalOverlayRoot, false);
                                var trajLr = trajGo.AddComponent<LineRenderer>();
                                trajLr.useWorldSpace = false;
                                trajLr.loop = false;
                                trajLr.startWidth = 0.008f;
                                trajLr.endWidth = 0.004f;
                                trajLr.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("HoloTorpTraj", new Color(1.0f, 0.36f, 0.16f, 0.80f));
                                trajLr.positionCount = 2;
                                trajLr.SetPosition(0, blipPos);
                                trajLr.SetPosition(1, targetPos);
                                HoloTorpedoTrajectoryCount++;
                            }
                        }
                    }
                    renderedAny = true;
                }
            }

            if (!renderedAny && ActiveHoloMode != BridgeHoloMode.LocalBubble)
            {
                _holoShowingTacticalContacts = false;
                if (_lastSolarChart != null && _lastSolarChart.Bodies.Count > 0)
                {
                    for (int i = _holotankBlipsRoot.childCount - 1; i >= 0; i--)
                    {
                        var ch = _holotankBlipsRoot.GetChild(i).gameObject;
                        if (Application.isPlaying) Destroy(ch);
                        else DestroyImmediate(ch);
                    }
                    _holoClickNodes.Clear();
                    RenderSolarSystemHoloIntoTank(_lastSolarChart);
                    SetHoloStatusBanner($"HOLOTANK SOLAR — {_lastSolarChart.Bodies.Count} BODIES", new Color(0.55f, 0.90f, 1.0f, 0.92f));
                }
                else if (_holoTransitUnderWay)
                {
                    for (int i = _holotankBlipsRoot.childCount - 1; i >= 0; i--)
                    {
                        var ch = _holotankBlipsRoot.GetChild(i).gameObject;
                        if (Application.isPlaying) Destroy(ch);
                        else DestroyImmediate(ch);
                    }
                    _holoClickNodes.Clear();
                    RenderCorridorTransitArcIntoTank();
                    int pct = Mathf.RoundToInt(Mathf.Clamp01(_holoTransitProgress01) * 100f);
                    string origLbl = string.IsNullOrEmpty(_holoTransitOrigin) ? "ORIGIN" : _holoTransitOrigin.ToUpperInvariant();
                    string destLbl = string.IsNullOrEmpty(_holoTransitDest) ? "CORRIDOR" : _holoTransitDest.ToUpperInvariant();
                    SetHoloStatusBanner($"HOLOTANK TRANSIT — {origLbl} → {destLbl} ({pct}%)", new Color(0.38f, 0.94f, 0.82f, 0.94f));
                }
                else
                {
                    // Ambient Ceres / waypoint markers when docked before first sky.chart frame
                    CreateHoloSphere(_holotankBlipsRoot, new Vector3(0.42f, 0.12f, 0.28f), 0.14f, friendlyMat, clickableId: "ceres", isSolar: true, isRock: false, stemMat: stemMat);
                    CreateHoloSphere(_holotankBlipsRoot, new Vector3(-0.35f, -0.08f, 0.38f), 0.07f, rockMat, clickableId: null, isSolar: false, isRock: true, stemMat: stemMat);
                    SetHoloStatusBanner(
                        _holoHullWrecked ? "HOLOTANK OFFLINE — HULL WRECKED" : "HOLOTANK STANDBY — NO TELEMETRY",
                        _holoHullWrecked ? new Color(1.0f, 0.36f, 0.28f, 0.98f) : new Color(0.55f, 0.88f, 1.0f, 0.85f));
                }
            }
            else
            {
                _holoShowingTacticalContacts = true;
                if (pdcRangeKm > 0.0 && _holotankTacticalOverlayRoot != null)
                {
                    float pdcRadius = Mathf.Clamp((float)(pdcRangeKm / rangeKm) * MaxRadialM, 0.09f, MaxRadialM);
                    var pdcGo = new GameObject("HoloPdcEnvelopeRing");
                    pdcGo.transform.SetParent(_holotankTacticalOverlayRoot, false);
                    var pdcLr = pdcGo.AddComponent<LineRenderer>();
                    pdcLr.useWorldSpace = false;
                    pdcLr.loop = true;
                    pdcLr.startWidth = 0.011f;
                    pdcLr.endWidth = 0.011f;
                    bool effectivePdcIntrusion = !_holoHullWrecked && pdcIntrusion;
                    pdcLr.sharedMaterial = effectivePdcIntrusion
                        ? UrpMaterialFactory.GetHologramUnlit("HoloPdcAlert", new Color(1.0f, 0.24f, 0.22f, 0.95f))
                        : UrpMaterialFactory.GetHologramUnlit("HoloPdcNominal", new Color(0.22f, 0.78f, 0.98f, 0.72f));
                    const int PdcSegs = 48;
                    pdcLr.positionCount = PdcSegs;
                    for (int ps = 0; ps < PdcSegs; ps++)
                    {
                        float ang = (ps / (float)PdcSegs) * Mathf.PI * 2f;
                        pdcLr.SetPosition(ps, new Vector3(Mathf.Cos(ang) * pdcRadius, 0f, Mathf.Sin(ang) * pdcRadius));
                    }
                    HasHoloPdcEnvelopeRing = true;
                    IsHoloPdcIntrusionAlert = effectivePdcIntrusion;
                }
                if (!_holoHullWrecked && hasLockedBlip && lockedBlipPos.magnitude > 0.01f && _holotankTacticalOverlayRoot != null)
                {
                    var tetherGo = new GameObject("HoloLockTether");
                    tetherGo.transform.SetParent(_holotankTacticalOverlayRoot, false);
                    var tetherLr = tetherGo.AddComponent<LineRenderer>();
                    tetherLr.useWorldSpace = false;
                    tetherLr.loop = false;
                    tetherLr.startWidth = 0.010f;
                    tetherLr.endWidth = 0.010f;
                    bool isLockDerelict = string.Equals(lockedKind, "derelict", StringComparison.OrdinalIgnoreCase);
                    bool isLockRock = string.Equals(lockedKind, "asteroid", StringComparison.OrdinalIgnoreCase) ||
                                      string.Equals(lockedKind, "rock", StringComparison.OrdinalIgnoreCase);
                    bool isLockFriendly = !isLockDerelict && !isLockRock && lockedIsFriendly;
                    bool isLockNeutral = !isLockDerelict && !isLockRock && !isLockFriendly && lockedIsNeutral;
                    tetherLr.sharedMaterial = isLockDerelict
                        ? UrpMaterialFactory.GetHologramUnlit("HoloTetherDerelict", new Color(0.22f, 0.88f, 0.62f, 0.90f))
                        : (isLockRock
                            ? UrpMaterialFactory.GetHologramUnlit("HoloTetherRock", new Color(1.0f, 0.78f, 0.28f, 0.90f))
                            : (isLockFriendly
                                ? UrpMaterialFactory.GetHologramUnlit("HoloTetherFriendly", new Color(0.28f, 0.86f, 1.0f, 0.90f))
                                : (isLockNeutral
                                    ? UrpMaterialFactory.GetHologramUnlit("HoloTetherNeutral", new Color(0.62f, 0.74f, 0.86f, 0.88f))
                                    : UrpMaterialFactory.GetHologramUnlit("HoloTetherHostile", new Color(1.0f, 0.26f, 0.34f, 0.92f)))));
                    tetherLr.positionCount = 2;
                    tetherLr.SetPosition(0, Vector3.zero);
                    tetherLr.SetPosition(1, lockedBlipPos);
                    HasHoloLockTether = true;
                    HoloLockTetherState = isLockDerelict
                        ? "derelict"
                        : (isLockRock ? "rock" : (isLockFriendly ? "friendly" : (isLockNeutral ? "neutral" : "hostile")));
                    HoloLockedContactLabel = lockedLabel;
                    IsHoloLockedContactInPdc = !_holoHullWrecked && lockedInPdc;
                }
                HoloInboundTorpedoCount = plottedInboundTorps;
                HoloMinInboundTorpedoTtiSeconds = minInboundTtiS;

                var sb = new System.Text.StringBuilder();
                sb.Append($"HOLOTANK LIVE — {plottedContacts} CONTACTS");
                if (plottedHostiles > 0) sb.Append($" ({plottedHostiles} HOSTILE)");
                if (plottedDerelicts > 0) sb.Append($" · {plottedDerelicts} {(plottedDerelicts == 1 ? "HULK" : "HULKS")}");
                if (!string.IsNullOrEmpty(lockedLabel))
                {
                    sb.Append($" · LOCK {lockedLabel}");
                    bool isBannerDerelict = string.Equals(lockedKind, "derelict", StringComparison.OrdinalIgnoreCase);
                    bool isBannerRock = string.Equals(lockedKind, "asteroid", StringComparison.OrdinalIgnoreCase) ||
                                        string.Equals(lockedKind, "rock", StringComparison.OrdinalIgnoreCase);
                    if (isBannerDerelict) sb.Append(" [HULK]");
                    else if (isBannerRock) sb.Append(" [ROCK]");
                    else if (lockedIsFriendly) sb.Append(" [ALLY]");
                    else if (lockedIsNeutral) sb.Append(" [NEUTRAL]");
                    else if (!_holoHullWrecked && lockedInPdc) sb.Append(" [IN PDC]");
                }
                if (plottedInboundTorps > 0)
                {
                    sb.Append($" · {plottedInboundTorps} INBOUND TORPS");
                    if (minInboundTtiS >= 0) sb.Append($" (T-{minInboundTtiS}s)");
                }
                if (plottedOutboundTorps > 0)
                {
                    sb.Append($" · {plottedOutboundTorps} OUTBOUND SALVO");
                }
                if (_holoHullWrecked)
                {
                    sb.Append(" [HULL WRECKED]");
                }
                if (!_holoHullWrecked && pdcIntrusion)
                {
                    sb.Append(" [PDC ALERT]");
                }
                Color statusCol = (_holoHullWrecked || pdcIntrusion || plottedInboundTorps > 0)
                    ? new Color(1.0f, 0.36f, 0.28f, 0.98f)
                    : (plottedHostiles > 0
                        ? new Color(1.0f, 0.78f, 0.32f, 0.96f)
                        : new Color(0.45f, 0.96f, 0.86f, 0.95f));
                SetHoloStatusBanner(sb.ToString(), statusCol);
            }
        }

        /// <summary>
        /// Projects live `sky.chart` solar system bodies, orbital inclination stems, and cleared route beams
        /// onto the 3D Bridge Holo-Tank whenever docked, in Solar mode, or when no active tactical contacts are present.
        /// </summary>
        private void BuildHoloCombatVfxPrimitives(Transform parent)
        {
            if (parent == null) return;
            var beamGo = new GameObject("HoloWeaponTracer");
            beamGo.transform.SetParent(parent, false);
            _holoWeaponBeamLine = beamGo.AddComponent<LineRenderer>();
            _holoWeaponBeamLine.useWorldSpace = false;
            _holoWeaponBeamLine.loop = false;
            _holoWeaponBeamLine.positionCount = 2;
            _holoWeaponBeamLine.startWidth = 0.018f;
            _holoWeaponBeamLine.endWidth = 0.008f;
            _holoWeaponBeamLine.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("HoloVfxBeam", new Color(1.0f, 0.28f, 0.36f, 0.96f));
            beamGo.SetActive(false);

            var pdcGo = new GameObject("HoloPdcPulseRing");
            pdcGo.transform.SetParent(parent, false);
            _holoPdcRingLine = pdcGo.AddComponent<LineRenderer>();
            _holoPdcRingLine.useWorldSpace = false;
            _holoPdcRingLine.loop = true;
            _holoPdcRingLine.positionCount = 36;
            _holoPdcRingLine.startWidth = 0.016f;
            _holoPdcRingLine.endWidth = 0.016f;
            _holoPdcRingLine.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("HoloVfxPdc", new Color(0.28f, 0.96f, 0.88f, 0.94f));
            SetHoloPdcRingRadius(0.12f);
            pdcGo.SetActive(false);

            _holoImpactBurstSphere = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _holoImpactBurstSphere.name = "HoloImpactBurst";
            _holoImpactBurstSphere.transform.SetParent(parent, false);
            var col = _holoImpactBurstSphere.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }
            _holoImpactBurstRenderer = _holoImpactBurstSphere.GetComponent<MeshRenderer>();
            if (_holoImpactBurstRenderer != null)
                _holoImpactBurstRenderer.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("HoloVfxImpact", new Color(1.0f, 0.56f, 0.16f, 0.95f));
            _holoImpactBurstSphere.SetActive(false);
        }

        private void SetHoloPdcRingRadius(float radius)
        {
            if (_holoPdcRingLine == null) return;
            int segs = _holoPdcRingLine.positionCount;
            for (int i = 0; i < segs; i++)
            {
                float ang = (i / (float)segs) * Mathf.PI * 2f;
                _holoPdcRingLine.SetPosition(i, new Vector3(Mathf.Cos(ang) * radius, 0f, Mathf.Sin(ang) * radius));
            }
        }

        public void TriggerHoloTankCombatPulse(string kind, string targetId = null, bool isKill = false)
        {
            if (_holotankCombatVfxRoot == null) return;
            string norm = string.IsNullOrWhiteSpace(kind) ? "beam" : kind.Trim().ToLowerInvariant();
            LastHoloCombatPulseKind = norm;

            Vector3 targetPos = new Vector3(0f, 0.05f, 0.56f);
            if (!string.IsNullOrEmpty(targetId) && _holoContactLocalPositions.TryGetValue(targetId, out Vector3 exactPos))
                targetPos = exactPos;
            else if (_hasHoloLockedLocalPos && _holoLockedLocalPos.magnitude > 0.01f)
                targetPos = _holoLockedLocalPos;

            if (norm == "pdc")
            {
                _holoPdcPulseRemainingSec = 1.2f;
                if (_holoPdcRingLine != null)
                {
                    SetHoloPdcRingRadius(0.12f);
                    _holoPdcRingLine.gameObject.SetActive(true);
                }
                return;
            }

            if (norm == "impact" || norm == "kill")
            {
                bool kill = isKill || norm == "kill";
                _holoImpactPulseIsKill = kill;
                _holoImpactPulseRemainingSec = kill ? 1.35f : 0.85f;
                if (_holoImpactBurstSphere != null)
                {
                    _holoImpactBurstSphere.transform.localPosition = targetPos;
                    _holoImpactBurstSphere.transform.localScale = Vector3.one * (kill ? 0.14f : 0.09f);
                    if (_holoImpactBurstRenderer != null)
                    {
                        _holoImpactBurstRenderer.sharedMaterial = kill
                            ? UrpMaterialFactory.GetHologramUnlit("HoloVfxKill", new Color(1.0f, 0.90f, 0.36f, 0.98f))
                            : UrpMaterialFactory.GetHologramUnlit("HoloVfxImpact", new Color(1.0f, 0.52f, 0.16f, 0.95f));
                    }
                    _holoImpactBurstSphere.SetActive(true);
                }
                return;
            }

            _holoWeaponPulseDurationSec = norm == "railgun" ? 0.55f : 1.0f;
            _holoWeaponPulseRemainingSec = _holoWeaponPulseDurationSec;
            if (_holoWeaponBeamLine != null)
            {
                _holoWeaponBeamLine.SetPosition(0, Vector3.zero);
                _holoWeaponBeamLine.SetPosition(1, targetPos);
                _holoWeaponBeamLine.startWidth = norm == "railgun" ? 0.013f : (norm == "torpedo" ? 0.022f : 0.018f);
                _holoWeaponBeamLine.endWidth = 0.008f;
                _holoWeaponBeamLine.sharedMaterial = norm == "railgun"
                    ? UrpMaterialFactory.GetHologramUnlit("HoloVfxRail", new Color(0.42f, 0.88f, 1.0f, 0.98f))
                    : (norm == "torpedo"
                        ? UrpMaterialFactory.GetHologramUnlit("HoloVfxTorp", new Color(1.0f, 0.54f, 0.20f, 0.96f))
                        : UrpMaterialFactory.GetHologramUnlit("HoloVfxBeam", new Color(1.0f, 0.24f, 0.34f, 0.96f)));
                _holoWeaponBeamLine.gameObject.SetActive(true);
            }
        }

        public void StepHoloCombatVfx(float dt)
        {
            if (dt <= 0f) return;
            if (_holoWeaponPulseRemainingSec > 0f)
            {
                _holoWeaponPulseRemainingSec = Mathf.Max(0f, _holoWeaponPulseRemainingSec - dt);
                if (_holoWeaponBeamLine != null)
                {
                    if (_holoWeaponPulseRemainingSec <= 0f)
                    {
                        _holoWeaponBeamLine.gameObject.SetActive(false);
                    }
                    else
                    {
                        float remain = Mathf.Clamp01(_holoWeaponPulseRemainingSec / Mathf.Max(0.1f, _holoWeaponPulseDurationSec));
                        _holoWeaponBeamLine.startWidth = 0.006f + 0.014f * remain;
                        _holoWeaponBeamLine.endWidth = 0.003f + 0.006f * remain;
                    }
                }
            }

            if (_holoPdcPulseRemainingSec > 0f)
            {
                _holoPdcPulseRemainingSec = Mathf.Max(0f, _holoPdcPulseRemainingSec - dt);
                if (_holoPdcRingLine != null)
                {
                    if (_holoPdcPulseRemainingSec <= 0f)
                    {
                        _holoPdcRingLine.gameObject.SetActive(false);
                    }
                    else
                    {
                        float progress = 1f - Mathf.Clamp01(_holoPdcPulseRemainingSec / 1.2f);
                        SetHoloPdcRingRadius(0.12f + progress * 0.28f);
                    }
                }
            }

            if (_holoImpactPulseRemainingSec > 0f)
            {
                _holoImpactPulseRemainingSec = Mathf.Max(0f, _holoImpactPulseRemainingSec - dt);
                if (_holoImpactBurstSphere != null)
                {
                    if (_holoImpactPulseRemainingSec <= 0f)
                    {
                        _holoImpactBurstSphere.SetActive(false);
                    }
                    else
                    {
                        float dur = _holoImpactPulseIsKill ? 1.35f : 0.85f;
                        float progress = 1f - Mathf.Clamp01(_holoImpactPulseRemainingSec / dur);
                        float baseScale = _holoImpactPulseIsKill ? 0.14f : 0.09f;
                        _holoImpactBurstSphere.transform.localScale = Vector3.one * (baseScale * (1f + progress * 1.65f));
                    }
                }
            }
        }

        public void ClearHoloCombatVfx()
        {
            _holoWeaponPulseRemainingSec = 0f;
            _holoPdcPulseRemainingSec = 0f;
            _holoImpactPulseRemainingSec = 0f;
            _holoImpactPulseIsKill = false;
            LastHoloCombatPulseKind = string.Empty;
            if (_holoWeaponBeamLine != null) _holoWeaponBeamLine.gameObject.SetActive(false);
            if (_holoPdcRingLine != null) _holoPdcRingLine.gameObject.SetActive(false);
            if (_holoImpactBurstSphere != null) _holoImpactBurstSphere.SetActive(false);
        }

        public void ApplySolarChartFrame(TacSimSolarChartFrame chart)
        {
            _lastSolarChart = chart;
            if (chart != null)
            {
                string vantageKey = !string.IsNullOrEmpty(chart.Vantage?.Port)
                    ? chart.Vantage.Port
                    : (!string.IsNullOrEmpty(chart.Vantage?.Body) ? chart.Vantage.Body : chart.FindHereBody()?.Id);
                if (!string.IsNullOrEmpty(vantageKey))
                    ApplyVistaPortTheme(vantageKey);
            }
            if (_holotankBlipsRoot == null || chart == null || chart.Bodies.Count == 0)
                return;
            if (ActiveHoloMode == BridgeHoloMode.LocalBubble)
                return;
            if (ActiveHoloMode == BridgeHoloMode.Auto && _holoShowingTacticalContacts)
                return;

            RebuildHoloTankProjection();
        }

        public void SetQuestDestinationPort(string portId)
        {
            string norm = string.IsNullOrWhiteSpace(portId) ? string.Empty : portId.Trim().ToLowerInvariant();
            if (string.Equals(QuestDestinationPortId, norm, StringComparison.OrdinalIgnoreCase))
                return;
            QuestDestinationPortId = norm;
            if (IsHoloShowingSolarSystem)
                RebuildHoloTankProjection();
        }

        private void RenderSolarSystemHoloIntoTank(TacSimSolarChartFrame chart)
        {
            HasHoloQuestDestinationRing = false;
            Material sunMat = UrpMaterialFactory.GetHologramUnlit("HoloSun", new Color(1.0f, 0.86f, 0.32f, 0.95f));
            Material hereMat = UrpMaterialFactory.GetHologramUnlit("HoloHereBody", new Color(0.25f, 1.0f, 0.72f, 0.92f));
            Material bodyMat = UrpMaterialFactory.GetHologramUnlit("HoloPlanet", new Color(0.42f, 0.82f, 1.0f, 0.82f));
            Material routeMat = UrpMaterialFactory.GetHologramUnlit("HoloRouteArc", new Color(1.0f, 0.76f, 0.26f, 0.65f));
            Material stemMat = UrpMaterialFactory.GetHologramUnlit("HoloStem", new Color(0.35f, 0.86f, 1.0f, 0.35f));
            Material questRingMat = UrpMaterialFactory.GetHologramUnlit("HoloQuestDestRing", new Color(1.0f, 0.86f, 0.24f, 0.96f));

            Material orbitTrackMat = UrpMaterialFactory.GetHologramUnlit("HoloSolarOrbitTrack", new Color(0.28f, 0.72f, 0.96f, 0.28f));
            Material hereOrbitMat = UrpMaterialFactory.GetHologramUnlit("HoloSolarHereOrbit", new Color(0.28f, 1.0f, 0.74f, 0.52f));
            ClearHoloSolarOrbitRings();

            // Resolve active quest destination port (including moons -> parent primary body, e.g. stickney -> phobos -> mars)
            string questPrimaryBodyId = string.Empty;
            if (!string.IsNullOrEmpty(QuestDestinationPortId))
            {
                var qRoute = chart.FindRouteForBodyOrPort(QuestDestinationPortId);
                string candidateBody = qRoute != null && !string.IsNullOrEmpty(qRoute.Body)
                    ? qRoute.Body
                    : QuestDestinationPortId;
                questPrimaryBodyId = PrimaryBodyId(chart, candidateBody);
            }

            // Glowing central Sun + translucent corona shell + main asteroid belt micro-specks (children of Sun so top-level counts stay invariant!)
            var sunGo = CreateHoloSphere(_holotankBlipsRoot, Vector3.zero, 0.13f, sunMat, clickableId: null, isSolar: false, isRock: false, stemMat: null);
            if (sunGo != null)
            {
                var corona = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                corona.name = "HoloSunCorona";
                corona.transform.SetParent(sunGo.transform, false);
                corona.transform.localPosition = Vector3.zero;
                corona.transform.localScale = Vector3.one * 1.48f;
                var cCol = corona.GetComponent<Collider>();
                if (cCol != null) { if (Application.isPlaying) Destroy(cCol); else DestroyImmediate(cCol); }
                corona.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetHologramUnlit("HoloSunCoronaMat", new Color(1.0f, 0.74f, 0.22f, 0.22f));

                AddHoloMicroLabel(sunGo.transform, "SOL", 0.92f, new Color(1.0f, 0.92f, 0.56f), 0.38f);

                // Subtle Main Asteroid Belt ring specks (scaled in Sun local space: 1/0.13 = 7.69)
                Material beltSpeckMat = UrpMaterialFactory.GetHologramUnlit("HoloBeltSpeck", new Color(0.45f, 0.76f, 0.92f, 0.45f));
                const int BeltCount = 24;
                for (int bi = 0; bi < BeltCount; bi++)
                {
                    float ang = (bi / (float)BeltCount) * Mathf.PI * 2f + (bi % 3) * 0.08f;
                    float radM = 0.42f + ((bi % 5) - 2) * 0.016f;
                    float yOffM = ((bi % 3) - 1) * 0.014f;
                    var speck = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    speck.name = $"HoloBeltSpeck_{bi}";
                    speck.transform.SetParent(sunGo.transform, false);
                    speck.transform.localPosition = new Vector3(Mathf.Cos(ang) * radM, yOffM, Mathf.Sin(ang) * radM) / 0.13f;
                    speck.transform.localScale = Vector3.one * (0.0085f / 0.13f);
                    speck.transform.localRotation = Quaternion.Euler(bi * 29f, bi * 47f, bi * 17f);
                    var spCol = speck.GetComponent<Collider>();
                    if (spCol != null) { if (Application.isPlaying) Destroy(spCol); else DestroyImmediate(spCol); }
                    speck.GetComponent<MeshRenderer>().sharedMaterial = beltSpeckMat;
                }
            }

            var bodyPositions = new Dictionary<string, Vector3>(StringComparer.OrdinalIgnoreCase);
            var primarySpheres = new Dictionary<string, (GameObject sphere, float diameter)>(StringComparer.OrdinalIgnoreCase);
            int orbitRingsAdded = 0;
            for (int i = 0; i < chart.Bodies.Count; i++)
            {
                var b = chart.Bodies[i];
                if (!string.IsNullOrEmpty(b.ParentId)) continue;
                Vector3 pos = chart.ProjectBodyToBridgeHoloTank(b, maxRadiusM: 0.68f, maxVertM: 0.28f);
                bodyPositions[b.Id] = pos;
                var route = chart.FindRouteForBodyOrPort(b.Id);
                string clickSlug = route != null && !string.IsNullOrEmpty(route.To) ? route.To : b.Id;
                float diam = b.Here ? 0.095f : 0.062f;
                Material bMat = b.Here ? hereMat : ResolveHoloPlanetMaterial(b.Id, bodyMat);
                var sphereGo = CreateHoloSphere(_holotankBlipsRoot, pos, diam, bMat, clickableId: clickSlug, isSolar: true, isRock: false, stemMat: stemMat);
                if (sphereGo != null)
                {
                    primarySpheres[b.Id] = (sphereGo, diam);
                    string bodyName = !string.IsNullOrEmpty(b.Label) ? b.Label : b.Id;
                    Color lblCol = b.Here ? new Color(0.45f, 1.0f, 0.80f) : new Color(0.76f, 0.92f, 1.0f);
                    AddHoloMicroLabel(sphereGo.transform, bodyName.ToUpperInvariant(), 0.95f, lblCol, b.Here ? 0.44f : 0.34f);

                    // Signature planetary rings for Saturn (and subtle orbital ring for Jupiter)
                    if (string.Equals(b.Id, "saturn", StringComparison.OrdinalIgnoreCase))
                    {
                        var satRing = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                        satRing.name = "HoloSaturnRings";
                        satRing.transform.SetParent(sphereGo.transform, false);
                        satRing.transform.localPosition = Vector3.zero;
                        satRing.transform.localRotation = Quaternion.Euler(22f, 0f, 14f);
                        satRing.transform.localScale = new Vector3(2.25f, 0.03f, 2.25f);
                        var srCol = satRing.GetComponent<Collider>();
                        if (srCol != null) { if (Application.isPlaying) Destroy(srCol); else DestroyImmediate(srCol); }
                        satRing.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetHologramUnlit("HoloSaturnRingMat", new Color(0.95f, 0.84f, 0.56f, 0.42f));
                    }
                }

                bool isQuestTarget = !string.IsNullOrEmpty(QuestDestinationPortId) &&
                                     (string.Equals(b.Id, QuestDestinationPortId, StringComparison.OrdinalIgnoreCase) ||
                                      string.Equals(clickSlug, QuestDestinationPortId, StringComparison.OrdinalIgnoreCase) ||
                                      (!string.IsNullOrEmpty(questPrimaryBodyId) &&
                                       string.Equals(b.Id, questPrimaryBodyId, StringComparison.OrdinalIgnoreCase)));
                if (isQuestTarget && sphereGo != null)
                {
                    // Mount golden halo ring as a child of the planet sphere so HoloTankContacts & HoloSolarOrbitRingCount stay invariant!
                    var qRingGo = new GameObject("HoloQuestRing");
                    qRingGo.transform.SetParent(sphereGo.transform, false);
                    var qlr = qRingGo.AddComponent<LineRenderer>();
                    qlr.useWorldSpace = false;
                    qlr.loop = true;
                    qlr.startWidth = 0.011f;
                    qlr.endWidth = 0.011f;
                    qlr.sharedMaterial = questRingMat;
                    const int QuestSegs = 24;
                    qlr.positionCount = QuestSegs;
                    for (int s = 0; s < QuestSegs; s++)
                    {
                        float ang = (s / (float)QuestSegs) * Mathf.PI * 2f;
                        qlr.SetPosition(s, new Vector3(Mathf.Cos(ang) * 1.15f, 0f, Mathf.Sin(ang) * 1.15f));
                    }
                    HasHoloQuestDestinationRing = true;
                }

                float orbitRadius = new Vector2(pos.x, pos.z).magnitude;
                if (_holoSolarOrbitRingsRoot != null && orbitRadius > 0.05f && orbitRingsAdded < 10)
                {
                    var ringGo = new GameObject($"SolarOrbit_{b.Id}");
                    ringGo.transform.SetParent(_holoSolarOrbitRingsRoot, false);
                    var lr = ringGo.AddComponent<LineRenderer>();
                    lr.useWorldSpace = false;
                    lr.loop = true;
                    lr.startWidth = b.Here ? 0.009f : 0.005f;
                    lr.endWidth = b.Here ? 0.009f : 0.005f;
                    lr.sharedMaterial = b.Here ? hereOrbitMat : orbitTrackMat;
                    const int OrbitSegs = 36;
                    lr.positionCount = OrbitSegs;
                    for (int s = 0; s < OrbitSegs; s++)
                    {
                        float ang = (s / (float)OrbitSegs) * Mathf.PI * 2f;
                        lr.SetPosition(s, new Vector3(Mathf.Cos(ang) * orbitRadius, 0f, Mathf.Sin(ang) * orbitRadius));
                    }
                    orbitRingsAdded++;
                }
            }

            // Render orbiting moons (Luna, Phobos, Deimos, Titan, etc.) as children of their parent planet sphere for close-up holo zoom!
            Material moonMat = UrpMaterialFactory.GetHologramUnlit("HoloMoon", new Color(0.74f, 0.90f, 1.0f, 0.88f));
            var moonCountByParent = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < chart.Bodies.Count; i++)
            {
                var m = chart.Bodies[i];
                if (string.IsNullOrEmpty(m.ParentId)) continue;
                if (!primarySpheres.TryGetValue(m.ParentId, out var parentEntry) || parentEntry.sphere == null) continue;
                moonCountByParent.TryGetValue(m.ParentId, out int mIdx);
                moonCountByParent[m.ParentId] = mIdx + 1;

                float mAng = (mIdx * 2.15f) + 0.65f;
                float mDistLocal = 1.25f + mIdx * 0.42f;
                var moonGo = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                moonGo.name = $"HoloMoon_{m.Id}";
                moonGo.transform.SetParent(parentEntry.sphere.transform, false);
                moonGo.transform.localPosition = new Vector3(Mathf.Cos(mAng) * mDistLocal, 0.18f * (mIdx % 2 == 0 ? 1f : -1f), Mathf.Sin(mAng) * mDistLocal);
                moonGo.transform.localScale = Vector3.one * 0.28f;
                var mCol = moonGo.GetComponent<Collider>();
                if (mCol != null) { if (Application.isPlaying) Destroy(mCol); else DestroyImmediate(mCol); }
                moonGo.GetComponent<MeshRenderer>().sharedMaterial = m.Here ? hereMat : moonMat;
            }

            // Route beams between cleared corridor bodies, one for each pair: the ports of a body share its legs
            var beamsDrawn = new HashSet<(string, string)>();
            for (int i = 0; i < chart.Routes.Count; i++)
            {
                var r = chart.Routes[i];
                for (int k = 0; k < r.Legs.Count; k++)
                {
                    string from = PrimaryBodyId(chart, r.Legs[k].From);
                    string to = PrimaryBodyId(chart, r.Legs[k].To);
                    if (bodyPositions.TryGetValue(from, out Vector3 a) &&
                        bodyPositions.TryGetValue(to, out Vector3 b) &&
                        beamsDrawn.Add((from, to)))
                    {
                        Vector3 diff = b - a;
                        float len = diff.magnitude;
                        if (len < 0.01f) continue;
                        var beam = CreateLocalBox(_holotankBlipsRoot, $"HoloRoute_{r.To}_{k}", (a + b) * 0.5f, new Vector3(0.012f, 0.012f, len), routeMat, collider: false);
                        beam.transform.localRotation = Quaternion.LookRotation(diff.normalized, Vector3.up);
                    }
                }
            }

            if (_holoTransitUnderWay)
            {
                Vector3 originPos = ResolveHoloBodyPosition(chart, bodyPositions, _holoTransitOrigin, fallbackHere: true, new Vector3(-0.44f, 0.04f, 0f));
                Vector3 destPos = ResolveHoloBodyPosition(chart, bodyPositions, _holoTransitDest, fallbackHere: false, new Vector3(0.44f, 0.04f, 0f));
                if (Vector3.Distance(originPos, destPos) < 0.05f)
                {
                    originPos = new Vector3(-0.44f, 0.04f, 0f);
                    destPos = new Vector3(0.44f, 0.04f, 0f);
                }
                RenderTransitArcOverlay(originPos, destPos, stemMat, apexLiftY: 0.16f);
            }
        }

        /// <summary>The body that the tank places for this one: a moon stands at its planet.</summary>
        private static string PrimaryBodyId(TacSimSolarChartFrame chart, string bodyId)
        {
            string parent = chart.FindBody(bodyId)?.ParentId;
            return string.IsNullOrEmpty(parent) ? bodyId : parent;
        }

        private static Vector3 ResolveHoloBodyPosition(
            TacSimSolarChartFrame chart,
            Dictionary<string, Vector3> bodyPositions,
            string portOrBody,
            bool fallbackHere,
            Vector3 defaultPos)
        {
            if (!string.IsNullOrWhiteSpace(portOrBody))
            {
                string key = portOrBody.Trim();
                if (bodyPositions.TryGetValue(PrimaryBodyId(chart, key), out Vector3 direct))
                    return direct;
                var route = chart.FindRouteForBodyOrPort(key);
                if (route != null && !string.IsNullOrEmpty(route.Body) &&
                    bodyPositions.TryGetValue(PrimaryBodyId(chart, route.Body), out Vector3 rPos))
                    return rPos;
            }
            if (fallbackHere)
            {
                var hereBody = chart.FindHereBody();
                if (hereBody != null && bodyPositions.TryGetValue(PrimaryBodyId(chart, hereBody.Id), out Vector3 hPos))
                    return hPos;
            }
            return defaultPos;
        }

        private void RenderCorridorTransitArcIntoTank()
        {
            Material originMat = UrpMaterialFactory.GetHologramUnlit("HoloTransitOrigin", new Color(0.32f, 0.84f, 1.0f, 0.90f));
            Material destMat = UrpMaterialFactory.GetHologramUnlit("HoloTransitDest", new Color(1.0f, 0.82f, 0.28f, 0.95f));
            Material stemMat = UrpMaterialFactory.GetHologramUnlit("HoloStem", new Color(0.35f, 0.86f, 1.0f, 0.35f));

            Vector3 originPos = new Vector3(-0.48f, 0.04f, 0f);
            Vector3 destPos = new Vector3(0.48f, 0.04f, 0f);

            var originGo = CreateHoloSphere(_holotankBlipsRoot, originPos, 0.09f, originMat, clickableId: null, isSolar: false, isRock: false, stemMat: stemMat);
            if (originGo != null) originGo.name = "HoloTransitOrigin";

            string destClick = !string.IsNullOrWhiteSpace(_holoTransitDest) &&
                               MushProtocol.TryValidateSafeCommandToken(_holoTransitDest.Split(' ')[0], out string safeDest)
                ? safeDest.ToLowerInvariant()
                : null;
            var destGo = CreateHoloSphere(_holotankBlipsRoot, destPos, 0.11f, destMat, clickableId: destClick, isSolar: !string.IsNullOrEmpty(destClick), isRock: false, stemMat: stemMat);
            if (destGo != null) destGo.name = "HoloTransitDest";

            RenderTransitArcOverlay(originPos, destPos, stemMat, apexLiftY: 0.22f);
        }

        private void RenderTransitArcOverlay(Vector3 originPos, Vector3 destPos, Material stemMat, float apexLiftY)
        {
            Material doneMat = UrpMaterialFactory.GetHologramUnlit("HoloTransitDoneSeg", new Color(0.26f, 1.0f, 0.72f, 0.92f));
            Material remMat = UrpMaterialFactory.GetHologramUnlit("HoloTransitRemSeg", new Color(0.36f, 0.78f, 1.0f, 0.48f));
            Material shipMat = UrpMaterialFactory.GetHologramUnlit("HoloTransitShip", new Color(0.38f, 1.0f, 0.78f, 0.98f));

            const int Segments = 10;
            float clampedProg = Mathf.Clamp(_holoTransitProgress01, 0.04f, 0.96f);

            Vector3 EvalArc(float t)
            {
                Vector3 p = Vector3.Lerp(originPos, destPos, t);
                p.y += 4f * t * (1f - t) * apexLiftY;
                return p;
            }

            for (int i = 0; i < Segments; i++)
            {
                float t0 = i / (float)Segments;
                float t1 = (i + 1) / (float)Segments;
                Vector3 p0 = EvalArc(t0);
                Vector3 p1 = EvalArc(t1);
                Vector3 diff = p1 - p0;
                float len = diff.magnitude;
                if (len < 0.005f) continue;
                bool traversed = (t0 + t1) * 0.5f <= clampedProg;
                var seg = CreateLocalBox(
                    _holotankBlipsRoot,
                    $"HoloTransitArcSeg_{i}",
                    (p0 + p1) * 0.5f,
                    new Vector3(traversed ? 0.018f : 0.012f, traversed ? 0.018f : 0.012f, len),
                    traversed ? doneMat : remMat,
                    collider: false);
                seg.transform.localRotation = Quaternion.LookRotation(diff.normalized, Vector3.up);
            }

            Vector3 shipPos = EvalArc(clampedProg);
            var shipGo = CreateHoloSphere(_holotankBlipsRoot, shipPos, 0.095f, shipMat, clickableId: null, isSolar: false, isRock: false, stemMat: stemMat);
            if (shipGo != null)
            {
                shipGo.name = "HoloTransitOwnship";
                _holoTransitShipMarker = shipGo.transform;
            }

            // A glowing amber marker where she begins to brake: the middle of a passage without a coast
            Material flipMat = UrpMaterialFactory.GetHologramUnlit("HoloTransitFlip", new Color(1.0f, 0.80f, 0.24f, 0.96f));
            Vector3 flipPos = EvalArc(_holoBrakes01);
            var flipGo = CreateHoloSphere(_holotankBlipsRoot, flipPos, 0.058f, flipMat, clickableId: null, isSolar: false, isRock: false, stemMat: null);
            if (flipGo != null)
            {
                flipGo.name = "HoloTransitFlipPoint";
                var flipRing = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                flipRing.name = "HoloFlipHaloRing";
                flipRing.transform.SetParent(flipGo.transform, false);
                flipRing.transform.localPosition = Vector3.zero;
                flipRing.transform.localScale = new Vector3(2.2f, 0.05f, 2.2f);
                var frCol = flipRing.GetComponent<Collider>();
                if (frCol != null) { if (Application.isPlaying) Destroy(frCol); else DestroyImmediate(frCol); }
                flipRing.GetComponent<MeshRenderer>().sharedMaterial = flipMat;
                AddHoloMicroLabel(flipGo.transform, $"FLIP {Mathf.RoundToInt(_holoBrakes01 * 100f)}%", 1.1f, new Color(1.0f, 0.88f, 0.42f), 0.36f);
                HasHoloFlipMidpointMarker = true;
            }

            IsHoloShowingTransitArc = true;
        }

        private static void CreateHoloSphere(Transform parent, Vector3 localPos, float diameter, Material mat)
        {
            var s = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            s.transform.SetParent(parent, false);
            s.transform.localPosition = localPos;
            s.transform.localScale = Vector3.one * diameter;
            var col = s.GetComponent<Collider>();
            if (col != null) { if (Application.isPlaying) Destroy(col); else DestroyImmediate(col); }
            s.GetComponent<MeshRenderer>().sharedMaterial = mat;
        }

        private GameObject CreateHoloSphere(Transform parent, Vector3 localPos, float diameter, Material mat, string clickableId, bool isSolar, bool isRock, Material stemMat)
        {
            var s = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            s.transform.SetParent(parent, false);
            s.transform.localPosition = localPos;
            s.transform.localScale = Vector3.one * diameter;
            s.GetComponent<MeshRenderer>().sharedMaterial = mat;

            if (!string.IsNullOrWhiteSpace(clickableId))
            {
                var sc = s.GetComponent<SphereCollider>();
                if (sc != null) sc.radius = 0.85f; // Generous hit volume for effortless 3D bridge clicking
                var marker = s.AddComponent<BridgeHoloMarker>();
                marker.TargetId = clickableId.Trim();
                marker.DisplayLabel = clickableId.Trim();
                marker.IsSolarBody = isSolar;
                marker.IsRock = isRock;
                _holoClickNodes.Add(marker);
            }
            else
            {
                var col = s.GetComponent<Collider>();
                if (col != null) { if (Application.isPlaying) Destroy(col); else DestroyImmediate(col); }
            }

            // Vertical altitude drop stem kept as a child of the blip so parent childCount & indices stay exact!
            if (stemMat != null && Mathf.Abs(localPos.y) > 0.02f && diameter > 0.01f)
            {
                float invScale = 1f / diameter;
                var stem = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                stem.name = "HoloAltitudeStem";
                stem.transform.SetParent(s.transform, false);
                stem.transform.localPosition = new Vector3(0f, -localPos.y * 0.5f * invScale, 0f);
                stem.transform.localScale = new Vector3(0.08f, Mathf.Abs(localPos.y) * 0.5f * invScale, 0.08f);
                var stCol = stem.GetComponent<Collider>();
                if (stCol != null) { if (Application.isPlaying) Destroy(stCol); else DestroyImmediate(stCol); }
                stem.GetComponent<MeshRenderer>().sharedMaterial = stemMat;
            }
            return s;
        }

        private static GameObject CreateLocalBox(Transform parent, string name, Vector3 localPos, Vector3 scale, Material mat, bool collider)
        {
            var go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = scale;
            if (!collider)
            {
                var c = go.GetComponent<Collider>();
                if (c != null) { if (Application.isPlaying) Destroy(c); else DestroyImmediate(c); }
            }
            go.GetComponent<MeshRenderer>().sharedMaterial = mat;
            return go;
        }

        private static TextMeshPro CreateLocalTmp(Transform parent, Vector3 localPos, Quaternion localRot, string text, float size, bool allowRichText = false)
        {
            var go = new GameObject("GaugeText");
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.richText = allowRichText;
            tmp.text = text;
            tmp.fontSize = Mathf.Min(size, 0.92f);
            tmp.color = new Color(0.78f, 0.95f, 1.0f);
            tmp.alignment = TextAlignmentOptions.TopLeft;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            tmp.overflowMode = TextOverflowModes.Truncate;
            tmp.rectTransform.sizeDelta = new Vector2(2.25f, 1.0f);
            return tmp;
        }

        private static Material ResolveHoloPlanetMaterial(string bodyId, Material fallback)
        {
            if (string.IsNullOrEmpty(bodyId)) return fallback;
            string low = bodyId.Trim().ToLowerInvariant();
            if (low == "mars" || low == "phobos" || low == "deimos")
                return UrpMaterialFactory.GetHologramUnlit("HoloMars", new Color(1.0f, 0.52f, 0.34f, 0.88f));
            if (low == "earth" || low == "luna")
                return UrpMaterialFactory.GetHologramUnlit("HoloEarth", new Color(0.32f, 0.78f, 1.0f, 0.90f));
            if (low == "ceres")
                return UrpMaterialFactory.GetHologramUnlit("HoloCeres", new Color(0.76f, 0.86f, 0.94f, 0.90f));
            if (low == "vesta")
                return UrpMaterialFactory.GetHologramUnlit("HoloVesta", new Color(0.84f, 0.80f, 0.68f, 0.86f));
            if (low == "jupiter")
                return UrpMaterialFactory.GetHologramUnlit("HoloJupiter", new Color(0.96f, 0.76f, 0.54f, 0.88f));
            if (low == "saturn" || low == "titan")
                return UrpMaterialFactory.GetHologramUnlit("HoloSaturn", new Color(0.96f, 0.86f, 0.58f, 0.88f));
            return fallback;
        }

        private static void AddHoloMicroLabel(Transform parent, string label, float localY, Color color, float fontSize)
        {
            if (parent == null || string.IsNullOrWhiteSpace(label)) return;
            var bbGo = new GameObject("HoloMicroLabel");
            bbGo.transform.SetParent(parent, false);
            bbGo.transform.localPosition = new Vector3(0f, localY, 0f);
            // Counter-scale parent sphere diameter so the micro-label stays crisp in world meters
            float parentScale = Mathf.Max(0.02f, parent.localScale.x);
            bbGo.transform.localScale = Vector3.one / parentScale;
            var bb = bbGo.AddComponent<WorldBillboard>();
            var txtGo = new GameObject("Label");
            txtGo.transform.SetParent(bbGo.transform, false);
            var tmp = txtGo.AddComponent<TextMeshPro>();
            tmp.richText = false;
            tmp.text = label;
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.rectTransform.sizeDelta = new Vector2(0.42f, 0.08f);
            bb.NameplateText = tmp;
        }

        private static TextMeshPro CreateCrewBillboardTmp(Transform parent, string name, Vector3 localPos, string text, float fontSize, Color color, bool allowRichText = false)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            var tmp = go.AddComponent<TextMeshPro>();
            tmp.richText = allowRichText;
            tmp.text = text;
            tmp.fontSize = fontSize;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.Normal;
            tmp.rectTransform.sizeDelta = new Vector2(2.4f, 0.8f);
            return tmp;
        }
    }
}
