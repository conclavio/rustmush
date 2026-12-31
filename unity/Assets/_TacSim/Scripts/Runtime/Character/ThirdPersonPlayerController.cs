using System;
using System.Collections.Generic;
using TacSim.World;
using UnityEngine;
using UnityEngine.EventSystems;

namespace TacSim.Character
{
    /// <summary>
    /// Smooth 3rd-person character locomotion controller (camera-relative WASD + Shift sprint + stairs
    /// + contextual [E] / click interaction) designed for Ceres Freeport and ship deck interiors.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public sealed class ThirdPersonPlayerController : MonoBehaviour
    {
        [Header("Movement")]
        public float walkSpeedMps = 4.6f;
        public float sprintSpeedMps = 7.8f;
        public float rotationSharpness = 14f;
        public float gravityMps2 = -16f;
        public float interactionRadiusM = 4.6f;
        public const float TerminalFallSpeedMps = -30f;
        public const float VoidRecoveryFloorY = -50f;

        public Transform CameraTransform { get; set; }
        public CharacterVisualSpawner VisualSpawner { get; set; }
        public bool InputSuspended { get; set; }
        public bool PhysicsSuspended { get; private set; }
        public bool AreVisualsHidden { get; private set; }
        public bool IsSeatedAtHelm { get; set; }
        public float VerticalVelocity => _verticalVelocity;
        public float CurrentPlanarSpeed => _currentPlanarSpeed;
        public float CurrentTurnRateDegPerSec => _smoothedTurnRateDegPerSec;
        public float CurrentForwardAccelMps2 => _smoothedForwardAccelMps2;
        public float CurrentVerticalSpeedMps => _smoothedVerticalSpeedMps;
        public float CurrentYawDeg => _currentYawDeg;

        public const float TargetClickMaxDistanceM = 28f;
        public const float TargetDoubleClickWindowSec = 0.45f;

        public WorldInteractable FocusedInteractable { get; private set; }
        /// <summary>Whom [F] talks to, or null: the person at the desk that [E] opens, or the one that [E] talks to as well.</summary>
        public WorldInteractable TalkPartner { get; private set; }
        /// <summary>Whether a person has a quest or the like for the player. Then they come before their desk.</summary>
        public Func<WorldInteractable, bool> HasSomethingForPlayer { get; set; }
        public WorldInteractable SelectedTarget { get; private set; }
        public WorldInteractable EffectiveTarget =>
            (SelectedTarget != null && SelectedTarget.isActiveAndEnabled) ? SelectedTarget : FocusedInteractable;

        /// <summary>Where the character walks by itself, as a flat direction. A movement key of the player ends it.</summary>
        public Vector3? AutoWalkDir { get; set; }
        public bool AutoWalkRuns { get; set; }
        public event Action OnAutoWalkTakenOver;

        public event Action<WorldInteractable> OnFocusedInteractableChanged;
        public event Action<WorldInteractable> OnSelectedTargetChanged;
        public event Action<WorldInteractable> OnTalkPressed;

        private CharacterController _cc;
        private float _verticalVelocity;
        private float _currentPlanarSpeed;
        private float _currentYawDeg;
        private float _smoothedTurnRateDegPerSec;
        private float _smoothedForwardAccelMps2;
        private float _smoothedVerticalSpeedMps;
        private Vector3 _lastPlanarDir = Vector3.forward;
        private Vector3 _savedWalkPosition;
        private Quaternion _savedWalkRotation = Quaternion.identity;
        private bool _hasSavedWalkPose;
        private Vector3 _lastGroundedPosition;
        private bool _hasLastGroundedPosition;
        private float _lastTargetClickTime = -10f;
        private readonly Collider[] _overlapBuffer = new Collider[64];
        private readonly List<WorldInteractable> _near = new List<WorldInteractable>();

        public void SelectTarget(WorldInteractable target)
        {
            if (target != null && !target.isActiveAndEnabled)
                target = null;
            if (SelectedTarget == target)
                return;
            SelectedTarget = target;
            OnSelectedTargetChanged?.Invoke(target);
        }

        public void ClearSelectedTarget()
        {
            SelectTarget(null);
        }

        /// <summary>
        /// Wave 198: Triggers an expressive upper-body emote (`Wave`, `Talk`, `Interact`, `Salute`)
        /// on the player's articulated avatar rig.
        /// </summary>
        public void TriggerEmote(CharacterEmoteKind kind, float durationSec = 2.0f)
        {
            VisualSpawner?.TriggerEmote(kind, durationSec);
        }

        /// <summary>
        /// WoW/EQ left-click semantics: single-click selects any avatar/NPC/console up to 28m
        /// into the Target Unit Frame + 3D ground ring; double-clicking an already-selected
        /// target within reach triggers interaction directly.
        /// </summary>
        public bool HandleLeftClickOnInteractable(WorldInteractable clicked, float nowUnscaledSec)
        {
            if (clicked == null || !clicked.isActiveAndEnabled)
            {
                ClearSelectedTarget();
                return false;
            }

            bool isSameTarget = SelectedTarget == clicked;
            bool isDoubleClick = isSameTarget && (nowUnscaledSec - _lastTargetClickTime) <= TargetDoubleClickWindowSec;
            _lastTargetClickTime = nowUnscaledSec;

            if (!isSameTarget)
                SelectTarget(clicked);

            float reach = Mathf.Max(8f, clicked.maxInteractDistance);
            if (isDoubleClick && Vector3.Distance(transform.position, clicked.transform.position) <= reach)
            {
                clicked.TriggerInteraction();
                return true;
            }
            return false;
        }

        private void Awake()
        {
            _cc = GetComponent<CharacterController>();
            _cc.height = 1.8f;
            _cc.radius = 0.34f;
            _cc.center = new Vector3(0f, 0.92f, 0f);
            _cc.stepOffset = 0.48f;
            _cc.slopeLimit = 52f;
        }

        public void TeleportTo(Vector3 worldPos, float yawDeg = 0f)
        {
            if (_cc == null) _cc = GetComponent<CharacterController>();
            Quaternion rot = Quaternion.Euler(0f, yawDeg, 0f);
            bool wasEnabled = _cc != null && _cc.enabled;
            if (_cc != null) _cc.enabled = false;
            transform.SetPositionAndRotation(worldPos, rot);
            _savedWalkPosition = worldPos;
            _savedWalkRotation = rot;
            _hasSavedWalkPose = true;
            _lastGroundedPosition = worldPos;
            _hasLastGroundedPosition = true;
            _verticalVelocity = 0f;
            _currentPlanarSpeed = 0f;
            _currentYawDeg = yawDeg;
            _smoothedTurnRateDegPerSec = 0f;
            _smoothedForwardAccelMps2 = 0f;
            _smoothedVerticalSpeedMps = 0f;
            if (_cc != null) _cc.enabled = wasEnabled && !PhysicsSuspended;
        }

        private void SetAvatarVisualsVisible(bool visible)
        {
            AreVisualsHidden = !visible;
            if (VisualSpawner != null)
                VisualSpawner.SetVisible(visible);
            var renderers = GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                if (renderers[i] != null)
                    renderers[i].enabled = visible;
            }
        }

