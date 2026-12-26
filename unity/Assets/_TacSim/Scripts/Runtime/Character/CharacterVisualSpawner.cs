using System;
using System.Collections.Generic;
using TacSim.Core;
using UnityEngine;

namespace TacSim.Character
{
    /// <summary>
    /// Wave 198: Procedural expressive upper-body emote &amp; social gesture channels layered cleanly
    /// over both Humanoid bones and the articulated fallback suit rig.
    /// </summary>
    public enum CharacterEmoteKind
    {
        None = 0,
        Wave = 1,
        Talk = 2,
        Interact = 3,
        Salute = 4,
        Think = 5,
        Handoff = 6
    }

    /// <summary>
    /// Wave 206: Contextual living idle fidgets layered softly when standing still,
    /// smoothly cancelling the instant the character walks, sprints, sits, or emotes.
    /// </summary>
    public enum CharacterIdleFidgetKind
    {
        None = 0,
        ConcourseScan = 1,
        WristSlateCheck = 2,
        WeightShift = 3
    }

    /// <summary>
    /// Instantiates Ida Faber character prefabs (Stellar Trooper / Cyberpunk Street Fighter for player,
    /// Techwear Girls / Stellar Girl Astra / Stellar Girl Celeste for station cast), sanitizes any
    /// vendor hair/shader issues for URP, and drives grounded procedural Humanoid locomotion over
    /// Ida Faber's authored Idle pose so feet stay planted on the deck and hands keep natural posture.
    /// </summary>
    public sealed class CharacterVisualSpawner : MonoBehaviour
    {
        private GameObject _activeModel;
        private Animator _animator;

        // Cached Humanoid bones for LateUpdate grounded stride / helm pose over A_Idle
        private bool _hasHumanoidBones;
        private Transform _hips;
        private Transform _spine;
        private Transform _chest;
        private Transform _upperChest;
        private Transform _neck;
        private Transform _head;
        private Transform _leftShoulder;
        private Transform _rightShoulder;
        private Transform _leftUpperLeg;
        private Transform _rightUpperLeg;
        private Transform _leftLowerLeg;
        private Transform _rightLowerLeg;
        private Transform _leftFoot;
        private Transform _rightFoot;
        private Transform _leftUpperArm;
        private Transform _rightUpperArm;
        private Transform _leftLowerArm;
        private Transform _rightLowerArm;

        private bool _sampledIdleAnkle;
        private float _idleAnkleHeight = 0.095f;
        private Renderer[] _cachedRenderers;
        private bool _hasAuthoredLocomotionClips;
        private bool _hasAuthoredSitClip;
        private bool _isVisible = true;
        private TacSimAvatarProfile _appliedAvatarProfile;
        private string _appliedAvatarWireSpec = string.Empty;
        private readonly List<Material> _ownedCustomMaterials = new List<Material>();
        private readonly Dictionary<Renderer, Material[]> _originalRendererMaterials = new Dictionary<Renderer, Material[]>();

        public int OwnedCustomMaterialCountForTests => _ownedCustomMaterials.Count;
        public static int RepairedMaterialCacheCountForTests => RepairedMaterialCache.Count;

        public bool HasAuthoredLocomotionClips => _hasAuthoredLocomotionClips;
        public bool HasActiveVisual => _activeModel != null;
        public string AppliedAvatarWireSpec => _appliedAvatarWireSpec;
        public TacSimAvatarProfile AppliedAvatarProfile => _appliedAvatarProfile != null ? _appliedAvatarProfile.Clone() : null;

        // Wave 193: Fluid biomechanical locomotion & secondary motion state
        private float _planarSpeed;
        private bool _isSprinting;
        private bool _isSeated;
        private float _locoBlend;
        private float _sprintBlend;
        private float _seatBlend;
        private float _walkCyclePhase;
        private float _idleBreathPhase;
        private float _turnBankDeg;
        private float _accelPitchDeg;
        private float _headLookYawDeg;
        private float _pelvisYawDeg;
        private float _pelvisRollDeg;
        private float _chestCounterTwistDeg;
        private float _headStabilizeYawDeg;
        private float _leftAnklePitchDeg;
        private float _rightAnklePitchDeg;
        private float _leftKneeFlexDeg;
        private float _rightKneeFlexDeg;
        private float _leftElbowFlexDeg;
        private float _rightElbowFlexDeg;

        // Wave 198: Expressive upper-body social emotes & active seated helm console motion
        private CharacterEmoteKind _activeEmote = CharacterEmoteKind.None;
        private float _emoteElapsed;
        private float _emoteDuration;
        private float _emoteBlend;
        private float _seatedConsolePhase;
        private float _emoteRightArmPitchDeg;
        private float _emoteRightArmRollDeg;
        private float _emoteRightElbowFlexDeg;
        private float _emoteLeftArmPitchDeg;
        private float _emoteLeftElbowFlexDeg;
        private float _emoteHeadPitchDeg;
        private float _emoteHeadRollDeg;

        // Wave 202: Stair climb/descent incline posture & stride-synced footstep cadence
        private float _stairGradeBlend;
        private int _lastStrideHalfStep = -1;
        private int _footstepStrikeCount;
        public event Action<bool, bool> OnFootstepStrike;

        // Wave 206: Living idle fidgets, contrapposto stance, landing/brake recoil & attention head-pitch
        private CharacterIdleFidgetKind _activeIdleFidget = CharacterIdleFidgetKind.None;
        private int _nextIdleFidgetIndex;
        private float _idleStillSeconds;
        private float _idleFidgetElapsed;
        private float _idleFidgetDuration;
        private float _idleFidgetBlend;
        private float _idleFidgetLeftArmPitchDeg;
        private float _idleFidgetLeftElbowFlexDeg;
        private float _idleFidgetHeadYawDeg;
        private float _idleFidgetHeadPitchDeg;
        private float _idleFidgetHipRollDeg;
        private float _headLookPitchDeg;
        private float _landingRecoilBlend;
        private float _prevVerticalSpeedMps;

        public float CurrentStairGradeBlend => _stairGradeBlend;
        public int FootstepStrikeCount => _footstepStrikeCount;
        public CharacterIdleFidgetKind ActiveIdleFidget => _activeIdleFidget;
        public float CurrentIdleFidgetBlend => _idleFidgetBlend;
        public float CurrentLandingRecoilBlend => _landingRecoilBlend;
        public float CurrentHeadLookPitchDeg => _headLookPitchDeg;
        public float CurrentIdleFidgetLeftArmPitchDeg => _idleFidgetLeftArmPitchDeg;
        public float CurrentIdleFidgetHeadYawDeg => _idleFidgetHeadYawDeg;
        public string CurrentPostureLabel
        {
            get
            {
                if (_isSeated || _seatBlend > 0.45f) return "Seated";
                if (_landingRecoilBlend > 0.25f) return "Bracing";
                if (_locoBlend > 0.25f)
                {
                    if (_stairGradeBlend > 0.25f) return "Climbing";
                    if (_stairGradeBlend < -0.25f) return "Descending";
                    if (_sprintBlend > 0.45f) return "Sprinting";
                    return "Walking";
                }
                if (_emoteBlend > 0.25f)
                {
                    if (_activeEmote == CharacterEmoteKind.Think) return "Thinking";
                    if (_activeEmote == CharacterEmoteKind.Handoff) return "Referring";
                }
                if (_idleFidgetBlend > 0.25f)
                {
                    if (_activeIdleFidget == CharacterIdleFidgetKind.WristSlateCheck) return "Checking Slate";
                    if (_activeIdleFidget == CharacterIdleFidgetKind.ConcourseScan) return "Scanning";
                    if (_activeIdleFidget == CharacterIdleFidgetKind.WeightShift) return "At Ease";
                }
                return "Standing";
            }
        }

        public float CurrentTurnBankDeg => _turnBankDeg;
        public float CurrentAccelPitchDeg => _accelPitchDeg;
        public float CurrentPelvisYawDeg => _pelvisYawDeg;
        public float CurrentPelvisRollDeg => _pelvisRollDeg;
        public float CurrentChestCounterTwistDeg => _chestCounterTwistDeg;
        public float CurrentHeadStabilizeYawDeg => _headStabilizeYawDeg;
        public float CurrentLeftAnklePitchDeg => _leftAnklePitchDeg;
        public float CurrentRightAnklePitchDeg => _rightAnklePitchDeg;
        public float CurrentLeftKneeFlexDeg => _leftKneeFlexDeg;
        public float CurrentRightKneeFlexDeg => _rightKneeFlexDeg;
        public float CurrentLeftElbowFlexDeg => _leftElbowFlexDeg;
        public float CurrentRightElbowFlexDeg => _rightElbowFlexDeg;
        public float CurrentIdleBreathPhase => _idleBreathPhase;
        public CharacterEmoteKind ActiveEmote => _activeEmote;
        public float CurrentEmoteBlend => _emoteBlend;
        public float CurrentSeatedConsolePhase => _seatedConsolePhase;
        public float CurrentEmoteRightArmPitchDeg => _emoteRightArmPitchDeg;
        public float CurrentEmoteRightElbowFlexDeg => _emoteRightElbowFlexDeg;
        public float CurrentEmoteHeadPitchDeg => _emoteHeadPitchDeg;
        public float CurrentHeadLookYawDeg => _headLookYawDeg;
        public bool HasArticulatedFallbackRig =>
            _hipsFallback != null &&
            _torsoFallback != null &&
            _headFallback != null &&
            _leftKneeFallback != null &&
            _rightKneeFallback != null &&
            _leftElbowFallback != null &&
            _rightElbowFallback != null;

        // Fallback articulated 2-segment suit pivots when commercial FBX packs are not imported
        private Transform _hipsFallback;
        private Transform _torsoFallback;
        private Transform _headFallback;
        private Transform _leftLegFallback;
        private Transform _rightLegFallback;
        private Transform _leftKneeFallback;
        private Transform _rightKneeFallback;
        private Transform _leftArmFallback;
        private Transform _rightArmFallback;
        private Transform _leftElbowFallback;
        private Transform _rightElbowFallback;
        private Vector3 _hipsFallbackRestPos;

        private static readonly int HashSpeed = Animator.StringToHash("Speed");
        private static readonly int HashSprinting = Animator.StringToHash("IsSprinting");
        private static readonly int HashSeated = Animator.StringToHash("Seated");

        private static readonly Dictionary<Material, Material> RepairedMaterialCache = new Dictionary<Material, Material>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        public static void ClearRepairedMaterialCache()
        {
            foreach (var kv in RepairedMaterialCache)
            {
                if (kv.Value != null && kv.Value != kv.Key)
                {
                    if (Application.isPlaying) Destroy(kv.Value);
                    else DestroyImmediate(kv.Value);
                }
            }
            RepairedMaterialCache.Clear();
        }

        public void SetVisible(bool visible)
        {
            _isVisible = visible;
            if (_activeModel != null && _activeModel.activeSelf != visible)
                _activeModel.SetActive(visible);
        }

        public void BuildPlayerVisual(TacSimAssetCatalog catalog, PlayerAvatarPreset preset)
        {
            BuildAvatarVisual(catalog, TacSimAvatarProfile.CreateDefault(preset));
        }

        public void BuildAvatarVisual(TacSimAssetCatalog catalog, TacSimAvatarProfile profile)
        {
            var resolved = profile != null ? profile.Clone() : TacSimAvatarProfile.CreateDefault();
            resolved.ClampForArchetype();
            string wire = resolved.ToWireSpec();

            // Fast in-place update when the same modular archetype is already spawned (zero T-pose flash!)
            // A figure of simple shapes stands in only until the models are there.
            bool standsIn = _hipsFallback != null && catalog != null && catalog.GetModularPlayerPrefab(resolved.Archetype) != null;
            if (!standsIn && _activeModel != null && _appliedAvatarProfile != null && _appliedAvatarProfile.Archetype == resolved.Archetype)
            {
                if (string.Equals(_appliedAvatarWireSpec, wire, StringComparison.Ordinal))
                    return;
                ApplyAvatarProfileInPlace(catalog, resolved);
                return;
            }

            ClearCurrent();
            _appliedAvatarProfile = resolved;
            _appliedAvatarWireSpec = wire;

            GameObject prefab = catalog != null ? catalog.GetModularPlayerPrefab(resolved.Archetype) : null;
            Color suitColor = resolved.GetSuitColor();
            Color visorColor = resolved.GetAccentColor() * 1.8f;
            AttachPrefabOrFallback(prefab, catalog != null ? catalog.humanoidAnimator : null, suitColor, visorColor, resolved, catalog);
        }

        public void ApplyAvatarProfileInPlace(TacSimAssetCatalog catalog, TacSimAvatarProfile profile)
        {
            var resolved = profile != null ? profile.Clone() : TacSimAvatarProfile.CreateDefault();
            resolved.ClampForArchetype();
            if (_activeModel == null || _appliedAvatarProfile == null || _appliedAvatarProfile.Archetype != resolved.Archetype)
            {
                BuildAvatarVisual(catalog, resolved);
                return;
            }
            _appliedAvatarProfile = resolved;
            _appliedAvatarWireSpec = resolved.ToWireSpec();
            ReleaseOwnedCustomMaterials();
            if (_hipsFallback != null)
            {
                ApplyFallbackAvatarAppearance(_activeModel, resolved);
            }
            else
            {
                ApplyModularAvatarProfile(_activeModel, resolved, catalog);
                SanitizeCharacterMaterials(_activeModel, preserveExplicitHairChoice: true);
            }
            _cachedRenderers = _activeModel.GetComponentsInChildren<Renderer>(false);
        }

        public void BuildNpcVisual(TacSimAssetCatalog catalog, string npcStableKey, bool isRemotePlayer = false, bool isMale = false, TacSimAvatarProfile remoteAvatar = null)
        {
            if (isRemotePlayer && remoteAvatar != null)
            {
                BuildAvatarVisual(catalog, remoteAvatar);
                uint rh = HashStableKey(npcStableKey);
                _idleBreathPhase = (rh % 628u) * 0.01f;
                _nextIdleFidgetIndex = (int)(rh % 3u);
                _idleStillSeconds = (rh % 32u) * 0.12f;
                return;
            }

            ClearCurrent();
            GameObject prefab = null;
            if (catalog != null)
            {
                prefab = isRemotePlayer
                    ? catalog.GetPlayerPrefab(isMale ? PlayerAvatarPreset.CyberpunkStreetFighterMale : PlayerAvatarPreset.CyberpunkStreetFighterFemale)
                    : catalog.GetNpcPrefabForKey(npcStableKey, isMale);
            }

            uint h = HashStableKey(npcStableKey);
            float hue = (h % 360u) / 360f;
            Color suit = Color.HSVToRGB(hue, 0.38f, 0.52f);
            Color accent = isRemotePlayer ? new Color(0.3f, 1f, 0.55f) * 1.5f : new Color(1.0f, 0.72f, 0.25f) * 1.5f;
            AttachPrefabOrFallback(prefab, catalog != null ? catalog.humanoidAnimator : null, suit, accent);

            // Wave 211: Stagger per-NPC breathing & living idle fidget cadences so crowds never move in lockstep
            _idleBreathPhase = (h % 628u) * 0.01f;
            _nextIdleFidgetIndex = (int)(h % 3u);
            _idleStillSeconds = (h % 32u) * 0.12f;
        }

