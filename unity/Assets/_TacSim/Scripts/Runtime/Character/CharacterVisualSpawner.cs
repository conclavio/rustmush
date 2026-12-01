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
        Salute = 4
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

        public bool HasAuthoredLocomotionClips => _hasAuthoredLocomotionClips;
        public bool HasActiveVisual => _activeModel != null;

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

        public float CurrentStairGradeBlend => _stairGradeBlend;
        public int FootstepStrikeCount => _footstepStrikeCount;
        public string CurrentPostureLabel
        {
            get
            {
                if (_isSeated || _seatBlend > 0.45f) return "Seated";
                if (_locoBlend > 0.25f)
                {
                    if (_stairGradeBlend > 0.25f) return "Climbing";
                    if (_stairGradeBlend < -0.25f) return "Descending";
                    if (_sprintBlend > 0.45f) return "Sprinting";
                    return "Walking";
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
            ClearCurrent();
            GameObject prefab = catalog != null ? catalog.GetPlayerPrefab(preset) : null;
            Color suitColor = preset == PlayerAvatarPreset.StellarTrooperMale || preset == PlayerAvatarPreset.StellarTrooperFemale
                ? new Color(0.22f, 0.34f, 0.48f)
                : new Color(0.32f, 0.18f, 0.38f);
            Color visorColor = new Color(0.2f, 0.85f, 1.0f) * 1.8f;
            AttachPrefabOrFallback(prefab, catalog != null ? catalog.humanoidAnimator : null, suitColor, visorColor);
        }

        public void BuildNpcVisual(TacSimAssetCatalog catalog, string npcStableKey, bool isRemotePlayer = false, bool isMale = false)
        {
            ClearCurrent();
            GameObject prefab = null;
            if (catalog != null)
            {
                prefab = isRemotePlayer
                    ? catalog.GetPlayerPrefab(isMale ? PlayerAvatarPreset.CyberpunkStreetFighterMale : PlayerAvatarPreset.CyberpunkStreetFighterFemale)
                    : catalog.GetNpcPrefabForKey(npcStableKey, isMale);
            }

            uint h = 2166136261u;
            if (!string.IsNullOrEmpty(npcStableKey))
            {
                for (int i = 0; i < npcStableKey.Length; i++)
                    h = (h ^ npcStableKey[i]) * 16777619u;
            }
            float hue = (h % 360u) / 360f;
            Color suit = Color.HSVToRGB(hue, 0.38f, 0.52f);
            Color accent = isRemotePlayer ? new Color(0.3f, 1f, 0.55f) * 1.5f : new Color(1.0f, 0.72f, 0.25f) * 1.5f;
            AttachPrefabOrFallback(prefab, catalog != null ? catalog.humanoidAnimator : null, suit, accent);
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
            _emoteDuration = Mathf.Clamp(durationSec, 0.45f, 5.0f);
        }

        public void UpdateLocomotion(float planarSpeedMps, bool isSprinting, bool isSeated, float dt)
        {
            UpdateLocomotion(planarSpeedMps, isSprinting, isSeated, dt, 0f, 0f, 0f, 0f);
        }

        public void UpdateLocomotion(
            float planarSpeedMps,
            bool isSprinting,
            bool isSeated,
            float dt,
            float turnRateDegPerSec,
            float forwardAccelMps2,
            float targetHeadLookYawDeg = 0f,
            float verticalSpeedMps = 0f)
        {
            float safeDt = Mathf.Max(0.0005f, dt);
            _planarSpeed = planarSpeedMps;
            _isSprinting = isSprinting;
            _isSeated = isSeated;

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

            float damp = 1f - Mathf.Exp(-10f * safeDt);
            _turnBankDeg = Mathf.Lerp(_turnBankDeg, targetTurnBank, damp);
            _accelPitchDeg = Mathf.Lerp(_accelPitchDeg, targetAccelPitch, damp);
            _headLookYawDeg = Mathf.Lerp(_headLookYawDeg, combinedHeadLook, 1f - Mathf.Exp(-8f * safeDt));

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
            _leftKneeFlexDeg = Mathf.Max(0f, c) * kneeSwingAmp + Mathf.Max(0f, -s) * stanceCushion + (2f * b) + stairBaseBend;
            _rightKneeFlexDeg = Mathf.Max(0f, -c) * kneeSwingAmp + Mathf.Max(0f, s) * stanceCushion + (2f * b) + stairBaseBend;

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

            // Double-frequency vertical pelvis bob + lateral stance weight shift
            float verticalBob = (-Mathf.Abs(c) * Mathf.Lerp(0.026f, 0.044f, _sprintBlend) +
                                 Mathf.Lerp(0.012f, 0.022f, _sprintBlend)) * _locoBlend
                                + (breath * 0.006f * (1f - _locoBlend));
            float lateralShift = (s * 0.022f * _locoBlend) + (idleSway * 0.008f);

            if (_hipsFallback != null)
            {
                _hipsFallback.localPosition = _hipsFallbackRestPos + new Vector3(lateralShift, verticalBob, 0f);
                _hipsFallback.localRotation = Quaternion.Euler(0f, _pelvisYawDeg, _pelvisRollDeg + _turnBankDeg * 0.55f);
            }
            if (_torsoFallback != null)
            {
                float breathPitch = -breath * 1.1f * (1f - _locoBlend);
                _torsoFallback.localRotation = Quaternion.Euler(
                    spineLean + breathPitch,
                    _chestCounterTwistDeg,
                    _turnBankDeg * 0.45f + idleSway * 1.1f);
            }
            if (_headFallback != null)
            {
                _headFallback.localRotation = Quaternion.Euler(
                    -spineLean * 0.35f + breath * 0.5f * (1f - _locoBlend) + _emoteHeadPitchDeg,
                    _headStabilizeYawDeg,
                    -_turnBankDeg * 0.35f + _emoteHeadRollDeg);
            }

            _leftLegFallback.localRotation = Quaternion.Euler(-s * hipAmp, 0f, 0f);
            _rightLegFallback.localRotation = Quaternion.Euler(s * hipAmp, 0f, 0f);
            if (_leftKneeFallback != null) _leftKneeFallback.localRotation = Quaternion.Euler(_leftKneeFlexDeg, 0f, 0f);
            if (_rightKneeFallback != null) _rightKneeFallback.localRotation = Quaternion.Euler(_rightKneeFlexDeg, 0f, 0f);

            float armOut = 3.5f + 2.5f * _locoBlend;
            float eKeep = 1f - _emoteBlend * 0.85f;
            if (_leftArmFallback != null) _leftArmFallback.localRotation = Quaternion.Euler(s * armAmp * eKeep + _emoteLeftArmPitchDeg, 0f, armOut);
            if (_rightArmFallback != null) _rightArmFallback.localRotation = Quaternion.Euler(-s * armAmp * eKeep + _emoteRightArmPitchDeg, 0f, -armOut + _emoteRightArmRollDeg);
            if (_leftElbowFallback != null) _leftElbowFallback.localRotation = Quaternion.Euler(-_leftElbowFlexDeg * eKeep - (4f * (1f - _locoBlend)) - _emoteLeftElbowFlexDeg, 0f, 0f);
            if (_rightElbowFallback != null) _rightElbowFallback.localRotation = Quaternion.Euler(-_rightElbowFlexDeg * eKeep - (4f * (1f - _locoBlend)) - _emoteRightElbowFlexDeg, 0f, 0f);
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
                    _head.Rotate(pitchAxis, -spineLean * 0.35f, UnityEngine.Space.World);
                    _head.Rotate(forwardAxis, -_turnBankDeg * 0.35f, UnityEngine.Space.World);
                }
            }
            else if (!_hasAuthoredLocomotionClips && _locoBlend <= 0.001f)
            {
                // Subtle alive idle breathing & target glance even when standing still
                float breath = Mathf.Sin(_idleBreathPhase);
                if (_chest != null)
                    _chest.Rotate(pitchAxis, -breath * 1.0f, UnityEngine.Space.World);
                if (_head != null && Mathf.Abs(_headLookYawDeg) > 0.2f)
                    _head.Rotate(upAxis, _headLookYawDeg, UnityEngine.Space.World);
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

        private void AttachPrefabOrFallback(GameObject prefab, RuntimeAnimatorController controller, Color suitColor, Color visorHdr)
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

                SanitizeCharacterMaterials(_activeModel);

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

        private static void SanitizeCharacterMaterials(GameObject root)
        {
            Renderer[] renderers = root.GetComponentsInChildren<Renderer>(true);

            // Detect if the character already has an active primary 3D hair mesh (e.g., SK_TROOPER_M_HAIR_07)
            bool hasPrimaryHairMesh = false;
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

            foreach (var r in renderers)
            {
                if (r == null) continue;
                string rUpper = r.name.ToUpperInvariant();

                // Hide redundant buzzcut scalp cap when a full 3D hairstyle mesh is already active on the head
                if (hasPrimaryHairMesh && (rUpper.Contains("BUZZCUT") || rUpper.Contains("HAIRHAT")))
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
            if (RepairedMaterialCache.TryGetValue(src, out Material cached) && cached != null)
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