        /// <summary>
        /// Suspends character physics &amp; gravity while the walking stage is inactive (e.g. Surface Rover or Simulator Arena)
        /// and restores the exact saved deck/station pose and zeroed velocity when returning.
        /// </summary>
        public void SetStagePhysicsSuspended(bool suspended)
        {
            if (PhysicsSuspended == suspended)
                return;

            if (_cc == null) _cc = GetComponent<CharacterController>();

            if (suspended)
            {
                _savedWalkPosition = transform.position;
                _savedWalkRotation = transform.rotation;
                _hasSavedWalkPose = true;
                _verticalVelocity = 0f;
                _currentPlanarSpeed = 0f;
                PhysicsSuspended = true;
                AutoWalkDir = null;
                if (_cc != null) _cc.enabled = false;
                SetAvatarVisualsVisible(false);
                if (FocusedInteractable != null)
                {
                    FocusedInteractable = null;
                    TalkPartner = null;
                    OnFocusedInteractableChanged?.Invoke(null);
                }
                if (SelectedTarget != null)
                {
                    SelectedTarget = null;
                    OnSelectedTargetChanged?.Invoke(null);
                }
            }
            else
            {
                if (_cc != null) _cc.enabled = false;
                if (_hasSavedWalkPose)
                    transform.SetPositionAndRotation(_savedWalkPosition, _savedWalkRotation);
                _verticalVelocity = 0f;
                _currentPlanarSpeed = 0f;
                PhysicsSuspended = false;
                SetAvatarVisualsVisible(true);
                if (_cc != null) _cc.enabled = true;
            }
        }