        private static uint HashStableKey(string key)
        {
            uint h = 2166136261u;
            if (!string.IsNullOrEmpty(key))
            {
                for (int i = 0; i < key.Length; i++)
                    h = (h ^ key[i]) * 16777619u;
            }
            return h;
        }

        private void OnDestroy()
        {
            ReleaseOwnedCustomMaterials();
        }

        private void ReleaseOwnedCustomMaterials()
        {
            // Review B-210: Restore original shared materials on live renderers BEFORE destroying
            // owned clones so switching away from custom outfit `5` never leaves destroyed slots.
            if (_ownedCustomMaterials.Count > 0 && _originalRendererMaterials.Count > 0)
            {
                var ownedSet = new HashSet<Material>(_ownedCustomMaterials);
                foreach (var kv in _originalRendererMaterials)
                {
                    var r = kv.Key;
                    var orig = kv.Value;
                    if (r == null || orig == null) continue;
                    var cur = r.sharedMaterials;
                    if (cur == null) continue;
                    bool referencesOwned = false;
                    for (int s = 0; s < cur.Length; s++)
                    {
                        if (cur[s] != null && ownedSet.Contains(cur[s]))
                        {
                            referencesOwned = true;
                            break;
                        }
                    }
                    if (referencesOwned)
                        r.sharedMaterials = orig;
                }
            }
            for (int i = 0; i < _ownedCustomMaterials.Count; i++)
            {
                var mat = _ownedCustomMaterials[i];
                if (mat == null) continue;
                if (Application.isPlaying) Destroy(mat);
                else DestroyImmediate(mat);
            }
            _ownedCustomMaterials.Clear();
        }

        /// <summary>
        /// Wave 211: Computes natural conversational body-turn yaw and head attention yaw/pitch for
        /// stationary NPCs &amp; crewmates facing an approaching or conversing listener.
        /// Within 4.2m (interaction range) or while speaking within 7.5m, the actor smoothly pivots their
        /// stance toward the listener; at mid-range (4.2m..7.5m) they glance softly with their head only.
        /// </summary>
        public static void ComputeConversationalAttention(
            float currentBodyYawDeg,
            Vector3 actorPos,
            Vector3 listenerPos,
            bool isSpeaking,
            float dt,
            out float nextBodyYawDeg,
            out float headLookYawDeg,
            out float headLookPitchDeg)
        {
            nextBodyYawDeg = currentBodyYawDeg;
            headLookYawDeg = 0f;
            headLookPitchDeg = 0f;

            Vector3 delta = listenerPos - actorPos;
            float flatSq = delta.x * delta.x + delta.z * delta.z;
            if (flatSq <= 0.1225f || flatSq >= 56.25f) // < 0.35m or >= 7.5m
                return;

            float flatDist = Mathf.Sqrt(flatSq);
            float bearingDeg = Mathf.Atan2(delta.x, delta.z) * Mathf.Rad2Deg;
            float relDeg = Mathf.DeltaAngle(currentBodyYawDeg, bearingDeg);

            if (isSpeaking || flatDist <= 4.2f)
            {
                float maxTurnDeg = (isSpeaking ? 135f : 68f) * Mathf.Max(0.001f, dt);
                nextBodyYawDeg = Mathf.MoveTowardsAngle(currentBodyYawDeg, bearingDeg, maxTurnDeg);
                float residualRel = Mathf.DeltaAngle(nextBodyYawDeg, bearingDeg);
                headLookYawDeg = Mathf.Clamp(residualRel * 0.72f, -30f, 30f);
                headLookPitchDeg = Mathf.Clamp(-Mathf.Atan2(delta.y, Mathf.Max(0.8f, flatDist)) * Mathf.Rad2Deg * 0.55f, -14f, 14f);
                return;
            }

            if (Mathf.Abs(relDeg) < 82f)
            {
                headLookYawDeg = Mathf.Clamp(relDeg * 0.55f, -26f, 26f);
                headLookPitchDeg = Mathf.Clamp(-Mathf.Atan2(delta.y, Mathf.Max(0.8f, flatDist)) * Mathf.Rad2Deg * 0.45f, -12f, 12f);
            }
        }

        /// <summary>
        /// Wave 198: Infers an expressive upper-body avatar emote from a player chat/pose/terminal command.
        /// </summary>
        public static CharacterEmoteKind InferEmoteFromCommand(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd))
                return CharacterEmoteKind.None;
            string t = cmd.Trim();
            string lower = t.ToLowerInvariant();
            if (lower.StartsWith("say ", StringComparison.Ordinal) || t.StartsWith("\"", StringComparison.Ordinal))
            {
                if (lower.Contains("hello") || lower.Contains(" hi") || lower.Contains("\"hi") ||
                    lower.Contains("hey") || lower.Contains("wave") || lower.Contains("o7"))
                    return CharacterEmoteKind.Wave;
                return CharacterEmoteKind.Talk;
            }
            if (lower.StartsWith("pose ", StringComparison.Ordinal) || t.StartsWith(":", StringComparison.Ordinal) || t.StartsWith(";", StringComparison.Ordinal))
            {
                if (lower.Contains("salut") || lower.Contains("o7"))
                    return CharacterEmoteKind.Salute;
                if (lower.Contains("wav") || lower.Contains("greets") || lower.Contains("beckon"))
                    return CharacterEmoteKind.Wave;
                if (lower.Contains("nod") || lower.Contains("talk") || lower.Contains("speak") || lower.Contains("point"))
                    return CharacterEmoteKind.Talk;
                return CharacterEmoteKind.Interact;
            }
            if (lower.StartsWith("+market/", StringComparison.Ordinal) ||
                lower.StartsWith("+coop/", StringComparison.Ordinal) ||
                lower.StartsWith("+ship/", StringComparison.Ordinal) ||
                lower.StartsWith("sim ", StringComparison.Ordinal))
                return CharacterEmoteKind.Interact;
            return CharacterEmoteKind.None;
        }

        /// <summary>
        /// Wave 198: Plays a timed procedural upper-body gesture (`Wave`, `Talk`, `Interact`, `Salute`)
        /// smoothly blended over standing, walking, or seated posture.
        /// </summary>
        public void TriggerEmote(CharacterEmoteKind kind, float durationSec = 2.0f)
        {
            if (kind == CharacterEmoteKind.None)
            {
                _activeEmote = CharacterEmoteKind.None;
                _emoteElapsed = 0f;
                _emoteDuration = 0f;
                return;
            }
            _activeEmote = kind;
            _emoteElapsed = 0f;
            float maxDur = kind == CharacterEmoteKind.Think ? 20.0f : 5.0f;
            _emoteDuration = Mathf.Clamp(durationSec, 0.45f, maxDur);
        }

        /// <summary>
        /// Wave 214: Clears a currently active emote if it matches `kind` (e.g., smoothly ending
        /// `Think` when `npc.thinking` clears without interrupting an already-playing `Talk` or `Handoff`).
        /// </summary>
        public void ClearEmote(CharacterEmoteKind kind)
        {
            if (_activeEmote == kind)
            {
                _activeEmote = CharacterEmoteKind.None;
                _emoteElapsed = 0f;
                _emoteDuration = 0f;
            }
        }

        /// <summary>
        /// Wave 206: Triggers a smooth knee-compression landing or hard-braking absorption recoil.
        /// </summary>
        public void TriggerLandingRecoil(float intensity = 0.85f)
        {
            float clamped = Mathf.Clamp01(intensity);
            if (clamped > _landingRecoilBlend)
                _landingRecoilBlend = clamped;
        }

        /// <summary>
        /// Wave 206: Plays a contextual idle fidget (concourse gaze scan, wrist comm-slate check, or relaxed weight shift).
        /// </summary>
        public void TriggerIdleFidget(CharacterIdleFidgetKind kind, float durationSec = 2.6f)
        {
            if (kind == CharacterIdleFidgetKind.None)
            {
                _activeIdleFidget = CharacterIdleFidgetKind.None;
                _idleFidgetElapsed = 0f;
                _idleFidgetDuration = 0f;
                return;
            }
            _activeIdleFidget = kind;
            _idleFidgetElapsed = 0f;
            _idleFidgetDuration = Mathf.Clamp(durationSec, 0.8f, 5.0f);
        }

        public void UpdateLocomotion(float planarSpeedMps, bool isSprinting, bool isSeated, float dt)
        {
            UpdateLocomotion(planarSpeedMps, isSprinting, isSeated, dt, 0f, 0f, 0f, 0f, 0f);
        }

        public void UpdateLocomotion(
            float planarSpeedMps,
            bool isSprinting,
            bool isSeated,
            float dt,
            float turnRateDegPerSec,
            float forwardAccelMps2,
            float targetHeadLookYawDeg = 0f,
            float verticalSpeedMps = 0f,
            float targetHeadLookPitchDeg = 0f)
        {
            float safeDt = Mathf.Max(0.0005f, dt);
            _planarSpeed = planarSpeedMps;
            _isSprinting = isSprinting;
            _isSeated = isSeated;

            // Wave 206: Auto-trigger knee-compression recoil on step-down landing arrest or hard sprint braking
            if (!isSeated)
            {
                if (_prevVerticalSpeedMps < -1.1f && verticalSpeedMps > -0.25f)
                {
                    float dropIntensity = Mathf.Clamp01((-_prevVerticalSpeedMps - 0.8f) / 2.2f);
                    TriggerLandingRecoil(Mathf.Max(0.55f, dropIntensity));
                }
                else if (forwardAccelMps2 < -4.2f && planarSpeedMps > 1.2f)
                {
                    float brakeIntensity = Mathf.Clamp01((-forwardAccelMps2 - 3.6f) / 6.0f);
                    TriggerLandingRecoil(Mathf.Clamp(brakeIntensity * 0.75f, 0.35f, 0.75f));
                }
            }
            else
            {
                _landingRecoilBlend = 0f;
            }
            _prevVerticalSpeedMps = verticalSpeedMps;
            _landingRecoilBlend = Mathf.MoveTowards(_landingRecoilBlend, 0f, safeDt * 2.8f);

            float targetLoco = (!isSeated && planarSpeedMps > 0.08f) ? Mathf.Clamp01(planarSpeedMps / 4.2f) : 0f;
            float targetSprint = (!isSeated && isSprinting && planarSpeedMps > 5.0f) ? 1f : 0f;
            float targetSeat = isSeated ? 1f : 0f;
            float targetStairGrade = (!isSeated && planarSpeedMps > 0.15f && Mathf.Abs(verticalSpeedMps) > 0.14f)
                ? Mathf.Clamp(verticalSpeedMps / 1.4f, -1f, 1f)
                : 0f;

            _locoBlend = Mathf.MoveTowards(_locoBlend, targetLoco, safeDt * 7.5f);
            _sprintBlend = Mathf.MoveTowards(_sprintBlend, targetSprint, safeDt * 6.0f);
            _seatBlend = Mathf.MoveTowards(_seatBlend, targetSeat, safeDt * 6.5f);
            _stairGradeBlend = Mathf.Lerp(_stairGradeBlend, targetStairGrade, 1f - Mathf.Exp(-9f * safeDt));

            // Smooth secondary inertia: lean organically into turns & pitch subtly on start/stop
            float bankScale = Mathf.Lerp(0.030f, 0.052f, _sprintBlend) * Mathf.Max(0.25f, _locoBlend);
            float targetTurnBank = isSeated ? 0f : Mathf.Clamp(-turnRateDegPerSec * bankScale, -10.5f, 10.5f);
            float targetAccelPitch = isSeated ? 0f : Mathf.Clamp(forwardAccelMps2 * 0.42f, -5.5f, 6.5f);
            float turnGlance = isSeated ? 0f : Mathf.Clamp(turnRateDegPerSec * 0.075f, -14f, 14f);
            float combinedHeadLook = Mathf.Clamp(targetHeadLookYawDeg + turnGlance, -28f, 28f);
            float clampedHeadPitch = Mathf.Clamp(targetHeadLookPitchDeg, -16f, 14f);

            float damp = 1f - Mathf.Exp(-10f * safeDt);
            _turnBankDeg = Mathf.Lerp(_turnBankDeg, targetTurnBank, damp);
            _accelPitchDeg = Mathf.Lerp(_accelPitchDeg, targetAccelPitch, damp);
            _headLookYawDeg = Mathf.Lerp(_headLookYawDeg, combinedHeadLook, 1f - Mathf.Exp(-8f * safeDt));
            _headLookPitchDeg = Mathf.Lerp(_headLookPitchDeg, clampedHeadPitch, 1f - Mathf.Exp(-8f * safeDt));

            _idleBreathPhase += safeDt * 2.15f;
            if (_idleBreathPhase > Mathf.PI * 200f)
                _idleBreathPhase -= Mathf.PI * 200f;

            if (isSeated)
            {
                _seatedConsolePhase += safeDt * 2.6f;
                if (_seatedConsolePhase > Mathf.PI * 200f)
                    _seatedConsolePhase -= Mathf.PI * 200f;
            }

            // Advance expressive emote envelope; sprinting smoothly cancels social gestures
            if (_activeEmote != CharacterEmoteKind.None)
            {
                if (_sprintBlend > 0.35f)
                {
                    _activeEmote = CharacterEmoteKind.None;
                    _emoteElapsed = 0f;
                    _emoteDuration = 0f;
                }
                else
                {
                    _emoteElapsed += safeDt;
                    if (_emoteElapsed >= _emoteDuration)
                    {
                        _activeEmote = CharacterEmoteKind.None;
                        _emoteElapsed = 0f;
                        _emoteDuration = 0f;
                    }
                }
            }
            float targetEmoteBlend = 0f;
            if (_activeEmote != CharacterEmoteKind.None && _emoteDuration > 0.01f)
            {
                float fadeIn = Mathf.Clamp01(_emoteElapsed / 0.22f);
                float fadeOut = Mathf.Clamp01((_emoteDuration - _emoteElapsed) / 0.30f);
                targetEmoteBlend = Mathf.Min(fadeIn, fadeOut);
            }
            _emoteBlend = Mathf.MoveTowards(_emoteBlend, targetEmoteBlend, safeDt * 7.5f);

            // Wave 206: Contextual living idle fidget scheduler (cancels smoothly on motion/seat/emote)
            bool canRunIdleFidget = !isSeated && _locoBlend < 0.08f && _activeEmote == CharacterEmoteKind.None && _landingRecoilBlend < 0.15f;
            if (!canRunIdleFidget)
            {
                _idleStillSeconds = 0f;
                if (_activeIdleFidget != CharacterIdleFidgetKind.None)
                {
                    _activeIdleFidget = CharacterIdleFidgetKind.None;
                    _idleFidgetElapsed = 0f;
                    _idleFidgetDuration = 0f;
                }
            }
            else if (_activeIdleFidget != CharacterIdleFidgetKind.None)
            {
                _idleFidgetElapsed += safeDt;
                if (_idleFidgetElapsed >= _idleFidgetDuration)
                {
                    _activeIdleFidget = CharacterIdleFidgetKind.None;
                    _idleFidgetElapsed = 0f;
                    _idleFidgetDuration = 0f;
                    _idleStillSeconds = 0f;
                }
            }
            else
            {
                _idleStillSeconds += safeDt;
                if (_idleStillSeconds >= 3.5f)
                {
                    _idleStillSeconds = 0f;
                    CharacterIdleFidgetKind nextKind = (_nextIdleFidgetIndex % 3) switch
                    {
                        0 => CharacterIdleFidgetKind.ConcourseScan,
                        1 => CharacterIdleFidgetKind.WristSlateCheck,
                        _ => CharacterIdleFidgetKind.WeightShift
                    };
                    _nextIdleFidgetIndex = (_nextIdleFidgetIndex + 1) % 3;
                    TriggerIdleFidget(nextKind, nextKind == CharacterIdleFidgetKind.WristSlateCheck ? 2.4f : 2.7f);
                }
            }

            float targetFidgetBlend = 0f;
            if (canRunIdleFidget && _activeIdleFidget != CharacterIdleFidgetKind.None && _idleFidgetDuration > 0.01f)
            {
                float fadeIn = Mathf.Clamp01(_idleFidgetElapsed / 0.35f);
                float fadeOut = Mathf.Clamp01((_idleFidgetDuration - _idleFidgetElapsed) / 0.40f);
                targetFidgetBlend = Mathf.Min(fadeIn, fadeOut);
            }
            _idleFidgetBlend = Mathf.MoveTowards(_idleFidgetBlend, targetFidgetBlend, safeDt * 4.5f);

            if (!isSeated && planarSpeedMps > 0.08f)
            {
                float stairCadenceBoost = 1f + Mathf.Abs(_stairGradeBlend) * 0.14f;
                float cadenceRadPerSec = Mathf.Lerp(6.8f, 11.4f, _sprintBlend) *
                                         Mathf.Clamp(planarSpeedMps / 4.6f, 0.50f, 1.35f) *
                                         stairCadenceBoost;
                _walkCyclePhase += safeDt * cadenceRadPerSec;
                int halfStep = Mathf.FloorToInt(_walkCyclePhase / Mathf.PI);
                if (halfStep != _lastStrideHalfStep && _locoBlend > 0.20f)
                {
                    _lastStrideHalfStep = halfStep;
                    _footstepStrikeCount++;
                    OnFootstepStrike?.Invoke(isSprinting && _sprintBlend > 0.35f, Mathf.Abs(_stairGradeBlend) > 0.25f);
                }
                if (_walkCyclePhase > Mathf.PI * 200f)
                {
                    _walkCyclePhase -= Mathf.PI * 200f;
                    _lastStrideHalfStep = Mathf.FloorToInt(_walkCyclePhase / Mathf.PI);
                }
            }
            else if (isSeated || _locoBlend < 0.05f)
            {
                _lastStrideHalfStep = -1;
            }

            EvaluateBiomechanicalPose();
            EvaluateEmotePose();
            EvaluateIdleFidgetPose();

            if (_animator != null && _animator.runtimeAnimatorController != null)
            {
                // When authored Walk/Run/Sit mocap clips are bound into TacSimHumanoid.controller, drive Mecanim
                // state transitions directly; otherwise keep Mecanim in authored Idle mocap (`A_Idle_F`) so pelvis
                // height, breathing, neck/head posture, and finger poses stay intact while LateUpdate drives stride!
                _animator.SetFloat(HashSpeed, (_hasAuthoredLocomotionClips && !isSeated) ? planarSpeedMps : 0f);
                _animator.SetBool(HashSprinting, _hasAuthoredLocomotionClips && !isSeated && isSprinting);
                _animator.SetBool(HashSeated, _hasAuthoredSitClip && isSeated);
                return;
            }

            ApplyFallbackArticulatedPose(safeDt);
        }

        private void EvaluateBiomechanicalPose()
        {
            float b = _locoBlend;
            float s = Mathf.Sin(_walkCyclePhase);
            float c = Mathf.Cos(_walkCyclePhase);
            float armLag = Mathf.Sin(_walkCyclePhase - 0.38f);

            // Pelvis counter-rotates with stride & dips gently on the swing-leg side
            _pelvisYawDeg = s * Mathf.Lerp(5.8f, 9.5f, _sprintBlend) * b;
            _pelvisRollDeg = -s * Mathf.Lerp(3.2f, 5.2f, _sprintBlend) * b;
            _chestCounterTwistDeg = -_pelvisYawDeg * 1.25f;
            _headStabilizeYawDeg = -(_pelvisYawDeg + _chestCounterTwistDeg) + _headLookYawDeg;

            // Knee flexion: peak during forward swing + subtle heel-strike shock absorption + Wave 202 high-knee stair climb
            float climbGrade = Mathf.Max(0f, _stairGradeBlend);
            float descendGrade = Mathf.Max(0f, -_stairGradeBlend);
            float kneeSwingAmp = (Mathf.Lerp(34f, 54f, _sprintBlend) + climbGrade * 24f - descendGrade * 6f) * b;
            float stanceCushion = (Mathf.Lerp(4f, 7f, _sprintBlend) + descendGrade * 12f) * b;
            float stairBaseBend = (climbGrade * 8f + descendGrade * 10f) * b;
            float recoilKneeDeg = _landingRecoilBlend * 24f;
            _leftKneeFlexDeg = Mathf.Max(0f, c) * kneeSwingAmp + Mathf.Max(0f, -s) * stanceCushion + (2f * b) + stairBaseBend + recoilKneeDeg;
            _rightKneeFlexDeg = Mathf.Max(0f, -c) * kneeSwingAmp + Mathf.Max(0f, s) * stanceCushion + (2f * b) + stairBaseBend + recoilKneeDeg;

            // Full ankle roll: dorsiflexion on forward swing / heel-strike, plantarflexion push-off at rear toe-off
            float dorsiAmp = Mathf.Lerp(11f, 15f, _sprintBlend) * b;
            float toeOffAmp = Mathf.Lerp(14f, 22f, _sprintBlend) * b;
            _leftAnklePitchDeg = -Mathf.Max(0f, c) * dorsiAmp + Mathf.Max(0f, -s) * toeOffAmp;
            _rightAnklePitchDeg = -Mathf.Max(0f, -c) * dorsiAmp + Mathf.Max(0f, s) * toeOffAmp;

            // Phase-lagged elbow flexion: forearms trail upper-arm momentum naturally
            float elbowBase = Mathf.Lerp(14f, 36f, _sprintBlend) * b;
            float elbowSwing = Mathf.Lerp(14f, 24f, _sprintBlend) * b;
            _leftElbowFlexDeg = elbowBase + Mathf.Max(0f, -armLag) * elbowSwing;
            _rightElbowFlexDeg = elbowBase + Mathf.Max(0f, armLag) * elbowSwing;
        }

        private void EvaluateEmotePose()
        {
            float e = _emoteBlend;
            if (e <= 0.001f || _activeEmote == CharacterEmoteKind.None)
            {
                _emoteRightArmPitchDeg = 0f;
                _emoteRightArmRollDeg = 0f;
                _emoteRightElbowFlexDeg = 0f;
                _emoteLeftArmPitchDeg = 0f;
                _emoteLeftElbowFlexDeg = 0f;
                _emoteHeadPitchDeg = 0f;
                _emoteHeadRollDeg = 0f;
                return;
            }

            float p = _emoteElapsed;
            switch (_activeEmote)
            {
                case CharacterEmoteKind.Wave:
                    _emoteRightArmPitchDeg = (-118f + Mathf.Sin(p * 7.5f) * 8f) * e;
                    _emoteRightArmRollDeg = (-28f + Mathf.Sin(p * 7.5f) * 16f) * e;
                    _emoteRightElbowFlexDeg = (42f + Mathf.Sin(p * 7.5f - 0.5f) * 18f) * e;
                    _emoteLeftArmPitchDeg = 0f;
                    _emoteLeftElbowFlexDeg = 0f;
                    _emoteHeadPitchDeg = -4f * e;
                    _emoteHeadRollDeg = 6f * e;
                    break;

                case CharacterEmoteKind.Talk:
                    _emoteRightArmPitchDeg = (-34f + Mathf.Sin(p * 5.2f) * 14f) * e;
                    _emoteRightArmRollDeg = -8f * e;
                    _emoteRightElbowFlexDeg = (46f + Mathf.Cos(p * 5.2f) * 16f) * e;
                    _emoteLeftArmPitchDeg = (-28f + Mathf.Cos(p * 4.4f) * 12f) * e;
                    _emoteLeftElbowFlexDeg = (40f + Mathf.Sin(p * 4.4f) * 14f) * e;
                    _emoteHeadPitchDeg = (Mathf.Sin(p * 3.8f) * 6.5f) * e;
                    _emoteHeadRollDeg = (Mathf.Sin(p * 2.1f) * 4.5f) * e;
                    break;

                case CharacterEmoteKind.Interact:
                    _emoteRightArmPitchDeg = (-54f + Mathf.Sin(p * 6.0f) * 7f) * e;
                    _emoteRightArmRollDeg = 6f * e;
                    _emoteRightElbowFlexDeg = (32f + Mathf.Cos(p * 6.0f) * 10f) * e;
                    _emoteLeftArmPitchDeg = (-18f) * e;
                    _emoteLeftElbowFlexDeg = 22f * e;
                    _emoteHeadPitchDeg = 7.5f * e;
                    _emoteHeadRollDeg = 0f;
                    break;

                case CharacterEmoteKind.Salute:
                    _emoteRightArmPitchDeg = -112f * e;
                    _emoteRightArmRollDeg = -22f * e;
                    _emoteRightElbowFlexDeg = 98f * e;
                    _emoteLeftArmPitchDeg = 0f;
                    _emoteLeftElbowFlexDeg = 0f;
                    _emoteHeadPitchDeg = -3f * e;
                    _emoteHeadRollDeg = 0f;
                    break;

                case CharacterEmoteKind.Think:
                    // Wave 214: Contemplative chin-rest posture with subtle breathing nod while npc.thinking is active
                    _emoteRightArmPitchDeg = (-82f + Mathf.Sin(p * 1.9f) * 3.5f) * e;
                    _emoteRightArmRollDeg = 14f * e;
                    _emoteRightElbowFlexDeg = (104f + Mathf.Cos(p * 1.9f) * 4.5f) * e;
                    _emoteLeftArmPitchDeg = -10f * e;
                    _emoteLeftElbowFlexDeg = 18f * e;
                    _emoteHeadPitchDeg = (-4.5f + Mathf.Sin(p * 1.3f) * 2.5f) * e;
                    _emoteHeadRollDeg = (7.5f + Mathf.Sin(p * 0.9f) * 2.0f) * e;
                    break;

                case CharacterEmoteKind.Handoff:
                    // Wave 214: Open-palm directional presentation gesture when referring a player to a colleague
                    _emoteRightArmPitchDeg = (-48f + Mathf.Sin(p * 3.6f) * 8f) * e;
                    _emoteRightArmRollDeg = (-34f + Mathf.Sin(p * 2.8f) * 7f) * e;
                    _emoteRightElbowFlexDeg = (24f + Mathf.Cos(p * 3.6f) * 9f) * e;
                    _emoteLeftArmPitchDeg = (-22f + Mathf.Cos(p * 3.2f) * 6f) * e;
                    _emoteLeftElbowFlexDeg = 32f * e;
                    _emoteHeadPitchDeg = (Mathf.Sin(p * 3.2f) * 4.5f) * e;
                    _emoteHeadRollDeg = -4.5f * e;
                    break;
            }
        }

        private void EvaluateIdleFidgetPose()
        {
            float f = _idleFidgetBlend;
            if (f <= 0.001f || _activeIdleFidget == CharacterIdleFidgetKind.None)
            {
                _idleFidgetLeftArmPitchDeg = 0f;
                _idleFidgetLeftElbowFlexDeg = 0f;
                _idleFidgetHeadYawDeg = 0f;
                _idleFidgetHeadPitchDeg = 0f;
                _idleFidgetHipRollDeg = 0f;
                return;
            }

            float p = _idleFidgetElapsed;
            switch (_activeIdleFidget)
            {
                case CharacterIdleFidgetKind.ConcourseScan:
                    _idleFidgetLeftArmPitchDeg = 0f;
                    _idleFidgetLeftElbowFlexDeg = 0f;
                    _idleFidgetHeadYawDeg = Mathf.Sin(p * 2.1f) * 18f * f;
                    _idleFidgetHeadPitchDeg = -2.5f * f;
                    _idleFidgetHipRollDeg = Mathf.Sin(p * 1.05f) * 2.2f * f;
                    break;

                case CharacterIdleFidgetKind.WristSlateCheck:
                    _idleFidgetLeftArmPitchDeg = -46f * f;
                    _idleFidgetLeftElbowFlexDeg = 68f * f;
                    _idleFidgetHeadYawDeg = -12f * f;
                    _idleFidgetHeadPitchDeg = 14f * f;
                    _idleFidgetHipRollDeg = -2.0f * f;
                    break;

                case CharacterIdleFidgetKind.WeightShift:
                    _idleFidgetLeftArmPitchDeg = -6f * f;
                    _idleFidgetLeftElbowFlexDeg = 10f * f;
                    _idleFidgetHeadYawDeg = 6f * Mathf.Sin(p * 1.4f) * f;
                    _idleFidgetHeadPitchDeg = 1.5f * f;
                    _idleFidgetHipRollDeg = 4.8f * f;
                    break;
            }
        }

        private void ApplyFallbackArticulatedPose(float safeDt)
        {
            if (_leftLegFallback == null || _rightLegFallback == null)
                return;

            float blend = 1f - Mathf.Exp(-14f * safeDt);
            if (_seatBlend > 0.05f)
            {
                float b = _seatBlend;
                float helmSweep = Mathf.Sin(_seatedConsolePhase * 0.45f) * 9.5f * b;
                float helmLeftTap = Mathf.Sin(_seatedConsolePhase * 1.9f) * 4.5f * b;
                float helmRightTap = Mathf.Cos(_seatedConsolePhase * 2.3f) * 4.5f * b;
                float breathSeat = Mathf.Sin(_idleBreathPhase) * 1.2f * b;
                if (_hipsFallback != null)
                {
                    _hipsFallback.localPosition = _hipsFallbackRestPos + Vector3.down * (0.28f * b);
                    _hipsFallback.localRotation = Quaternion.Slerp(_hipsFallback.localRotation, Quaternion.identity, blend);
                }
                if (_torsoFallback != null)
                    _torsoFallback.localRotation = Quaternion.Slerp(_torsoFallback.localRotation, Quaternion.Euler((5.5f + breathSeat) * b, helmSweep * 0.25f, 0f), blend);
                if (_headFallback != null)
                    _headFallback.localRotation = Quaternion.Slerp(_headFallback.localRotation, Quaternion.Euler(2.5f * b + _emoteHeadPitchDeg, _headLookYawDeg + helmSweep, _emoteHeadRollDeg), blend);

                _leftLegFallback.localRotation = Quaternion.Euler(-78f * b, 0f, 0f);
                _rightLegFallback.localRotation = Quaternion.Euler(-78f * b, 0f, 0f);
                if (_leftKneeFallback != null) _leftKneeFallback.localRotation = Quaternion.Euler(78f * b, 0f, 0f);
                if (_rightKneeFallback != null) _rightKneeFallback.localRotation = Quaternion.Euler(78f * b, 0f, 0f);
                if (_leftArmFallback != null) _leftArmFallback.localRotation = Quaternion.Euler(-34f * b + helmLeftTap + _emoteLeftArmPitchDeg, 0f, 4f * b);
                if (_rightArmFallback != null) _rightArmFallback.localRotation = Quaternion.Euler(-34f * b + helmRightTap + _emoteRightArmPitchDeg, 0f, -4f * b + _emoteRightArmRollDeg);
                if (_leftElbowFallback != null) _leftElbowFallback.localRotation = Quaternion.Euler(-38f * b - helmLeftTap * 1.4f - _emoteLeftElbowFlexDeg, 0f, 0f);
                if (_rightElbowFallback != null) _rightElbowFallback.localRotation = Quaternion.Euler(-38f * b - helmRightTap * 1.4f - _emoteRightElbowFlexDeg, 0f, 0f);
                return;
            }

            float breath = Mathf.Sin(_idleBreathPhase);
            float idleSway = Mathf.Sin(_idleBreathPhase * 0.5f) * (1f - _locoBlend);
            float s = Mathf.Sin(_walkCyclePhase);
            float c = Mathf.Cos(_walkCyclePhase);

            float climbGrade = Mathf.Max(0f, _stairGradeBlend);
            float descendGrade = Mathf.Max(0f, -_stairGradeBlend);
            float hipAmp = (Mathf.Lerp(24f, 38f, _sprintBlend) + climbGrade * 8f - descendGrade * 6f) * _locoBlend;
            float armAmp = (Mathf.Lerp(20f, 36f, _sprintBlend) + climbGrade * 7f) * _locoBlend;
            float stairTorsoPitch = (climbGrade * 11f - descendGrade * 6.5f) * _locoBlend;
            float spineLean = (Mathf.Lerp(3.5f, 9.5f, _sprintBlend) * _locoBlend) + _accelPitchDeg + stairTorsoPitch;

            // Double-frequency vertical pelvis bob + lateral stance weight shift + Wave 206 landing cushion & contrapposto
            float idleRelax = 1f - _locoBlend;
            float recoilDip = -_landingRecoilBlend * 0.085f;
            float verticalBob = (-Mathf.Abs(c) * Mathf.Lerp(0.026f, 0.044f, _sprintBlend) +
                                 Mathf.Lerp(0.012f, 0.022f, _sprintBlend)) * _locoBlend
                                + (breath * 0.006f * idleRelax)
                                + recoilDip;
            float lateralShift = (s * 0.022f * _locoBlend) + (idleSway * 0.008f) + (_idleFidgetHipRollDeg * 0.0045f);

            if (_hipsFallback != null)
            {
                _hipsFallback.localPosition = _hipsFallbackRestPos + new Vector3(lateralShift, verticalBob, 0f);
                _hipsFallback.localRotation = Quaternion.Euler(
                    _landingRecoilBlend * 4f,
                    _pelvisYawDeg,
                    _pelvisRollDeg + _turnBankDeg * 0.55f + _idleFidgetHipRollDeg);
            }
            if (_torsoFallback != null)
            {
                float breathPitch = -breath * 1.1f * idleRelax;
                _torsoFallback.localRotation = Quaternion.Euler(
                    spineLean + breathPitch + _landingRecoilBlend * 6.5f,
                    _chestCounterTwistDeg + _idleFidgetHeadYawDeg * 0.22f,
                    _turnBankDeg * 0.45f + idleSway * 1.1f - _idleFidgetHipRollDeg * 0.55f);
            }
            if (_headFallback != null)
            {
                _headFallback.localRotation = Quaternion.Euler(
                    -spineLean * 0.35f + breath * 0.5f * idleRelax + _headLookPitchDeg + _emoteHeadPitchDeg + _idleFidgetHeadPitchDeg,
                    _headStabilizeYawDeg + _idleFidgetHeadYawDeg,
                    -_turnBankDeg * 0.35f + _emoteHeadRollDeg);
            }

            float contrappostoKneeDeg = (3.5f + Mathf.Max(0f, _idleFidgetHipRollDeg) * 1.2f) * idleRelax;
            _leftLegFallback.localRotation = Quaternion.Euler(-s * hipAmp - _landingRecoilBlend * 12f, 0f, 0f);
            _rightLegFallback.localRotation = Quaternion.Euler(s * hipAmp - _landingRecoilBlend * 12f - contrappostoKneeDeg * 0.5f, 0f, 0f);
            if (_leftKneeFallback != null) _leftKneeFallback.localRotation = Quaternion.Euler(_leftKneeFlexDeg, 0f, 0f);
            if (_rightKneeFallback != null) _rightKneeFallback.localRotation = Quaternion.Euler(_rightKneeFlexDeg + contrappostoKneeDeg, 0f, 0f);

            float armOut = 3.5f + 2.5f * _locoBlend + _landingRecoilBlend * 9f;
            float eKeep = 1f - _emoteBlend * 0.85f;
            if (_leftArmFallback != null) _leftArmFallback.localRotation = Quaternion.Euler(s * armAmp * eKeep + _emoteLeftArmPitchDeg + _idleFidgetLeftArmPitchDeg, 0f, armOut);
            if (_rightArmFallback != null) _rightArmFallback.localRotation = Quaternion.Euler(-s * armAmp * eKeep + _emoteRightArmPitchDeg, 0f, -armOut + _emoteRightArmRollDeg);
            if (_leftElbowFallback != null) _leftElbowFallback.localRotation = Quaternion.Euler(-_leftElbowFlexDeg * eKeep - (4f * idleRelax) - _emoteLeftElbowFlexDeg - _idleFidgetLeftElbowFlexDeg, 0f, 0f);
            if (_rightElbowFallback != null) _rightElbowFallback.localRotation = Quaternion.Euler(-_rightElbowFlexDeg * eKeep - (4f * idleRelax) - _emoteRightElbowFlexDeg, 0f, 0f);
        }

        private void LateUpdate()
        {
            if (_animator == null)
                return;

            if (!_hasHumanoidBones)
                CacheHumanoidBones();
            if (!_hasHumanoidBones)
                return;

            Vector3 pitchAxis = transform.right;

            // 1. Ensure an upright standing base pose before layering seated or stride rotations:
            // Catches both knee-squat (> 20 deg) and forward/backward hip tilt (> 14 deg from -transform.up)
            // on un-rebuilt clips while leaving subtle mocap idle weight-shifts (~3-6 deg) and authored mocap clips untouched!
            bool allowStandingGuard = (!_hasAuthoredLocomotionClips || _locoBlend < 0.05f) &&
                                      (!_hasAuthoredSitClip || _seatBlend < 0.05f);
            if (allowStandingGuard &&
                _leftUpperLeg != null && _leftLowerLeg != null && _leftFoot != null &&
                _rightUpperLeg != null && _rightLowerLeg != null && _rightFoot != null)
            {
                Vector3 downDir = -transform.up;
                Vector3 lThigh = _leftLowerLeg.position - _leftUpperLeg.position;
                Vector3 lShin = _leftFoot.position - _leftLowerLeg.position;
                Vector3 rThigh = _rightLowerLeg.position - _rightUpperLeg.position;
                Vector3 rShin = _rightFoot.position - _rightLowerLeg.position;

                bool leftOffVertical = lThigh.sqrMagnitude > 0.001f && lShin.sqrMagnitude > 0.001f &&
                                       (Vector3.Angle(lThigh, lShin) > 20f || Vector3.Angle(lThigh, downDir) > 14f);
                bool rightOffVertical = rThigh.sqrMagnitude > 0.001f && rShin.sqrMagnitude > 0.001f &&
                                        (Vector3.Angle(rThigh, rShin) > 20f || Vector3.Angle(rThigh, downDir) > 14f);
                if (leftOffVertical || rightOffVertical)
                {
                    StraightenStandingLeg(_leftUpperLeg, _leftLowerLeg, _leftFoot, pitchAxis);
                    StraightenStandingLeg(_rightUpperLeg, _rightLowerLeg, _rightFoot, pitchAxis);
                }
            }

            // Sample exact boot-sole thickness below the ankle joint from actual rendered bounds on frame 1
            if (!_sampledIdleAnkle && _locoBlend < 0.01f && _seatBlend < 0.01f && _leftFoot != null && _rightFoot != null)
            {
                float lowestFootJointY = Mathf.Min(_leftFoot.position.y, _rightFoot.position.y);
                if (TryGetLowestRenderedY(out float minMeshY))
                {
                    float soleThickness = lowestFootJointY - minMeshY;
                    if (soleThickness >= 0.01f && soleThickness <= 0.25f)
                        _idleAnkleHeight = soleThickness;
                }
                _sampledIdleAnkle = true;
            }

            // 2. Bridge Helm Seated Pose (Wave 198: Active Console Hand Motion & Instrument Scan)
            if (_seatBlend > 0.001f)
            {
                if (!_hasAuthoredSitClip)
                {
                    float b = _seatBlend;
                    float helmSweep = Mathf.Sin(_seatedConsolePhase * 0.45f) * 9.0f * b;
                    float helmLeftTap = Mathf.Sin(_seatedConsolePhase * 1.9f) * 4.0f * b;
                    float helmRightTap = Mathf.Cos(_seatedConsolePhase * 2.3f) * 4.0f * b;
                    if (_leftUpperLeg != null) _leftUpperLeg.Rotate(pitchAxis, -75f * b, UnityEngine.Space.World);
                    if (_rightUpperLeg != null) _rightUpperLeg.Rotate(pitchAxis, -75f * b, UnityEngine.Space.World);
                    if (_leftLowerLeg != null) _leftLowerLeg.Rotate(pitchAxis, 75f * b, UnityEngine.Space.World);
                    if (_rightLowerLeg != null) _rightLowerLeg.Rotate(pitchAxis, 75f * b, UnityEngine.Space.World);
                    if (_chest != null) _chest.Rotate(pitchAxis, (4.5f + Mathf.Sin(_idleBreathPhase) * 1.1f) * b, UnityEngine.Space.World);
                    if (_head != null) _head.Rotate(Vector3.up, _headLookYawDeg + helmSweep, UnityEngine.Space.World);
                    if (_leftUpperArm != null) _leftUpperArm.Rotate(pitchAxis, (-32f * b) + helmLeftTap + _emoteLeftArmPitchDeg, UnityEngine.Space.World);
                    if (_rightUpperArm != null)
                    {
                        _rightUpperArm.Rotate(pitchAxis, (-32f * b) + helmRightTap + _emoteRightArmPitchDeg, UnityEngine.Space.World);
                        if (Mathf.Abs(_emoteRightArmRollDeg) > 0.1f)
                            _rightUpperArm.Rotate(transform.forward, _emoteRightArmRollDeg, UnityEngine.Space.World);
                    }
                    if (_leftLowerArm != null) _leftLowerArm.Rotate(pitchAxis, (-36f * b) - helmLeftTap * 1.3f - _emoteLeftElbowFlexDeg, UnityEngine.Space.World);
                    if (_rightLowerArm != null) _rightLowerArm.Rotate(pitchAxis, (-36f * b) - helmRightTap * 1.3f - _emoteRightElbowFlexDeg, UnityEngine.Space.World);
                    if (_hips != null) _hips.position += Vector3.down * (0.34f * b);
                }
                return;
            }

            // 3. Wave 193: Grounded Fluid Biomechanical Stride, Turn Banking, Clavicle Follow-Through & Head Stabilization
            Vector3 forwardAxis = transform.forward;
            Vector3 upAxis = Vector3.up;
            if (!_hasAuthoredLocomotionClips && _locoBlend > 0.001f)
            {
                float s = Mathf.Sin(_walkCyclePhase);
                float c = Mathf.Cos(_walkCyclePhase);

                float climbGrade = Mathf.Max(0f, _stairGradeBlend);
                float descendGrade = Mathf.Max(0f, -_stairGradeBlend);
                float hipAmp = (Mathf.Lerp(23f, 37f, _sprintBlend) + climbGrade * 8f - descendGrade * 6f) * _locoBlend;
                float armAmp = (Mathf.Lerp(19f, 35f, _sprintBlend) + climbGrade * 7f) * _locoBlend;
                float stairTorsoPitch = (climbGrade * 10.5f - descendGrade * 6.0f) * _locoBlend;
                float spineLean = (Mathf.Lerp(3.2f, 8.8f, _sprintBlend) * _locoBlend) + _accelPitchDeg + stairTorsoPitch;

                // Pelvis yaw + lateral hip drop + weight shift onto stance leg
                if (_hips != null)
                {
                    _hips.Rotate(upAxis, _pelvisYawDeg, UnityEngine.Space.World);
                    _hips.Rotate(forwardAxis, _pelvisRollDeg + _turnBankDeg * 0.50f, UnityEngine.Space.World);
                    _hips.position += pitchAxis * (s * 0.022f * _locoBlend);
                }

                // Thigh stride: negative angle around +right swings a downward leg FORWARD (+Z) in Unity
                if (_leftUpperLeg != null) _leftUpperLeg.Rotate(pitchAxis, -s * hipAmp, UnityEngine.Space.World);
                if (_rightUpperLeg != null) _rightUpperLeg.Rotate(pitchAxis, s * hipAmp, UnityEngine.Space.World);

                // Knee flexion: peaks during forward swing + shock absorption on stance impact
                if (_leftLowerLeg != null) _leftLowerLeg.Rotate(pitchAxis, _leftKneeFlexDeg, UnityEngine.Space.World);
                if (_rightLowerLeg != null) _rightLowerLeg.Rotate(pitchAxis, _rightKneeFlexDeg, UnityEngine.Space.World);

                // Full heel-strike (dorsiflexion) -> flat-foot -> rear toe-off (plantarflexion) ankle roll
                if (_leftFoot != null) _leftFoot.Rotate(pitchAxis, _leftAnklePitchDeg, UnityEngine.Space.World);
                if (_rightFoot != null) _rightFoot.Rotate(pitchAxis, _rightAnklePitchDeg, UnityEngine.Space.World);

                // Forward torso lean + start/stop inertia + turn banking + opposing chest counter-twist
                if (_spine != null)
                {
                    _spine.Rotate(pitchAxis, spineLean * 0.60f, UnityEngine.Space.World);
                    _spine.Rotate(forwardAxis, _turnBankDeg * 0.35f, UnityEngine.Space.World);
                    _spine.Rotate(upAxis, _chestCounterTwistDeg * 0.45f, UnityEngine.Space.World);
                }
                if (_chest != null)
                {
                    _chest.Rotate(pitchAxis, spineLean * 0.40f, UnityEngine.Space.World);
                    _chest.Rotate(forwardAxis, _turnBankDeg * 0.25f, UnityEngine.Space.World);
                    _chest.Rotate(upAxis, _chestCounterTwistDeg * 0.55f, UnityEngine.Space.World);
                }

                // Clavicle/shoulder follow-through + subtle outward arm clearance + phase-lagged elbow pendulum
                float clavicleAmp = Mathf.Lerp(3.2f, 5.5f, _sprintBlend) * _locoBlend;
                if (_leftShoulder != null) _leftShoulder.Rotate(pitchAxis, s * clavicleAmp, UnityEngine.Space.World);
                if (_rightShoulder != null) _rightShoulder.Rotate(pitchAxis, -s * clavicleAmp, UnityEngine.Space.World);

                float armClearance = 3.0f * _locoBlend;
                if (_leftUpperArm != null)
                {
                    _leftUpperArm.Rotate(pitchAxis, s * armAmp, UnityEngine.Space.World);
                    _leftUpperArm.Rotate(forwardAxis, armClearance, UnityEngine.Space.World);
                }
                if (_rightUpperArm != null)
                {
                    _rightUpperArm.Rotate(pitchAxis, -s * armAmp, UnityEngine.Space.World);
                    _rightUpperArm.Rotate(forwardAxis, -armClearance, UnityEngine.Space.World);
                }
                if (_leftLowerArm != null) _leftLowerArm.Rotate(pitchAxis, -_leftElbowFlexDeg, UnityEngine.Space.World);
                if (_rightLowerArm != null) _rightLowerArm.Rotate(pitchAxis, -_rightElbowFlexDeg, UnityEngine.Space.World);

                // Neck & head counter-stabilize against torso twist and glance naturally into turns / target
                if (_neck != null)
                    _neck.Rotate(upAxis, _headStabilizeYawDeg * 0.45f, UnityEngine.Space.World);
                if (_head != null)
                {
                    _head.Rotate(upAxis, _headStabilizeYawDeg * 0.55f, UnityEngine.Space.World);
                    _head.Rotate(pitchAxis, -spineLean * 0.35f + _headLookPitchDeg, UnityEngine.Space.World);
                    _head.Rotate(forwardAxis, -_turnBankDeg * 0.35f, UnityEngine.Space.World);
                }
            }
            else if (!_hasAuthoredLocomotionClips && _locoBlend <= 0.001f)
            {
                // Subtle alive idle breathing, contrapposto fidgets & target attention look when standing still
                float breath = Mathf.Sin(_idleBreathPhase);
                if (_hips != null && Mathf.Abs(_idleFidgetHipRollDeg) > 0.1f)
                    _hips.Rotate(forwardAxis, _idleFidgetHipRollDeg, UnityEngine.Space.World);
                if (_chest != null)
                {
                    _chest.Rotate(pitchAxis, -breath * 1.0f, UnityEngine.Space.World);
                    if (Mathf.Abs(_idleFidgetHeadYawDeg) > 0.1f)
                        _chest.Rotate(upAxis, _idleFidgetHeadYawDeg * 0.20f, UnityEngine.Space.World);
                }
                if (_head != null)
                {
                    float combinedYaw = _headLookYawDeg + _idleFidgetHeadYawDeg;
                    float combinedPitch = _headLookPitchDeg + _idleFidgetHeadPitchDeg;
                    if (Mathf.Abs(combinedYaw) > 0.2f)
                        _head.Rotate(upAxis, combinedYaw, UnityEngine.Space.World);
                    if (Mathf.Abs(combinedPitch) > 0.2f)
                        _head.Rotate(pitchAxis, combinedPitch, UnityEngine.Space.World);
                }
                if (_idleFidgetBlend > 0.001f)
                {
                    if (_leftUpperArm != null && Mathf.Abs(_idleFidgetLeftArmPitchDeg) > 0.1f)
                        _leftUpperArm.Rotate(pitchAxis, _idleFidgetLeftArmPitchDeg, UnityEngine.Space.World);
                    if (_leftLowerArm != null && Mathf.Abs(_idleFidgetLeftElbowFlexDeg) > 0.1f)
                        _leftLowerArm.Rotate(pitchAxis, -_idleFidgetLeftElbowFlexDeg, UnityEngine.Space.World);
                }
            }

            // Wave 206: Layer landing/braking knee compression cushion on Humanoid rigs
            if (_landingRecoilBlend > 0.001f)
            {
                float r = _landingRecoilBlend;
                if (_hips != null) _hips.position += Vector3.down * (0.085f * r);
                if (_leftUpperLeg != null) _leftUpperLeg.Rotate(pitchAxis, -12f * r, UnityEngine.Space.World);
                if (_rightUpperLeg != null) _rightUpperLeg.Rotate(pitchAxis, -12f * r, UnityEngine.Space.World);
                if (_leftLowerLeg != null && _locoBlend <= 0.001f) _leftLowerLeg.Rotate(pitchAxis, 24f * r, UnityEngine.Space.World);
                if (_rightLowerLeg != null && _locoBlend <= 0.001f) _rightLowerLeg.Rotate(pitchAxis, 24f * r, UnityEngine.Space.World);
                if (_spine != null) _spine.Rotate(pitchAxis, 6.5f * r, UnityEngine.Space.World);
            }

            // Wave 198: Layer procedural upper-body expressive emotes over standing or walking Humanoid poses
            if (_emoteBlend > 0.001f)
            {
                if (_rightUpperArm != null)
                {
                    _rightUpperArm.Rotate(pitchAxis, _emoteRightArmPitchDeg, UnityEngine.Space.World);
                    if (Mathf.Abs(_emoteRightArmRollDeg) > 0.1f)
                        _rightUpperArm.Rotate(forwardAxis, _emoteRightArmRollDeg, UnityEngine.Space.World);
                }
                if (_rightLowerArm != null && Mathf.Abs(_emoteRightElbowFlexDeg) > 0.1f)
                    _rightLowerArm.Rotate(pitchAxis, -_emoteRightElbowFlexDeg, UnityEngine.Space.World);
                if (_leftUpperArm != null && Mathf.Abs(_emoteLeftArmPitchDeg) > 0.1f)
                    _leftUpperArm.Rotate(pitchAxis, _emoteLeftArmPitchDeg, UnityEngine.Space.World);
                if (_leftLowerArm != null && Mathf.Abs(_emoteLeftElbowFlexDeg) > 0.1f)
                    _leftLowerArm.Rotate(pitchAxis, -_emoteLeftElbowFlexDeg, UnityEngine.Space.World);
                if (_head != null)
                {
                    if (Mathf.Abs(_emoteHeadPitchDeg) > 0.1f)
                        _head.Rotate(pitchAxis, _emoteHeadPitchDeg, UnityEngine.Space.World);
                    if (Mathf.Abs(_emoteHeadRollDeg) > 0.1f)
                        _head.Rotate(forwardAxis, _emoteHeadRollDeg, UnityEngine.Space.World);
                }
            }

            // Plant lowest boot sole cleanly on the floor (`y = transform.position.y`) both at idle and during stride!
            if (_hips != null && _leftFoot != null && _rightFoot != null)
            {
                float lowestSoleY = Mathf.Min(_leftFoot.position.y, _rightFoot.position.y) - _idleAnkleHeight;
                float doubleFreqBob = _locoBlend > 0.01f
                    ? (Mathf.Lerp(0.014f, 0.028f, _sprintBlend) * Mathf.Abs(Mathf.Sin(_walkCyclePhase)) * _locoBlend)
                    : 0f;
                float deltaY = (transform.position.y + doubleFreqBob) - lowestSoleY;
                _hips.position += Vector3.up * Mathf.Clamp(deltaY, -0.35f, 0.35f);
            }
        }

        private void StraightenStandingLeg(Transform upperLeg, Transform lowerLeg, Transform foot, Vector3 pitchAxis)
        {
            Vector3 downDir = -transform.up;
            Vector3 targetThigh = Quaternion.AngleAxis(-1.6f, pitchAxis) * downDir;
            Vector3 targetShin = Quaternion.AngleAxis(1.6f, pitchAxis) * downDir;

            Vector3 curThigh = (lowerLeg.position - upperLeg.position).normalized;
            if (curThigh.sqrMagnitude > 0.001f)
                upperLeg.rotation = Quaternion.FromToRotation(curThigh, targetThigh) * upperLeg.rotation;

            Vector3 curShin = (foot.position - lowerLeg.position).normalized;
            if (curShin.sqrMagnitude > 0.001f)
                lowerLeg.rotation = Quaternion.FromToRotation(curShin, targetShin) * lowerLeg.rotation;
        }

        private bool TryGetLowestRenderedY(out float minY)
        {
            minY = float.MaxValue;
            if (_activeModel == null) return false;
            if (_cachedRenderers == null || _cachedRenderers.Length == 0)
                _cachedRenderers = _activeModel.GetComponentsInChildren<Renderer>(false);
            bool any = false;
            for (int i = 0; i < _cachedRenderers.Length; i++)
            {
                var r = _cachedRenderers[i];
                if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                Bounds b = r.bounds;
                if (b.size.sqrMagnitude < 0.0001f) continue;
                if (b.min.y < minY) minY = b.min.y;
                any = true;
            }
            return any;
        }

        private void ClearCurrent()
        {
            ReleaseOwnedCustomMaterials();
            _originalRendererMaterials.Clear();
            _appliedAvatarProfile = null;
            _appliedAvatarWireSpec = string.Empty;
            _animator = null;
            _hasHumanoidBones = false;
            _hasAuthoredLocomotionClips = false;
            _hasAuthoredSitClip = false;
            _sampledIdleAnkle = false;
            _cachedRenderers = null;
            _hips = _spine = _chest = _upperChest = _neck = _head = null;
            _leftShoulder = _rightShoulder = null;
            _leftUpperLeg = _rightUpperLeg = _leftLowerLeg = _rightLowerLeg = _leftFoot = _rightFoot = null;
            _leftUpperArm = _rightUpperArm = _leftLowerArm = _rightLowerArm = null;
            _hipsFallback = _torsoFallback = _headFallback = null;
            _leftLegFallback = _rightLegFallback = _leftKneeFallback = _rightKneeFallback = null;
            _leftArmFallback = _rightArmFallback = _leftElbowFallback = _rightElbowFallback = null;
            _activeModel = null;

            // Destroy ALL visual children (including any pre-existing scene FallbackSuitRig or CharacterModel),
            // preserving only NPC Billboard nameplates.
            for (int i = transform.childCount - 1; i >= 0; i--)
            {
                Transform child = transform.GetChild(i);
                if (child == null || child.name == "Billboard")
                    continue;

                if (Application.isPlaying)
                {
                    child.gameObject.SetActive(false);
                    Destroy(child.gameObject);
                }
                else
                {
                    DestroyImmediate(child.gameObject);
                }
            }
        }

        private void AttachPrefabOrFallback(
            GameObject prefab,
            RuntimeAnimatorController controller,
            Color suitColor,
            Color visorHdr,
            TacSimAvatarProfile profile = null,
            TacSimAssetCatalog catalog = null)
        {
            if (prefab != null)
            {
                _activeModel = Instantiate(prefab, transform);
                _activeModel.name = "CharacterModel";
                _activeModel.transform.localPosition = Vector3.zero;
                _activeModel.transform.localRotation = Quaternion.identity;
                _activeModel.transform.localScale = Vector3.one;

                // Strip any stray colliders on imported character prefabs so CharacterController stays clean
                foreach (var col in _activeModel.GetComponentsInChildren<Collider>(true))
                {
                    col.enabled = false;
                }

                if (profile != null)
                    ApplyModularAvatarProfile(_activeModel, profile, catalog);

                SanitizeCharacterMaterials(_activeModel, preserveExplicitHairChoice: profile != null);

                _animator = _activeModel.GetComponentInChildren<Animator>();
                if (_animator == null)
                    _animator = _activeModel.AddComponent<Animator>();

                if (controller != null)
                {
                    _animator.runtimeAnimatorController = controller;
                    DetectAuthoredMocapClips(controller);
                }
                _animator.applyRootMotion = false;
                _animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                CacheHumanoidBones();
                if (!_isVisible && _activeModel != null)
                    _activeModel.SetActive(false);
                return;
            }

            // Wave 193: Fully articulated 2-segment URP flight-suit mannequin (hips -> torso/head + knees + elbows)
            _activeModel = new GameObject("FallbackSuitRig");
            _activeModel.transform.SetParent(transform, false);
            if (!_isVisible)
                _activeModel.SetActive(false);

            Material suitMat = UrpMaterialFactory.GetOpaque($"Suit_{suitColor}", suitColor, 0.48f, 0.35f);
            Material darkMat = UrpMaterialFactory.GetOpaque("SuitJoints", new Color(0.12f, 0.14f, 0.17f), 0.3f, 0.5f);
            Material visorMat = UrpMaterialFactory.GetEmissive($"Visor_{visorHdr}", new Color(0.1f, 0.25f, 0.35f), visorHdr);

            _hipsFallback = new GameObject("HipsPivot").transform;
            _hipsFallback.SetParent(_activeModel.transform, false);
            _hipsFallbackRestPos = new Vector3(0f, 0.84f, 0f);
            _hipsFallback.localPosition = _hipsFallbackRestPos;
            CreatePart(_hipsFallback, "Pelvis", PrimitiveType.Cube, new Vector3(0f, 0.04f, 0f), new Vector3(0.34f, 0.14f, 0.22f), darkMat);

            _torsoFallback = new GameObject("TorsoPivot").transform;
            _torsoFallback.SetParent(_hipsFallback, false);
            _torsoFallback.localPosition = new Vector3(0f, 0.10f, 0f);
            CreatePart(_torsoFallback, "Torso", PrimitiveType.Capsule, new Vector3(0f, 0.22f, 0f), new Vector3(0.42f, 0.32f, 0.26f), suitMat);
            CreatePart(_torsoFallback, "Backpack", PrimitiveType.Cube, new Vector3(0f, 0.24f, -0.17f), new Vector3(0.28f, 0.34f, 0.12f), darkMat);

            _headFallback = new GameObject("HeadPivot").transform;
            _headFallback.SetParent(_torsoFallback, false);
            _headFallback.localPosition = new Vector3(0f, 0.58f, 0f);
            CreatePart(_headFallback, "Helmet", PrimitiveType.Sphere, new Vector3(0f, 0.12f, 0f), new Vector3(0.26f, 0.28f, 0.27f), suitMat);
            CreatePart(_headFallback, "Visor", PrimitiveType.Cube, new Vector3(0f, 0.13f, 0.11f), new Vector3(0.19f, 0.08f, 0.08f), visorMat);

            _leftLegFallback = CreateLimbPivot(_hipsFallback, "LeftLeg", new Vector3(-0.11f, -0.02f, 0f), new Vector3(0f, -0.20f, 0f), new Vector3(0.14f, 0.21f, 0.14f), darkMat);
            _leftKneeFallback = CreateLimbPivot(_leftLegFallback, "LeftKnee", new Vector3(0f, -0.41f, 0f), new Vector3(0f, -0.20f, 0f), new Vector3(0.12f, 0.21f, 0.13f), suitMat);
            CreatePart(_leftKneeFallback, "LeftBoot", PrimitiveType.Cube, new Vector3(0f, -0.39f, 0.04f), new Vector3(0.12f, 0.08f, 0.22f), darkMat);

            _rightLegFallback = CreateLimbPivot(_hipsFallback, "RightLeg", new Vector3(0.11f, -0.02f, 0f), new Vector3(0f, -0.20f, 0f), new Vector3(0.14f, 0.21f, 0.14f), darkMat);
            _rightKneeFallback = CreateLimbPivot(_rightLegFallback, "RightKnee", new Vector3(0f, -0.41f, 0f), new Vector3(0f, -0.20f, 0f), new Vector3(0.12f, 0.21f, 0.13f), suitMat);
            CreatePart(_rightKneeFallback, "RightBoot", PrimitiveType.Cube, new Vector3(0f, -0.39f, 0.04f), new Vector3(0.12f, 0.08f, 0.22f), darkMat);

            _leftArmFallback = CreateLimbPivot(_torsoFallback, "LeftArm", new Vector3(-0.26f, 0.44f, 0f), new Vector3(0f, -0.14f, 0f), new Vector3(0.11f, 0.15f, 0.11f), suitMat);
            _leftElbowFallback = CreateLimbPivot(_leftArmFallback, "LeftElbow", new Vector3(0f, -0.28f, 0f), new Vector3(0f, -0.14f, 0f), new Vector3(0.095f, 0.15f, 0.095f), darkMat);

            _rightArmFallback = CreateLimbPivot(_torsoFallback, "RightArm", new Vector3(0.26f, 0.44f, 0f), new Vector3(0f, -0.14f, 0f), new Vector3(0.11f, 0.15f, 0.11f), suitMat);
            _rightElbowFallback = CreateLimbPivot(_rightArmFallback, "RightElbow", new Vector3(0f, -0.28f, 0f), new Vector3(0f, -0.14f, 0f), new Vector3(0.095f, 0.15f, 0.095f), darkMat);

            // Stylized fallback hair cap (shown when Headgear is toggled off on the procedural rig)
            Material hairFallbackMat = UrpMaterialFactory.GetOpaque("FallbackHair", new Color(0.22f, 0.15f, 0.12f), 0.18f, 0.05f);
            CreatePart(_headFallback, "HairCrown", PrimitiveType.Sphere, new Vector3(0f, 0.18f, -0.02f), new Vector3(0.275f, 0.18f, 0.28f), hairFallbackMat);
            if (profile != null)
                ApplyFallbackAvatarAppearance(_activeModel, profile);
        }

        private void ApplyFallbackAvatarAppearance(GameObject root, TacSimAvatarProfile profile)
        {
            if (root == null || profile == null) return;
            Color suit = profile.GetSuitColor();
            Color accent = profile.GetAccentColor();
            Color hairCol = profile.GetHairRootColor();
            bool headgearOn = profile.HasGear(AvatarGearFlags.Headgear);
            bool visorOn = headgearOn && profile.HasGear(AvatarGearFlags.Visor);
            bool backpackOn = profile.HasGear(AvatarGearFlags.Backpack);

            var suitClone = new Material(UrpMaterialFactory.GetOpaque("CustomFallbackSuit", suit, 0.48f, 0.35f));
            if (suitClone.HasProperty("_BaseColor")) suitClone.SetColor("_BaseColor", suit);
            if (suitClone.HasProperty("_Color")) suitClone.SetColor("_Color", suit);
            Color headColor = headgearOn ? suit : profile.GetSkinColor();
            var headClone = new Material(UrpMaterialFactory.GetOpaque("CustomFallbackHead", headColor, headgearOn ? 0.45f : 0.22f, headgearOn ? 0.3f : 0.05f));
            if (headClone.HasProperty("_BaseColor")) headClone.SetColor("_BaseColor", headColor);
            if (headClone.HasProperty("_Color")) headClone.SetColor("_Color", headColor);
            var visorClone = new Material(UrpMaterialFactory.GetEmissive("CustomFallbackVisor", accent * 0.45f, accent * 1.8f));
            if (visorClone.HasProperty("_BaseColor")) visorClone.SetColor("_BaseColor", accent * 0.45f);
            if (visorClone.HasProperty("_Color")) visorClone.SetColor("_Color", accent * 0.45f);
            if (visorClone.HasProperty("_EmissionColor")) visorClone.SetColor("_EmissionColor", accent * 1.8f);
            var hairClone = new Material(UrpMaterialFactory.GetOpaque("CustomFallbackHair", hairCol, 0.2f, 0.05f));
            if (hairClone.HasProperty("_BaseColor")) hairClone.SetColor("_BaseColor", hairCol);
            if (hairClone.HasProperty("_Color")) hairClone.SetColor("_Color", hairCol);
            _ownedCustomMaterials.Add(suitClone);
            _ownedCustomMaterials.Add(headClone);
            _ownedCustomMaterials.Add(visorClone);
            _ownedCustomMaterials.Add(hairClone);

            foreach (var t in root.GetComponentsInChildren<Transform>(true))
            {
                if (t == null) continue;
                if (t.name == "Backpack")
                {
                    t.gameObject.SetActive(backpackOn);
                }
                else if (t.name == "Visor")
                {
                    t.gameObject.SetActive(visorOn || !headgearOn);
                    var mr = t.GetComponent<MeshRenderer>();
                    if (mr != null) mr.sharedMaterial = visorClone;
                    t.localScale = headgearOn ? new Vector3(0.19f, 0.08f, 0.08f) : new Vector3(0.14f, 0.035f, 0.05f);
                }
                else if (t.name == "Helmet")
                {
                    var mr = t.GetComponent<MeshRenderer>();
                    if (mr != null) mr.sharedMaterial = headClone;
                }
                else if (t.name == "HairCrown")
                {
                    t.gameObject.SetActive(!headgearOn);
                    var mr = t.GetComponent<MeshRenderer>();
                    if (mr != null) mr.sharedMaterial = hairClone;
                    float hairLen = 0.16f + (profile.Hair % 4) * 0.035f;
                    t.localScale = new Vector3(0.275f, hairLen, 0.28f + (profile.Hair >= 2 ? 0.04f : 0f));
                }
                else if (t.name == "Torso" || t.name == "LeftKnee_Mesh" || t.name == "RightKnee_Mesh" || t.name == "LeftArm_Mesh" || t.name == "RightArm_Mesh")
                {
                    var mr = t.GetComponent<MeshRenderer>();
                    if (mr != null) mr.sharedMaterial = suitClone;
                }
            }
        }

        private void ApplyModularAvatarProfile(GameObject root, TacSimAvatarProfile profile, TacSimAssetCatalog catalog)
        {
            if (root == null || profile == null) return;

            Transform[] allTransforms = root.GetComponentsInChildren<Transform>(true);
            bool hasModularHierarchy = false;
            for (int i = 0; i < allTransforms.Length; i++)
            {
                string n = allTransforms[i].name;
                if (n.IndexOf("HAIR_02", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("HAIR_LONG", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("_forHood", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("_for_mask", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("_helmet", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("HEAD_MINHO", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("SHIRT_V1", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    n.IndexOf("CELESTE_HAIR_02", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    hasModularHierarchy = true;
                    break;
                }
            }

            // Always suppress adult/lingerie submeshes if present on any prefab
            for (int i = 0; i < allTransforms.Length; i++)
            {
                string nu = allTransforms[i].name.ToUpperInvariant();
                if (nu.Contains("LINGERIE") || nu.Contains("NUDE") || nu.Contains("UNDERWEAR"))
                    allTransforms[i].gameObject.SetActive(false);
            }

            if (hasModularHierarchy)
            {
                switch (profile.Archetype)
                {
                    case PlayerAvatarPreset.StellarTrooperMale:
                        ApplyTrooperMaleMeshes(allTransforms, profile);
                        break;
                    case PlayerAvatarPreset.StellarTrooperFemale:
                        ApplyTrooperFemaleMeshes(allTransforms, profile);
                        break;
                    case PlayerAvatarPreset.CyberpunkStreetFighterMale:
                        ApplyCyberSfMeshes(allTransforms, profile, isMale: true);
                        break;
                    case PlayerAvatarPreset.CyberpunkStreetFighterFemale:
                        ApplyCyberSfMeshes(allTransforms, profile, isMale: false);
                        break;
                    case PlayerAvatarPreset.StellarGirlAstra:
                        ApplyAstraMeshes(allTransforms, profile);
                        break;
                    case PlayerAvatarPreset.StellarGirlCeleste:
                        ApplyCelesteMeshes(allTransforms, profile);
                        break;
                }
            }

            ApplyModularMaterialsAndColors(root, profile, catalog);
        }

        private static void ApplyTrooperMaleMeshes(Transform[] nodes, TacSimAvatarProfile p)
        {
            bool useMinho = p.Face >= 3;
            bool helmetOn = p.HasGear(AvatarGearFlags.Headgear);
            bool visorOn = helmetOn && p.HasGear(AvatarGearFlags.Visor);
            bool bagOn = p.HasGear(AvatarGearFlags.Backpack);
            int hairIdx = Mathf.Clamp(p.Hair, 0, 7);

            string targetHair;
            if (hairIdx == 0)
            {
                targetHair = "SK_TROOPER_M_HAIR_BUZZCUT";
            }
            else if (helmetOn)
            {
                // Vendor FBX omits underscore after M on 03 and 04 helmet variants
                targetHair = (hairIdx == 3 || hairIdx == 4)
                    ? $"SK_TROOPER_MHAIR_0{hairIdx}_helmet"
                    : $"SK_TROOPER_M_HAIR_0{hairIdx}_helmet";
            }
            else
            {
                targetHair = $"SK_TROOPER_M_HAIR_0{hairIdx}";
            }

            for (int i = 0; i < nodes.Length; i++)
            {
                var t = nodes[i];
                string n = t.name;
                if (n.Equals("HEAD_JOSE1", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(!useMinho);
                else if (n.Equals("HEAD_MINHO1", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(useMinho);
                else if (n.Equals("SK_TROOPER_M_BODY_FULL", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(false);
                else if (n.Equals("SK_TROOPER_M_BODY_PART", StringComparison.OrdinalIgnoreCase) ||
                         n.Equals("SK_TROOPER_M_SUIT", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(true);
                else if (n.Equals("SK_TROOPER_M_HELMET", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(helmetOn);
                else if (n.Equals("SK_TROOPER_M_HELMET_GLASS", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(visorOn);
                else if (n.Equals("SK_TROOPER_M_BAG", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(bagOn);
                else if (n.StartsWith("SK_TROOPER_M_HAIR", StringComparison.OrdinalIgnoreCase) ||
                         n.StartsWith("SK_TROOPER_MHAIR", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(n.Equals(targetHair, StringComparison.OrdinalIgnoreCase));
            }
        }

        private static void ApplyTrooperFemaleMeshes(Transform[] nodes, TacSimAvatarProfile p)
        {
            bool helmetOn = p.HasGear(AvatarGearFlags.Headgear);
            bool visorOn = helmetOn && p.HasGear(AvatarGearFlags.Visor);
            bool bagOn = p.HasGear(AvatarGearFlags.Backpack);
            bool earringsOn = p.HasGear(AvatarGearFlags.Accessories);
            int hairNum = Mathf.Clamp(p.Hair, 0, 2) + 1;
            string targetHair = helmetOn
                ? $"SK_TROOPER_F_HAIR_0{hairNum}_helmet"
                : $"SK_TROOPER_F_HAIR_0{hairNum}";
            bool showBangs = !helmetOn && p.ShowsBangs;

            for (int i = 0; i < nodes.Length; i++)
            {
                var t = nodes[i];
                string n = t.name;
                if (n.Equals("SK_TROOPER_F_BODY_FULL", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(false);
                else if (n.Equals("SK_TROOPER_F_BODY_PART", StringComparison.OrdinalIgnoreCase) ||
                         n.Equals("SK_TROOPER_F_SUIT", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(true);
                else if (n.Equals("SK_TROOPER_F_HELMET", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(helmetOn);
                else if (n.Equals("SK_TROOPER_F_HELMET_GLASS", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(visorOn);
                else if (n.Equals("SK_TROOPER_F_BAG", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(bagOn);
                else if (n.Equals("SK_TROOPER_F_EARRINGS", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(earringsOn);
                else if (n.Equals("SK_TROOPER_F_HAIR_03_BANGS", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(showBangs);
                else if (n.StartsWith("SK_TROOPER_F_HAIR_", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(n.Equals(targetHair, StringComparison.OrdinalIgnoreCase));
            }
        }

        private static void ApplyCyberSfMeshes(Transform[] nodes, TacSimAvatarProfile p, bool isMale)
        {
            string pfx = isMale ? "SK_CSF_M_" : "SK_CSF_F_";
            bool maskOn = p.HasGear(AvatarGearFlags.Headgear);
            bool visorOn = maskOn && p.HasGear(AvatarGearFlags.Visor);
            bool bagOn = p.HasGear(AvatarGearFlags.Backpack);
            bool jacketOn = p.HasGear(AvatarGearFlags.OuterLayer);
            bool accOn = p.HasGear(AvatarGearFlags.Accessories);
            int hairNum = Mathf.Clamp(p.Hair, 0, 2) + 1;

            string targetHair;
            if (!isMale && maskOn && (hairNum == 1 || hairNum == 2))
                targetHair = $"{pfx}HAIR_0{hairNum}_for_mask";
            else
                targetHair = $"{pfx}HAIR_0{hairNum}";

            string targetBangs = string.Empty;
            if (isMale && p.Bangs > 0)
                targetBangs = $"{pfx}HAIR_BANGS_0{Mathf.Clamp(p.Bangs, 1, 3)}";
            else if (!isMale && p.ShowsBangs)
                targetBangs = $"{pfx}HAIR_03_BANGS";

            for (int i = 0; i < nodes.Length; i++)
            {
                var t = nodes[i];
                string n = t.name;
                if (!n.StartsWith(pfx, StringComparison.OrdinalIgnoreCase))
                    continue;
                string suffix = n.Substring(pfx.Length).ToUpperInvariant();

                if (suffix == "BODY_FULL") t.gameObject.SetActive(false);
                else if (suffix == "BODY_PART_01" || suffix == "BODY_PART_08") t.gameObject.SetActive(true);
                else if (suffix == "BODY_PART_02" || suffix == "BODY_PART_05") t.gameObject.SetActive(!jacketOn);
                else if (suffix.StartsWith("BODY_PART_", StringComparison.Ordinal)) t.gameObject.SetActive(false);
                else if (suffix == "JACKET" || suffix == "COLLAR" || suffix == "SHIRT_UNDER_JACKET") t.gameObject.SetActive(jacketOn);
                else if (suffix == "SHIRT_V1") t.gameObject.SetActive(!jacketOn);
                else if (suffix == "SHIRT_V2") t.gameObject.SetActive(false);
                else if (suffix == "PANTS" || suffix == "SHOES" || suffix == "GREAVES" || suffix == "GLOVES") t.gameObject.SetActive(true);
                else if (suffix == "MASK" || suffix == "MASK_FRAME") t.gameObject.SetActive(maskOn);
                else if (suffix == "MASK_GLASS") t.gameObject.SetActive(visorOn);
                else if (suffix == "BACKPACK") t.gameObject.SetActive(bagOn);
                else if (suffix == "BELTS" || suffix == "BRACERS" || suffix == "EARRINGS") t.gameObject.SetActive(accOn);
                else if (suffix.StartsWith("HAIR_", StringComparison.Ordinal))
                {
                    bool match = n.Equals(targetHair, StringComparison.OrdinalIgnoreCase) ||
                                 (!string.IsNullOrEmpty(targetBangs) && n.Equals(targetBangs, StringComparison.OrdinalIgnoreCase));
                    t.gameObject.SetActive(match);
                }
            }
        }

        private static void ApplyAstraMeshes(Transform[] nodes, TacSimAvatarProfile p)
        {
            bool hoodOn = p.HasGear(AvatarGearFlags.Headgear);
            bool altOrnament = p.HasGear(AvatarGearFlags.Visor);
            bool scarfOn = p.HasGear(AvatarGearFlags.OuterLayer);
            bool accOn = p.HasGear(AvatarGearFlags.Accessories);
            bool bangsOn = p.Bangs > 0;

            string[] styles = { "SHORT", "MID", "LONG", "PONYTAIL" };
            string styleWord = styles[Mathf.Clamp(p.Hair, 0, styles.Length - 1)];
            string targetHair = hoodOn
                ? $"SK_STELLARGIRL_HAIR_{styleWord}_forHood"
                : $"SK_STELLARGIRL_HAIR_{styleWord}";
            string targetBangs = hoodOn
                ? "SK_STELLARGIRL_HAIR_BANGS_forHood"
                : "SK_STELLARGIRL_HAIR_BANGS";

            for (int i = 0; i < nodes.Length; i++)
            {
                var t = nodes[i];
                string n = t.name;
                if (n.Equals("SK_STELLARGIRL_HOOD", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(hoodOn);
                else if (n.Equals("SK_STELLARGIRL_SCARF", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(scarfOn);
                else if (n.Equals("SK_STELLARGIRL_HEAD_ACS_01", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(accOn && !hoodOn && !altOrnament);
                else if (n.Equals("SK_STELLARGIRL_HEAD_ACS_02", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(accOn && !hoodOn && altOrnament);
                else if (n.Equals("SK_STELLARGIRL_SUIT", StringComparison.OrdinalIgnoreCase) ||
                         n.Equals("SK_STELLARGIRL_SHOES", StringComparison.OrdinalIgnoreCase) ||
                         n.Equals("SK_STELLARGIRL_BODY_FULL", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(true);
                else if (n.StartsWith("SK_STELLARGIRL_HAIR_", StringComparison.OrdinalIgnoreCase))
                {
                    bool match = n.Equals(targetHair, StringComparison.OrdinalIgnoreCase) ||
                                 (bangsOn && n.Equals(targetBangs, StringComparison.OrdinalIgnoreCase));
                    t.gameObject.SetActive(match);
                }
            }
        }

        private static void ApplyCelesteMeshes(Transform[] nodes, TacSimAvatarProfile p)
        {
            bool clothOn = p.HasGear(AvatarGearFlags.OuterLayer);
            int hairNum = Mathf.Clamp(p.Hair, 0, 2) + 1;
            string targetHair = $"SK_CELESTE_HAIR_0{hairNum}";
            bool bangsOn = p.Bangs > 0;

            for (int i = 0; i < nodes.Length; i++)
            {
                var t = nodes[i];
                string n = t.name;
                if (n.Equals("SK_CELESTE_BODY_FULL", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(false);
                else if (n.Equals("SK_CELESTE_BODY_NECK", StringComparison.OrdinalIgnoreCase) ||
                         n.Equals("SK_CELESTE_SUIT", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(true);
                else if (n.Equals("SK_CELESTE_CLOTH", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(clothOn);
                else if (n.Equals("SK_CELESTE_HAIR_BANGS_01", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(bangsOn);
                else if (n.StartsWith("SK_CELESTE_HAIR_", StringComparison.OrdinalIgnoreCase))
                    t.gameObject.SetActive(n.Equals(targetHair, StringComparison.OrdinalIgnoreCase));
            }
        }

        private void ApplyModularMaterialsAndColors(GameObject root, TacSimAvatarProfile p, TacSimAssetCatalog catalog)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);
            Color hairRoot = p.GetHairRootColor();
            Color hairTip = p.GetHairTipColor();
            Color suitCol = p.GetSuitColor();
            Color trimCol = p.GetTrimColor();
            bool weathered = p.HasGear(AvatarGearFlags.Weathered);

            Material headMat = PickHeadMaterial(catalog, p, weathered);
            Material bodyMat = PickBodyMaterial(catalog, p);
            Material eyeMat = PickEyeMaterial(catalog, p);
            Material suitMat = PickSuitMaterial(catalog, p);
            Material clothMat = p.Archetype == PlayerAvatarPreset.StellarGirlCeleste
                ? PickIndexed(catalog?.celesteClothMaterials, 0)
                : null;
            // The hair materials of these two bodies differ in their color alone, and it is painted here.
            Material presetHairMat = p.Archetype == PlayerAvatarPreset.StellarGirlAstra
                ? PickIndexed(catalog?.astraHairMaterials, 0)
                : (p.Archetype == PlayerAvatarPreset.StellarGirlCeleste ? PickIndexed(catalog?.celesteHairMaterials, 0) : null);

            for (int i = 0; i < renderers.Length; i++)
            {
                var r = renderers[i];
                if (r == null) continue;
                r.enabled = true;
                string rn = r.name.ToUpperInvariant();

                if (rn.Contains("EYES"))
                {
                    if (eyeMat != null) ReplaceAllMaterialSlots(r, eyeMat);
                    continue;
                }
                if (rn.Contains("HAIR"))
                {
                    ApplyHairTintToRenderer(r, presetHairMat, hairRoot, hairTip, p.HairTip > 0);
                    continue;
                }
                if (rn.Contains("HEAD") && !rn.Contains("HEAD_ACS") && !rn.Contains("LASHES") && !rn.Contains("TEETH") && !rn.Contains("CARUNCLE"))
                {
                    if (headMat != null) ReplaceAllMaterialSlots(r, headMat);
                    continue;
                }
                if (rn.Contains("BODY"))
                {
                    if (bodyMat != null) ReplaceAllMaterialSlots(r, bodyMat);
                    continue;
                }
                if (rn.Contains("CELESTE_CLOTH"))
                {
                    if (clothMat != null)
                        ApplyOutfitMaterialToRenderer(r, clothMat, suitCol, trimCol, weathered);
                    continue;
                }

                bool isOutfitPart = rn.Contains("SUIT") || rn.Contains("HELMET") || rn.Contains("BAG") ||
                                    rn.Contains("JACKET") || rn.Contains("SHIRT") || rn.Contains("PANTS") ||
                                    rn.Contains("SHOES") || rn.Contains("MASK") || rn.Contains("COLLAR") ||
                                    rn.Contains("BELTS") || rn.Contains("BRACERS") || rn.Contains("GLOVES") ||
                                    rn.Contains("GREAVES") || rn.Contains("BACKPACK") || rn.Contains("HOOD") ||
                                    rn.Contains("SCARF") || rn.Contains("HEAD_ACS");
                if (isOutfitPart && !rn.Contains("GLASS"))
                {
                    Material targetMat = suitMat;
                    if (targetMat != null)
                        ApplyOutfitMaterialToRenderer(r, targetMat, suitCol, trimCol, weathered);
                }
            }
        }

        private Material[] CaptureOrGetOriginalSharedMaterials(Renderer r)
        {
            if (r == null) return null;
            if (_originalRendererMaterials.TryGetValue(r, out Material[] cached) && cached != null)
                return cached;
            Material[] live = r.sharedMaterials;
            if (live == null) return null;
            var copy = new Material[live.Length];
            Array.Copy(live, copy, live.Length);
            _originalRendererMaterials[r] = copy;
            return copy;
        }

        private void ApplyHairTintToRenderer(Renderer r, Material presetOverride, Color rootCol, Color tipCol, bool useOmbre)
        {
            // Review B-54: Always clone from the immutable original (or sanitized preset) material rather
            // than chaining clones of transient `_CustomHair` materials across edits.
            Material[] srcMats = CaptureOrGetOriginalSharedMaterials(r);
            if (srcMats == null || srcMats.Length == 0) return;
            var next = new Material[srcMats.Length];
            for (int i = 0; i < srcMats.Length; i++)
            {
                Material rawBase = presetOverride != null ? presetOverride : srcMats[i];
                if (rawBase == null) continue;
                Material baseMat = GetSanitizedMaterialOrSelf(rawBase);
                var clone = new Material(baseMat) { name = baseMat.name + "_CustomHair" };
                _ownedCustomMaterials.Add(clone);
                if (clone.HasProperty("_Root_Color"))
                {
                    // Hair that is white by itself has its color in the map, which would darken any other. Its shape is in _Alpha_Map.
                    Color own = clone.GetColor("_Root_Color");
                    if (own.r > 0.99f && own.g > 0.99f && own.b > 0.99f && clone.HasProperty("_Basecolor_Map"))
                        clone.SetTexture("_Basecolor_Map", null);
                    clone.SetColor("_Root_Color", rootCol);
                }
                if (clone.HasProperty("_Tip_Color")) clone.SetColor("_Tip_Color", useOmbre ? tipCol : rootCol);
                if (clone.HasProperty("_BaseColor")) clone.SetColor("_BaseColor", rootCol);
                if (clone.HasProperty("_Color")) clone.SetColor("_Color", rootCol);
                next[i] = clone;
            }
            r.sharedMaterials = next;
        }

        private void ApplyOutfitMaterialToRenderer(Renderer r, Material targetBase, Color suitCol, Color trimCol, bool weathered)
        {
            Material[] srcMats = CaptureOrGetOriginalSharedMaterials(r);
            int count = (srcMats != null && srcMats.Length > 0) ? srcMats.Length : 1;
            Material sanitizedBase = targetBase != null ? GetSanitizedMaterialOrSelf(targetBase) : null;
            Material assigned = sanitizedBase;
            if (sanitizedBase != null)
            {
                var clone = new Material(sanitizedBase) { name = sanitizedBase.name + "_CustomSuit" };
                _ownedCustomMaterials.Add(clone);
                // Ida Faber IDA_Clothes 9-zone MatID custom recoloring shader
                if (clone.HasProperty("_To_Texture_Color_1")) clone.SetColor("_To_Texture_Color_1", suitCol);
                if (clone.HasProperty("_To_Texture_Color_3")) clone.SetColor("_To_Texture_Color_3", Color.Lerp(suitCol, Color.white, 0.18f));
                if (clone.HasProperty("_To_Texture_Color_4")) clone.SetColor("_To_Texture_Color_4", Color.Lerp(suitCol, Color.black, 0.25f));
                if (clone.HasProperty("_To_Texture_Color_6")) clone.SetColor("_To_Texture_Color_6", trimCol);
                if (clone.HasProperty("_To_Texture_Color_7")) clone.SetColor("_To_Texture_Color_7", trimCol * 0.85f);
                // _Emission_Color stays black: no suit of the packs has a map of the parts that glow, so all of it would.
                if (!clone.HasProperty("_To_Texture_Color_1"))
                {
                    if (clone.HasProperty("_BaseColor")) clone.SetColor("_BaseColor", suitCol);
                    if (clone.HasProperty("_Color")) clone.SetColor("_Color", suitCol);
                }
                SetDirt(clone, weathered);
                assigned = clone;
            }

            var next = new Material[count];
            for (int i = 0; i < count; i++)
                next[i] = assigned;
            r.sharedMaterials = next;
        }

        private static void ReplaceAllMaterialSlots(Renderer r, Material mat)
        {
            Material[] cur = r.sharedMaterials;
            int count = (cur != null && cur.Length > 0) ? cur.Length : 1;
            var next = new Material[count];
            for (int i = 0; i < count; i++) next[i] = mat;
            r.sharedMaterials = next;
        }

        private static Material PickIndexed(List<Material> list, int index)
        {
            if (list == null || list.Count == 0) return null;
            return list[Mathf.Clamp(index, 0, list.Count - 1)];
        }

        private static Material PickHeadMaterial(TacSimAssetCatalog cat, TacSimAvatarProfile p, bool weathered)
        {
            if (cat == null) return null;
            switch (p.Archetype)
            {
                case PlayerAvatarPreset.StellarTrooperMale:
                case PlayerAvatarPreset.StellarTrooperFemale:
                {
                    int skinIdx = p.Face % 3;
                    return weathered
                        ? PickIndexed(cat.trooperHeadDirtyMaterials, skinIdx) ?? PickIndexed(cat.trooperHeadMaterials, skinIdx)
                        : PickIndexed(cat.trooperHeadMaterials, skinIdx);
                }
                case PlayerAvatarPreset.CyberpunkStreetFighterMale:
                    return PickIndexed(cat.cyberHeadMaleMaterials, p.Face);
                case PlayerAvatarPreset.CyberpunkStreetFighterFemale:
                    return PickIndexed(cat.cyberHeadFemaleMaterials, p.Face);
                case PlayerAvatarPreset.StellarGirlCeleste:
                    return PickIndexed(cat.celesteHeadMaterials, p.Face);
                default:
                    return null;
            }
        }

        private static Material PickBodyMaterial(TacSimAssetCatalog cat, TacSimAvatarProfile p)
        {
            if (cat == null) return null;
            switch (p.Archetype)
            {
                case PlayerAvatarPreset.StellarTrooperMale:
                case PlayerAvatarPreset.StellarTrooperFemale:
                    return PickIndexed(cat.trooperBodyMaterials, p.Face % 3);
                case PlayerAvatarPreset.StellarGirlAstra:
                    return PickIndexed(cat.astraBodyMaterials, p.Face);
                case PlayerAvatarPreset.StellarGirlCeleste:
                    return PickIndexed(cat.celesteBodyMaterials, p.Face);
                default:
                    return null;
            }
        }

        private static Material PickEyeMaterial(TacSimAssetCatalog cat, TacSimAvatarProfile p)
        {
            if (cat == null) return null;
            switch (p.Archetype)
            {
                case PlayerAvatarPreset.StellarTrooperMale:
                case PlayerAvatarPreset.StellarTrooperFemale:
                    return PickIndexed(cat.trooperEyeMaterials, p.Eyes);
                case PlayerAvatarPreset.CyberpunkStreetFighterMale:
                case PlayerAvatarPreset.CyberpunkStreetFighterFemale:
                    return PickIndexed(cat.cyberEyeMaterials, p.Eyes);
                case PlayerAvatarPreset.StellarGirlAstra:
                    return PickIndexed(cat.astraEyeMaterials, p.Eyes);
                case PlayerAvatarPreset.StellarGirlCeleste:
                    return PickIndexed(cat.celesteEyeMaterials, p.Eyes);
                default:
                    return null;
            }
        }

        /// <summary>
        /// The one material of the pack that takes a color: the custom one, or the white one. Each outfit is painted
        /// on it in its own color, so the suit here is the suit on the web and in the server's line about the look.
        /// </summary>
        /// <summary>Wears a suit out or cleans it. A build must hold the shader in both states, so it asks here too.</summary>
        public static void SetDirt(Material suit, bool weathered)
        {
            if (!suit.HasProperty("_ENABLE_DIRT")) return;
            suit.SetFloat("_ENABLE_DIRT", weathered ? 1f : 0f);
            if (weathered) suit.EnableKeyword("_ENABLE_DIRT");
            else suit.DisableKeyword("_ENABLE_DIRT");
        }

        private static Material PickSuitMaterial(TacSimAssetCatalog cat, TacSimAvatarProfile p)
        {
            if (cat == null) return null;
            switch (p.Archetype)
            {
                case PlayerAvatarPreset.StellarTrooperMale:
                case PlayerAvatarPreset.StellarTrooperFemale:
                    return PickIndexed(cat.trooperSuitMaterials, TacSimAvatarProfile.MaxOutfitIndex);
                case PlayerAvatarPreset.CyberpunkStreetFighterMale:
                case PlayerAvatarPreset.CyberpunkStreetFighterFemale:
                    return PickIndexed(cat.cyberClothesMaterials, TacSimAvatarProfile.MaxOutfitIndex);
                case PlayerAvatarPreset.StellarGirlAstra:
                    return PickIndexed(cat.astraCostumeMaterials, 0);
                case PlayerAvatarPreset.StellarGirlCeleste:
                    return PickIndexed(cat.celesteSuitMaterials, 0);
                default:
                    return null;
            }
        }

        private void DetectAuthoredMocapClips(RuntimeAnimatorController controller)
        {
            _hasAuthoredLocomotionClips = false;
            _hasAuthoredSitClip = false;
            if (controller == null) return;

            AnimationClip[] clips = controller.animationClips;
            if (clips == null) return;

            for (int i = 0; i < clips.Length; i++)
            {
                var c = clips[i];
                if (c == null || string.IsNullOrEmpty(c.name))
                    continue;
                if (c.name.StartsWith("TacSim_", StringComparison.OrdinalIgnoreCase))
                    continue;

                if (c.name.IndexOf("Walk", StringComparison.OrdinalIgnoreCase) >= 0)
                    _hasAuthoredLocomotionClips = true;
                if (c.name.IndexOf("Sit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    c.name.IndexOf("Seat", StringComparison.OrdinalIgnoreCase) >= 0)
                    _hasAuthoredSitClip = true;
            }
        }

        private void CacheHumanoidBones()
        {
            if (_animator == null || !_animator.isHuman)
            {
                _hasHumanoidBones = false;
                return;
            }

            _hips = _animator.GetBoneTransform(HumanBodyBones.Hips);
            _spine = _animator.GetBoneTransform(HumanBodyBones.Spine);
            _chest = _animator.GetBoneTransform(HumanBodyBones.Chest);
            _upperChest = _animator.GetBoneTransform(HumanBodyBones.UpperChest);
            _neck = _animator.GetBoneTransform(HumanBodyBones.Neck);
            _head = _animator.GetBoneTransform(HumanBodyBones.Head);
            _leftShoulder = _animator.GetBoneTransform(HumanBodyBones.LeftShoulder);
            _rightShoulder = _animator.GetBoneTransform(HumanBodyBones.RightShoulder);
            _leftUpperLeg = _animator.GetBoneTransform(HumanBodyBones.LeftUpperLeg);
            _rightUpperLeg = _animator.GetBoneTransform(HumanBodyBones.RightUpperLeg);
            _leftLowerLeg = _animator.GetBoneTransform(HumanBodyBones.LeftLowerLeg);
            _rightLowerLeg = _animator.GetBoneTransform(HumanBodyBones.RightLowerLeg);
            _leftFoot = _animator.GetBoneTransform(HumanBodyBones.LeftFoot);
            _rightFoot = _animator.GetBoneTransform(HumanBodyBones.RightFoot);
            _leftUpperArm = _animator.GetBoneTransform(HumanBodyBones.LeftUpperArm);
            _rightUpperArm = _animator.GetBoneTransform(HumanBodyBones.RightUpperArm);
            _leftLowerArm = _animator.GetBoneTransform(HumanBodyBones.LeftLowerArm);
            _rightLowerArm = _animator.GetBoneTransform(HumanBodyBones.RightLowerArm);

            _hasHumanoidBones = _hips != null && _leftUpperLeg != null && _rightUpperLeg != null;
        }

        private static void SanitizeCharacterMaterials(GameObject root, bool preserveExplicitHairChoice = false)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);

            // Detect if the character already has an active primary 3D hair mesh (e.g., SK_TROOPER_M_HAIR_07)
            bool hasPrimaryHairMesh = false;
            if (!preserveExplicitHairChoice)
            {
                foreach (var r in renderers)
                {
                    if (r == null || !r.enabled || !r.gameObject.activeInHierarchy) continue;
                    string rn = r.name.ToUpperInvariant();
                    if (rn.Contains("HAIR") && !rn.Contains("BUZZCUT") && !rn.Contains("HAIRHAT"))
                    {
                        hasPrimaryHairMesh = true;
                        break;
                    }
                }
            }

            foreach (var r in renderers)
            {
                if (r == null) continue;
                string rUpper = r.name.ToUpperInvariant();

                // Hide redundant buzzcut scalp cap when a full 3D hairstyle mesh is already active on the head
                if (!preserveExplicitHairChoice && hasPrimaryHairMesh && (rUpper.Contains("BUZZCUT") || rUpper.Contains("HAIRHAT")))
                {
                    r.enabled = false;
                    continue;
                }

                Material[] mats = r.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;

                bool changed = false;
                var cleaned = new List<Material>(mats.Length);

                for (int i = 0; i < mats.Length; i++)
                {
                    Material m = mats[i];
                    if (m == null)
                    {
                        // Null material slots in multi-pass prefabs render bright magenta in URP; strip them
                        changed = true;
                        continue;
                    }

                    Material repaired = GetSanitizedMaterialOrSelf(m);
                    if (repaired != m)
                        changed = true;
                    cleaned.Add(repaired);
                }

                if (cleaned.Count == 0)
                {
                    cleaned.Add(UrpMaterialFactory.GetOpaque("CharFallbackDark", new Color(0.10f, 0.10f, 0.11f), 0.25f, 0.1f));
                    changed = true;
                }

                if (changed)
                    r.sharedMaterials = cleaned.ToArray();
            }
        }

        private static Material GetSanitizedMaterialOrSelf(Material src)
        {
            if (src == null) return null;
            bool isTransientOwnedClone =
                src.name.EndsWith("_CustomHair", StringComparison.Ordinal) ||
                src.name.EndsWith("_CustomSuit", StringComparison.Ordinal);

            if (!isTransientOwnedClone && RepairedMaterialCache.TryGetValue(src, out Material cached) && cached != null)
                return cached;

            Shader sh = src.shader;
            string shName = sh != null ? sh.name : string.Empty;
            bool brokenShader = sh == null ||
                                !sh.isSupported ||
                                shName == "Hidden/InternalErrorShader" ||
                                shName == "Standard" ||
                                shName == "Standard (Specular setup)" ||
                                shName.StartsWith("Legacy Shaders/", StringComparison.Ordinal);

            if (brokenShader)
            {
                Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
                if (urpLit == null) return src;

                Texture mainTex = TryGetFirstTexture(src, "_BaseMap", "_Basecolor_Map", "_BaseColor_Map", "_BaseColorMap", "_MainTex");
                Color tint = src.HasProperty("_BaseColor") ? src.GetColor("_BaseColor")
                           : (src.HasProperty("_Color") ? src.GetColor("_Color") : new Color(0.12f, 0.11f, 0.11f));

                if (isTransientOwnedClone)
                {
                    src.shader = urpLit;
                    if (mainTex != null && src.HasProperty("_BaseMap")) src.SetTexture("_BaseMap", mainTex);
                    if (src.HasProperty("_BaseColor")) src.SetColor("_BaseColor", tint);
                    if (src.HasProperty("_Smoothness")) src.SetFloat("_Smoothness", 0.25f);
                    return src;
                }

                var fallback = new Material(urpLit) { name = src.name + "_URP" };
                if (mainTex != null && fallback.HasProperty("_BaseMap"))
                    fallback.SetTexture("_BaseMap", mainTex);
                if (fallback.HasProperty("_BaseColor"))
                    fallback.SetColor("_BaseColor", tint);
                if (fallback.HasProperty("_Smoothness"))
                    fallback.SetFloat("_Smoothness", 0.25f);

                RepairedMaterialCache[src] = fallback;
                return fallback;
            }

            // Repair Ida Faber hair/hairhat materials whose _Basecolor_Map points to Placeholder_01 or lacks _ALPHATEST_ON
            bool isHairMat = shName.IndexOf("Hair", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             src.name.IndexOf("HAIR", StringComparison.OrdinalIgnoreCase) >= 0;
            if (isHairMat && src.HasProperty("_Basecolor_Map"))
            {
                Texture bc = src.GetTexture("_Basecolor_Map");
                bool isPlaceholder = bc == null || bc.name.IndexOf("Placeholder", StringComparison.OrdinalIgnoreCase) >= 0;
                bool missingAlphaKeyword = !src.IsKeywordEnabled("_ALPHATEST_ON");

                if (isPlaceholder || missingAlphaKeyword)
                {
                    // Review B-54: Repair transient owned `_CustomHair` clones in place instead of cloning
                    // and leaking them into the static `RepairedMaterialCache` on every edit.
                    if (isTransientOwnedClone)
                    {
                        src.EnableKeyword("_ALPHATEST_ON");
                        if (src.HasProperty("_AlphaClip")) src.SetFloat("_AlphaClip", 1f);
                        if (src.HasProperty("_AlphaCutoffEnable")) src.SetFloat("_AlphaCutoffEnable", 1f);
                        return src;
                    }

                    var clone = new Material(src) { name = src.name + "_Fixed" };
                    clone.EnableKeyword("_ALPHATEST_ON");
                    if (clone.HasProperty("_AlphaClip")) clone.SetFloat("_AlphaClip", 1f);
                    if (clone.HasProperty("_AlphaCutoffEnable")) clone.SetFloat("_AlphaCutoffEnable", 1f);
                    if (isPlaceholder && clone.HasProperty("_Root_Color"))
                        clone.SetColor("_Root_Color", new Color(0.11f, 0.09f, 0.08f, 1f));

                    RepairedMaterialCache[src] = clone;
                    return clone;
                }
            }

            return src;
        }

        private static Texture TryGetFirstTexture(Material mat, params string[] propNames)
        {
            foreach (string p in propNames)
            {
                if (mat.HasProperty(p))
                {
                    Texture t = mat.GetTexture(p);
                    if (t != null && t.name.IndexOf("Placeholder", StringComparison.OrdinalIgnoreCase) < 0)
                        return t;
                }
            }
            return null;
        }

        private static Transform CreateLimbPivot(Transform parent, string name, Vector3 hipPos, Vector3 meshOffset, Vector3 scale, Material mat)
        {
            var pivot = new GameObject(name).transform;
            pivot.SetParent(parent, false);
            pivot.localPosition = hipPos;
            CreatePart(pivot, name + "_Mesh", PrimitiveType.Capsule, meshOffset, scale, mat);
            return pivot;
        }

        private static void CreatePart(Transform parent, string name, PrimitiveType type, Vector3 localPos, Vector3 localScale, Material mat)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.SetParent(parent, false);
            go.transform.localPosition = localPos;
            go.transform.localScale = localScale;
            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }
            var mr = go.GetComponent<MeshRenderer>();
            if (mr != null) mr.sharedMaterial = mat;
        }
    }
}