        private void Update()
        {
            SimulateStep(Time.deltaTime);
        }

        /// <summary>The way to go: where the player's keys say, or without one along the walk.</summary>
        internal Vector3 TakeWalkDir(Vector2 moveInput, Vector3 byKeys, ref bool sprinting)
        {
            if (!AutoWalkDir.HasValue) return byKeys;
            if (moveInput.sqrMagnitude > 0f)
            {
                AutoWalkDir = null;
                OnAutoWalkTakenOver?.Invoke();
                return byKeys;
            }
            sprinting |= AutoWalkRuns;
            return AutoWalkDir.Value;
        }

        public void SimulateStep(float dt)
        {
            if (PhysicsSuspended)
                return;
            if (SelectedTarget != null &&
                (!SelectedTarget.isActiveAndEnabled || Vector3.Distance(transform.position, SelectedTarget.transform.position) > 42f))
            {
                ClearSelectedTarget();
            }
            if (IsSeatedAtHelm)
            {
                if (VisualSpawner != null)
                    VisualSpawner.UpdateLocomotion(0f, false, true, dt);
                UpdateFocusedInteractable();
                if (!InputSuspended && Input.GetKeyDown(KeyCode.E) && FocusedInteractable != null)
                    FocusedInteractable.TriggerInteraction();
                return;
            }

            Vector2 moveInput = Vector2.zero;
            bool sprinting = false;

            if (!InputSuspended)
            {
                if (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow)) moveInput.y += 1f;
                if (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow)) moveInput.y -= 1f;
                if (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow)) moveInput.x += 1f;
                if (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow)) moveInput.x -= 1f;
                if (moveInput.sqrMagnitude > 1f) moveInput.Normalize();
                sprinting = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
            }

            Vector3 camForward = Vector3.forward;
            Vector3 camRight = Vector3.right;
            if (CameraTransform != null)
            {
                camForward = Vector3.ProjectOnPlane(CameraTransform.forward, Vector3.up).normalized;
                if (camForward.sqrMagnitude < 0.001f) camForward = Vector3.forward;
                camRight = Vector3.Cross(Vector3.up, camForward).normalized;
            }

            Vector3 desiredDir = TakeWalkDir(moveInput, camRight * moveInput.x + camForward * moveInput.y, ref sprinting);
            bool hasMoveInput = desiredDir.sqrMagnitude > 0.001f;
            float safeDt = Mathf.Max(0.0005f, dt);
            float prevSpeed = _currentPlanarSpeed;
            float targetSpeed = desiredDir.magnitude * (sprinting ? sprintSpeedMps : walkSpeedMps);
            float speedRate = targetSpeed >= _currentPlanarSpeed ? 22f : 28f;
            _currentPlanarSpeed = Mathf.MoveTowards(_currentPlanarSpeed, targetSpeed, speedRate * safeDt);
            float rawAccel = (_currentPlanarSpeed - prevSpeed) / safeDt;
            _smoothedForwardAccelMps2 = Mathf.Lerp(
                _smoothedForwardAccelMps2,
                Mathf.Clamp(rawAccel, -18f, 18f),
                1f - Mathf.Exp(-10f * safeDt));

            float rawTurnRate = 0f;
            if (hasMoveInput)
            {
                _lastPlanarDir = desiredDir.normalized;
                float targetYaw = Mathf.Atan2(_lastPlanarDir.x, _lastPlanarDir.z) * Mathf.Rad2Deg;
                float nextYaw = Mathf.LerpAngle(_currentYawDeg, targetYaw, 1f - Mathf.Exp(-rotationSharpness * safeDt));
                rawTurnRate = Mathf.DeltaAngle(_currentYawDeg, nextYaw) / safeDt;
                _currentYawDeg = nextYaw;
                transform.rotation = Quaternion.Euler(0f, _currentYawDeg, 0f);
            }
            else if (_currentPlanarSpeed < 0.05f)
            {
                _currentPlanarSpeed = 0f;
            }
            _smoothedTurnRateDegPerSec = Mathf.Lerp(
                _smoothedTurnRateDegPerSec,
                Mathf.Clamp(rawTurnRate, -320f, 320f),
                1f - Mathf.Exp(-12f * safeDt));

            if (_cc.isGrounded)
            {
                _lastGroundedPosition = transform.position;
                _hasLastGroundedPosition = true;
                if (_verticalVelocity < 0f)
                    _verticalVelocity = -2f;
            }
            else
            {
                _verticalVelocity = Mathf.Max(TerminalFallSpeedMps, _verticalVelocity + gravityMps2 * dt);
            }

            Vector3 posBeforeMove = transform.position;
            Vector3 moveDir = hasMoveInput ? desiredDir.normalized : _lastPlanarDir;
            Vector3 velocity = moveDir * _currentPlanarSpeed + Vector3.up * _verticalVelocity;
            if (_cc.enabled)
                _cc.Move(velocity * dt);

            // Recover cleanly if a player ever falls into void below station/ship geometry
            if (transform.position.y < VoidRecoveryFloorY)
            {
                Vector3 safePos = _hasLastGroundedPosition ? _lastGroundedPosition : (_hasSavedWalkPose ? _savedWalkPosition : Vector3.zero);
                bool ccWasEnabled = _cc.enabled;
                _cc.enabled = false;
                transform.position = safePos;
                _verticalVelocity = 0f;
                _currentPlanarSpeed = 0f;
                _cc.enabled = ccWasEnabled;
            }

            float animPlanarSpeed = _currentPlanarSpeed;
            float rawVerticalMps = 0f;
            if (dt > 1e-4f && _cc.enabled)
            {
                Vector3 deltaPos = transform.position - posBeforeMove;
                float actualPlanar = Vector3.ProjectOnPlane(deltaPos, Vector3.up).magnitude / dt;
                animPlanarSpeed = Mathf.Min(_currentPlanarSpeed, actualPlanar);
                if (animPlanarSpeed > 0.15f)
                    rawVerticalMps = Mathf.Clamp(deltaPos.y / dt, -4.5f, 4.5f);
            }
            _smoothedVerticalSpeedMps = Mathf.Lerp(
                _smoothedVerticalSpeedMps,
                rawVerticalMps,
                1f - Mathf.Exp(-10f * safeDt));

            float headLookYawDeg = 0f;
            float headLookPitchDeg = 0f;
            var lookTarget = EffectiveTarget;
            if (lookTarget != null)
            {
                Vector3 targetEyePos = lookTarget.transform.position + Vector3.up * 1.35f;
                Vector3 playerEyePos = transform.position + Vector3.up * 1.55f;
                Vector3 toTarget3D = targetEyePos - playerEyePos;
                Vector3 toTarget = new Vector3(toTarget3D.x, 0f, toTarget3D.z);
                if (toTarget.sqrMagnitude > 0.09f && toTarget.sqrMagnitude < 100f)
                {
                    float targetBearing = Mathf.Atan2(toTarget.x, toTarget.z) * Mathf.Rad2Deg;
                    float relYaw = Mathf.DeltaAngle(_currentYawDeg, targetBearing);
                    if (Mathf.Abs(relYaw) < 75f)
                    {
                        headLookYawDeg = Mathf.Clamp(relYaw * 0.45f, -26f, 26f);
                        float planarDist = toTarget.magnitude;
                        float pitchDeg = -Mathf.Atan2(toTarget3D.y, Mathf.Max(0.5f, planarDist)) * Mathf.Rad2Deg;
                        headLookPitchDeg = Mathf.Clamp(pitchDeg * 0.65f, -16f, 14f);
                    }
                }
            }

            if (VisualSpawner != null)
                VisualSpawner.UpdateLocomotion(
                    animPlanarSpeed,
                    sprinting && animPlanarSpeed > walkSpeedMps + 0.5f,
                    false,
                    dt,
                    _smoothedTurnRateDegPerSec,
                    _smoothedForwardAccelMps2,
                    headLookYawDeg,
                    _smoothedVerticalSpeedMps,
                    headLookPitchDeg);

            UpdateFocusedInteractable();

            if (!InputSuspended)
            {
                if (Input.GetKeyDown(KeyCode.E))
                {
                    PressUse();
                }
                else if (Input.GetKeyDown(KeyCode.F))
                {
                    PressTalk();
                }
                else if (Input.GetMouseButtonDown(0) && !IsPointerOverUi() && CameraTransform != null)
                {
                    var cam = CameraTransform.GetComponent<Camera>();
                    if (cam != null)
                    {
                        Ray ray = cam.ScreenPointToRay(Input.mousePosition);
                        if (Physics.Raycast(ray, out RaycastHit hit, TargetClickMaxDistanceM))
                        {
                            var interactable = hit.collider.GetComponentInParent<WorldInteractable>();
                            if (interactable != null)
                            {
                                HandleLeftClickOnInteractable(interactable, Time.unscaledTime);
                            }
                            else
                            {
                                ClearSelectedTarget();
                            }
                        }
                        else
                        {
                            ClearSelectedTarget();
                        }
                    }
                }
            }
        }

        internal void PressUse()
        {
            if (FocusedInteractable != null)
            {
                FocusedInteractable.TriggerInteraction();
            }
            else if (SelectedTarget != null &&
                     SelectedTarget.isActiveAndEnabled &&
                     Vector3.Distance(transform.position, SelectedTarget.transform.position) <= SelectedTarget.maxInteractDistance)
            {
                SelectedTarget.TriggerInteraction();
            }
        }

        /// <summary>The key F always opens the talk. E opens what the person has for the player first, such as a quest.</summary>
        internal void PressTalk()
        {
            if (TalkPartner != null) OnTalkPressed?.Invoke(TalkPartner);
        }

        /// <summary>The place that the reach to a thing is measured from, for a body that stands here.</summary>
        internal static Vector3 EyeAt(Vector3 feet) => feet + Vector3.up * 1.1f;

        private static bool IsPointerOverUi()
        {
            return EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
        }

        private void UpdateFocusedInteractable()
        {
            int count = Physics.OverlapSphereNonAlloc(EyeAt(transform.position), interactionRadiusM, _overlapBuffer);
            _near.Clear();
            for (int i = 0; i < count; i++)
            {
                var one = _overlapBuffer[i] != null ? _overlapBuffer[i].GetComponentInParent<WorldInteractable>() : null;
                if (one != null) _near.Add(one);
            }
            FocusAmong(_near);
        }

        internal void FocusAmong(IEnumerable<WorldInteractable> near)
        {
            Transform view = CameraTransform != null ? CameraTransform : transform;
            var (use, talk) = TacSimDeskTalk.Pick(near, IsSeatedAtHelm ? null : SelectedTarget, EyeAt(transform.position), view.position, view.forward,
                aims: CameraTransform != null && !IsSeatedAtHelm, HasSomethingForPlayer);
            if (use == FocusedInteractable && talk == TalkPartner) return;
            FocusedInteractable = use;
            TalkPartner = talk;
            OnFocusedInteractableChanged?.Invoke(use);
        }
    }
}
