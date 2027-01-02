using UnityEngine;
using UnityEngine.EventSystems;

namespace TacSim.Character
{
    public enum CameraRigMode
    {
        ThirdPersonWalk = 0,
        ShipBridgeHolo = 1,
        OrbitalExterior = 2,
        BowDockingCollar = 3,
        GroundVehicleChase = 4,
        GroundVehicleCupola = 5,
        OrbitalTacticalHigh = 6,
        GroundVehicleOverhead = 7
    }

    /// <summary>
    /// Unified 8-mode camera rig:
    /// 1) Wall-avoiding 3rd-person over-shoulder orbit camera (stations, OOC Sim Centre &amp; ship compartments)
    /// 2) Bridge Holo-Tank tactical overview
    /// 3) 3D Orbital Exterior chase camera around the hull in space
    /// 4) 60 Hz 6-DOF Bow Docking Collar alignment camera
    /// 5) 3D Ground Vehicle Chase camera (Surface Prospector Rovers &amp; Red vs Blue Arena Tanks/Mechs)
    /// 6) Commander Cupola / Cockpit visor view
    /// 7) High Orbital Tactical overview
    /// 8) 2.5D Ground Vehicle Overhead tactical battlefield view + decaying combat impulse camera shake
    /// </summary>
    /// <remarks>It moves the camera before any other `LateUpdate`: the HUD puts the names over people where the camera sees them.</remarks>
    [DefaultExecutionOrder(-50)]
    public sealed class TacSimCameraRig : MonoBehaviour
    {
        public Camera ControlledCamera;
        public Transform WalkFollowTarget;
        public Transform BridgeViewAnchor;
        public Transform BridgeHoloPivot;
        public Transform OrbitalShipTarget;
        public Transform BowDockingAnchor;
        public Transform GroundVehicleTarget;
        public Transform GroundCupolaAnchor;

        public const string PrefCamSensPct = "TacSim.CamSensPct";
        public const string PrefCamZoomPct = "TacSim.CamZoomPct";
        public const string PrefCamInvertY = "TacSim.CamInvertY";
        public const string PrefCamFovDeg = "TacSim.CamFovDeg";
        public const string PrefCamShakePct = "TacSim.CamShakePct";
        public const string PrefOrbitalAutoPan = "TacSim.OrbitalAutoPan";

        [Header("3rd Person Orbit")]
        public Vector3 shoulderOffset = new Vector3(0.42f, 1.58f, 0f);
        public float walkDistance = 3.6f;
        public float minWalkDistance = 1.6f;
        public float maxWalkDistance = 6.5f;
        public float bridgeHoloDistance = 2.55f;
        public float minBridgeHoloDistance = 0.65f;
        public float maxBridgeHoloDistance = 4.10f;
        public float orbitalDistance = 26f;
        public float orbitalTacticalDistance = 138f;
        public float vehicleDistance = 18f;
        public float vehicleOverheadDistance = 96f;
        public float mouseSensitivity = 2.8f;

        public int OrbitSensitivityPct { get; private set; } = 100;
        public int ZoomSpeedPct { get; private set; } = 100;
        public bool InvertY { get; private set; }
        public int FieldOfViewDeg { get; private set; } = 62;
        public int CameraShakeScalePct { get; private set; } = 100;
        public CameraRigMode Mode { get; private set; } = CameraRigMode.ThirdPersonWalk;
        public bool OrbitInputEnabled { get; set; } = true;
        public bool AmbientOrbitalDriftEnabled { get; set; }
        public bool AllowOrbitalAutoPan { get; private set; }
        public float AmbientOrbitalDriftDegPerSec { get; set; } = 2.4f;
        public Vector3 CurrentShakeOffset { get; private set; }
        public bool IsCameraShakeActive => _shakeRemainingSec > 0f && _shakeIntensity > 0.0001f;
        public int ArenaOpticsZoomLevel { get; private set; }
        public bool SupportsArenaOptics => Mode == CameraRigMode.GroundVehicleChase || Mode == CameraRigMode.GroundVehicleCupola;
        public bool IsArenaOpticsZoomed => ArenaOpticsZoomLevel > 0 && SupportsArenaOptics;
        public float ArenaOpticsMagnification => ArenaOpticsZoomLevel == 2 ? 4.0f : (ArenaOpticsZoomLevel == 1 ? 2.5f : 1.0f);
        public float TargetOpticsFov => ComputeTargetFov();
        public float BridgeHoloZoomFactor => Mathf.Clamp(maxBridgeHoloDistance / Mathf.Max(0.45f, bridgeHoloDistance), 1.0f, 6.5f);

        public float StepBridgeHoloZoom(int direction)
        {
            if (direction == 0) return BridgeHoloZoomFactor;
            float step = 0.55f * (ZoomSpeedPct / 100f);
            bridgeHoloDistance = Mathf.Clamp(
                bridgeHoloDistance - Mathf.Sign(direction) * step,
                minBridgeHoloDistance,
                maxBridgeHoloDistance);
            return BridgeHoloZoomFactor;
        }

        /// <summary>
        /// Wave 210: Cycles the Bridge Holo-Tank magnification through 3 quick-zoom presets
        /// (1.6x overview -> 2.8x close-up -> 4.8x tactical inspection -> wrap to 1.6x) on `[Z]`.
        /// </summary>
        public float CycleBridgeHoloZoomPreset()
        {
            if (bridgeHoloDistance > 1.95f)
                bridgeHoloDistance = 1.45f;
            else if (bridgeHoloDistance > 1.05f)
                bridgeHoloDistance = 0.85f;
            else
                bridgeHoloDistance = 2.55f;
            bridgeHoloDistance = Mathf.Clamp(bridgeHoloDistance, minBridgeHoloDistance, maxBridgeHoloDistance);
            return BridgeHoloZoomFactor;
        }

        private static readonly KeyCode[] BridgeViewKeys =
        {
            KeyCode.Equals, KeyCode.Minus, KeyCode.KeypadMinus, KeyCode.Comma, KeyCode.A, KeyCode.Period, KeyCode.D
        };
        public float BridgeHoloYawDeg => _bridgeHoloYawDeg;

        /// <summary>A key of the bridge that turns or zooms the holo-tank, as on the other two clients
        /// (`bridge_keys.json`). The pilot sits, so A and D walk nowhere.</summary>
        public void PressBridgeViewKey(KeyCode key)
        {
            switch (key)
            {
                case KeyCode.Equals: StepBridgeHoloZoom(+1); break;
                case KeyCode.Minus:
                case KeyCode.KeypadMinus: StepBridgeHoloZoom(-1); break;
                case KeyCode.Comma:
                case KeyCode.A: _bridgeHoloYawDeg -= 15f; break;
                case KeyCode.Period:
                case KeyCode.D: _bridgeHoloYawDeg += 15f; break;
            }
        }

        public void ResetBridgeHoloView()
        {
            bridgeHoloDistance = 2.55f;
            _bridgeHoloYawDeg = -34f;
            _bridgeHoloPitchDeg = 28f;
        }

        private bool _walksByItself;
        private bool _turnedOnWalk;
        /// <summary>The character walks by itself, and the view turns behind it until the player turns the view.</summary>
        public bool WalksByItself
        {
            get => _walksByItself;
            set
            {
                if (value && !_walksByItself) _turnedOnWalk = false;
                _walksByItself = value;
            }
        }

        private float _yawDeg = 0f;
        private float _pitchDeg = 16f;
        private float _bridgeHoloYawDeg = -34f;
        private float _bridgeHoloPitchDeg = 28f;
        private float _orbitalYawDeg; // 0 is behind the ship, and looks forward
        private float _orbitalPitchDeg = 20f;
        private const float LookBackHoldSec = 5.5f;
        private const float LookBackSwingSec = 3f;
        private float _lookBackLeftSec;
        private float _tacticalYawDeg = 32f;
        private float _tacticalPitchDeg = 52f;
        private float _vehicleYawOffsetDeg = 0f;
        private float _vehiclePitchDeg = 22f;
        private float _vehicleOverheadYawDeg = 0f;
        private float _vehicleOverheadPitchDeg = 56f;
        private float _shakeIntensity;
        private float _shakeDurationSec;
        private float _shakeRemainingSec;
        private float _shakePhase;
        /// <summary>
        /// A card covers the foot of the screen, where the rig stands. The view of a rig aims lower then and stands farther off, so that the rig is seen over
        /// the card. It comes and goes smoothly, and waits while the player turns the view.
        /// </summary>
        public bool AimLower { get; set; }
        /// <summary>How much lower it aims, in parts of how far it stands from the rig, and how much farther off that is.</summary>
        private const float LowerBy = 0.09f, FartherBy = 0.2f;
        private float _lower;

        private void StepAim(float dt)
        {
            if (!_rmbOrbitDragging) _lower = Mathf.Lerp(_lower, AimLower ? 1f : 0f, 1f - Mathf.Exp(-6f * dt));
        }

        /// <summary>Where a view from there at this place looks, so far under it on the screen.</summary>
        private Vector3 Under(Vector3 pivot, Quaternion view, float distance) => pivot - view * Vector3.up * (distance * LowerBy * _lower);

        private Vector3 _smoothedPivot;
        private bool _pivotInitialized;
        private bool _rmbOrbitDragging;

        public void SetCameraShakeScalePct(int pct, bool savePrefs = true)
        {
            CameraShakeScalePct = Mathf.Clamp(pct, 0, 100);
            if (CameraShakeScalePct <= 0)
            {
                _shakeIntensity = 0f;
                _shakeDurationSec = 0f;
                _shakeRemainingSec = 0f;
                CurrentShakeOffset = Vector3.zero;
            }
            if (savePrefs && Application.isPlaying)
            {
                PlayerPrefs.SetInt(PrefCamShakePct, CameraShakeScalePct);
                PlayerPrefs.Save();
            }
        }

        public void TriggerCameraShake(float intensity, float durationSec = 0.28f)
        {
            if (CameraShakeScalePct <= 0)
                return;
            float scaledIntensity = intensity * (CameraShakeScalePct / 100f);
            float clampedIntensity = Mathf.Clamp(scaledIntensity, 0.01f, 3.5f);
            float clampedDur = Mathf.Clamp(durationSec, 0.04f, 1.5f);
            _shakeIntensity = Mathf.Max(_shakeIntensity, clampedIntensity);
            _shakeDurationSec = Mathf.Max(_shakeDurationSec, clampedDur);
            _shakeRemainingSec = Mathf.Max(_shakeRemainingSec, clampedDur);
        }

        public void StepCameraShake(float dt)
        {
            if (_shakeRemainingSec <= 0f || _shakeDurationSec <= 0f || _shakeIntensity <= 0.0001f)
            {
                _shakeRemainingSec = 0f;
                _shakeDurationSec = 0f;
                _shakeIntensity = 0f;
                _shakePhase = 0f;
                CurrentShakeOffset = Vector3.zero;
                return;
            }

            float step = Mathf.Max(0f, dt);
            _shakeRemainingSec = Mathf.Max(0f, _shakeRemainingSec - step);
            if (_shakeRemainingSec <= 0f)
            {
                _shakeDurationSec = 0f;
                _shakeIntensity = 0f;
                _shakePhase = 0f;
                CurrentShakeOffset = Vector3.zero;
                return;
            }

            _shakePhase += step * 48f + 0.37f;
            float ratio = _shakeRemainingSec / Mathf.Max(0.0001f, _shakeDurationSec);
            float amp = _shakeIntensity * ratio * ratio;
            CurrentShakeOffset = new Vector3(
                Mathf.Sin(_shakePhase) * amp,
                Mathf.Cos(_shakePhase * 1.73f) * amp * 0.72f,
                Mathf.Sin(_shakePhase * 2.41f) * amp * 0.45f);
        }

        private bool UpdateRmbOrbitDragState(bool overUi)
        {
            if (!OrbitInputEnabled)
            {
                _rmbOrbitDragging = false;
                return false;
            }
            if (Input.GetMouseButtonDown(1))
                _rmbOrbitDragging = !overUi;
            if (!Input.GetMouseButton(1))
                _rmbOrbitDragging = false;
            return _rmbOrbitDragging;
        }

        private void Awake()
        {
            if (ControlledCamera == null)
                ControlledCamera = GetComponentInChildren<Camera>();
            LoadCameraPreferences();
        }

        public void LoadCameraPreferences()
        {
            int sens = Application.isPlaying ? PlayerPrefs.GetInt(PrefCamSensPct, 100) : 100;
            int zoom = Application.isPlaying ? PlayerPrefs.GetInt(PrefCamZoomPct, 100) : 100;
            bool invY = Application.isPlaying && PlayerPrefs.GetInt(PrefCamInvertY, 0) == 1;
            int fov = Application.isPlaying ? PlayerPrefs.GetInt(PrefCamFovDeg, 62) : 62;
            int shake = Application.isPlaying ? PlayerPrefs.GetInt(PrefCamShakePct, 100) : 100;
            bool allowAutoPan = Application.isPlaying && PlayerPrefs.GetInt(PrefOrbitalAutoPan, 0) != 0;
            ApplyCameraPreferences(sens, zoom, invY, fov, savePrefs: false);
            SetCameraShakeScalePct(shake, savePrefs: false);
            SetAllowOrbitalAutoPan(allowAutoPan, savePrefs: false);
        }

        public void SetAllowOrbitalAutoPan(bool allow, bool savePrefs = true)
        {
            AllowOrbitalAutoPan = allow;
            if (savePrefs && Application.isPlaying)
            {
                PlayerPrefs.SetInt(PrefOrbitalAutoPan, allow ? 1 : 0);
                PlayerPrefs.Save();
            }
        }

        private float ComputeTargetFov()
        {
            if (Mode == CameraRigMode.BowDockingCollar)
                return 66f;
            if (SupportsArenaOptics)
            {
                if (ArenaOpticsZoomLevel == 2)
                    return Mathf.Clamp(FieldOfViewDeg / 3.4f, 15f, 30f);
                if (ArenaOpticsZoomLevel == 1)
                    return Mathf.Clamp(FieldOfViewDeg / 2.15f, 22f, 44f);
            }
            return FieldOfViewDeg;
        }

        public int CycleArenaOpticsZoom()
        {
            if (Mode == CameraRigMode.GroundVehicleOverhead)
            {
                SetMode(CameraRigMode.GroundVehicleCupola);
                ArenaOpticsZoomLevel = 1;
                return ArenaOpticsZoomLevel;
            }
            if (!SupportsArenaOptics)
            {
                ArenaOpticsZoomLevel = 0;
                return 0;
            }
            ArenaOpticsZoomLevel = (ArenaOpticsZoomLevel + 1) % 3;
            return ArenaOpticsZoomLevel;
        }

        public void SetArenaOpticsZoom(int level, bool immediate = false)
        {
            ArenaOpticsZoomLevel = SupportsArenaOptics ? Mathf.Clamp(level, 0, 2) : 0;
            if (immediate && ControlledCamera != null)
                ControlledCamera.fieldOfView = ComputeTargetFov();
        }

        public void ResetArenaOpticsZoom(bool immediate = false)
        {
            ArenaOpticsZoomLevel = 0;
            if (immediate && ControlledCamera != null)
                ControlledCamera.fieldOfView = ComputeTargetFov();
        }

        public void StepOpticsFov(float dt)
        {
            if (ControlledCamera == null) return;
            float target = ComputeTargetFov();
            float step = Mathf.Max(0f, dt);
            if (step <= 0f || Mathf.Abs(ControlledCamera.fieldOfView - target) < 0.05f)
            {
                ControlledCamera.fieldOfView = target;
                return;
            }
            ControlledCamera.fieldOfView = Mathf.Lerp(ControlledCamera.fieldOfView, target, 1f - Mathf.Exp(-14f * step));
        }

        public void ApplyCameraPreferences(int sensPct, int zoomPct, bool invertY, int fovDeg, bool savePrefs = true)
        {
            OrbitSensitivityPct = Mathf.Clamp(sensPct, 50, 200);
            ZoomSpeedPct = Mathf.Clamp(zoomPct, 50, 200);
            InvertY = invertY;
            FieldOfViewDeg = Mathf.Clamp(fovDeg, 50, 90);
            mouseSensitivity = 2.8f * (OrbitSensitivityPct / 100f);

            if (ControlledCamera != null && Mode != CameraRigMode.BowDockingCollar)
                ControlledCamera.fieldOfView = ComputeTargetFov();

            if (savePrefs && Application.isPlaying)
            {
                PlayerPrefs.SetInt(PrefCamSensPct, OrbitSensitivityPct);
                PlayerPrefs.SetInt(PrefCamZoomPct, ZoomSpeedPct);
                PlayerPrefs.SetInt(PrefCamInvertY, InvertY ? 1 : 0);
                PlayerPrefs.SetInt(PrefCamFovDeg, FieldOfViewDeg);
                PlayerPrefs.Save();
            }
        }

        public void SetMode(CameraRigMode mode)
        {
            Mode = mode;
            if (mode != CameraRigMode.OrbitalExterior && _lookBackLeftSec > 0f)
            {
                _lookBackLeftSec = 0f;
                _orbitalYawDeg = 0f;
            }
            if (!SupportsArenaOptics)
                ArenaOpticsZoomLevel = 0;
            if (ControlledCamera != null)
            {
                ControlledCamera.nearClipPlane = mode == CameraRigMode.BowDockingCollar ? 0.05f : 0.15f;
                ControlledCamera.farClipPlane = (mode == CameraRigMode.OrbitalExterior ||
                    mode == CameraRigMode.OrbitalTacticalHigh ||
                    mode == CameraRigMode.GroundVehicleChase ||
                    mode == CameraRigMode.GroundVehicleCupola ||
                    mode == CameraRigMode.GroundVehicleOverhead) ? 8000f : 1500f;
                ControlledCamera.fieldOfView = ComputeTargetFov();
            }
        }

        /// <summary>
        /// The shot of a launch: from ahead of the ship back at the station that she leaves, then round to the view forward.
        /// It swings by the side of the ship where the station is not.
        /// </summary>
        public void StartLaunchLookBack()
        {
            SetOrbitalChasePose(-180f, 16f, 34f);
            _lookBackLeftSec = LookBackHoldSec + LookBackSwingSec;
        }

        private void StepLaunchLookBack(float dt)
        {
            _lookBackLeftSec = Mathf.Max(0f, _lookBackLeftSec - dt);
            _orbitalYawDeg = Mathf.SmoothStep(0f, -180f, _lookBackLeftSec / LookBackSwingSec);
        }

        /// <summary>The player turns the outside view. From then on it is theirs, and the shot of the launch ends.</summary>
        private void TurnOrbitalView(float yawDeg, float pitchDeg)
        {
            if (yawDeg == 0f && pitchDeg == 0f) return;
            _lookBackLeftSec = 0f;
            _orbitalYawDeg += yawDeg;
            _orbitalPitchDeg = Mathf.Clamp(_orbitalPitchDeg + pitchDeg, -55f, 75f);
        }

        public void SetOrbitalChasePose(float yawDeg, float pitchDeg, float distance)
        {
            _lookBackLeftSec = 0f;
            _orbitalYawDeg = yawDeg;
            _orbitalPitchDeg = Mathf.Clamp(pitchDeg, -55f, 75f);
            orbitalDistance = Mathf.Clamp(distance, 10f, 110f);
        }

        public void AdjustBridgeHoloZoom(float deltaDistance)
        {
            bridgeHoloDistance = Mathf.Clamp(bridgeHoloDistance + deltaDistance, minBridgeHoloDistance, maxBridgeHoloDistance);
        }

        public void SetBridgeHoloPose(float yawDeg, float pitchDeg, float distance)
        {
            _bridgeHoloYawDeg = yawDeg;
            _bridgeHoloPitchDeg = Mathf.Clamp(pitchDeg, 12f, 78f);
            bridgeHoloDistance = Mathf.Clamp(distance, minBridgeHoloDistance, maxBridgeHoloDistance);
        }

        /// <summary>
        /// The way to look for one who comes in here: this one, or the opposite when there is more room for the camera behind
        /// them then. With a wall or a console right behind them the picture is the back of their head.
        /// </summary>
        public float YawWithRoom(Vector3 position, float yawDeg)
        {
            // What was built in this frame has no place in the physics yet.
            Physics.SyncTransforms();
            float RoomBehind(float yaw) => Physics.SphereCast(
                position + Vector3.up * shoulderOffset.y, 0.22f, Quaternion.Euler(16f, yaw, 0f) * Vector3.back, out RaycastHit hit, walkDistance, ~0, QueryTriggerInteraction.Ignore)
                ? hit.distance : walkDistance;
            float room = RoomBehind(yawDeg);
            return room < minWalkDistance && RoomBehind(yawDeg + 180f) > room ? Mathf.Repeat(yawDeg + 180f, 360f) : yawDeg;
        }

        public void SnapBehindTarget(float yawDeg)
        {
            _yawDeg = yawDeg;
            _pitchDeg = 16f;
            _vehicleYawOffsetDeg = 0f;
            if (WalkFollowTarget != null)
            {
                _smoothedPivot = WalkFollowTarget.position + Vector3.up * shoulderOffset.y;
                _pivotInitialized = true;
            }
        }

        private void LateUpdate()
        {
            if (ControlledCamera == null) return;
            float dt = Mathf.Max(0.0001f, Time.deltaTime);

            switch (Mode)
            {
                case CameraRigMode.ThirdPersonWalk:
                    UpdateThirdPersonWalk(dt);
                    break;

                case CameraRigMode.ShipBridgeHolo:
                    UpdateBridgeHolo(dt);
                    break;

                case CameraRigMode.OrbitalExterior:
                    UpdateOrbitalChase(dt);
                    break;

                case CameraRigMode.OrbitalTacticalHigh:
                    UpdateOrbitalTacticalHigh(dt);
                    break;

                case CameraRigMode.BowDockingCollar:
                    if (BowDockingAnchor != null)
                    {
                        ControlledCamera.transform.SetPositionAndRotation(BowDockingAnchor.position, BowDockingAnchor.rotation);
                    }
                    break;

                case CameraRigMode.GroundVehicleChase:
                    UpdateGroundVehicleChase(dt);
                    break;

                case CameraRigMode.GroundVehicleCupola:
                    if (GroundCupolaAnchor != null)
                    {
                        ControlledCamera.transform.position = Vector3.Lerp(ControlledCamera.transform.position, GroundCupolaAnchor.position, 1f - Mathf.Exp(-18f * dt));
                        ControlledCamera.transform.rotation = Quaternion.Slerp(ControlledCamera.transform.rotation, GroundCupolaAnchor.rotation, 1f - Mathf.Exp(-18f * dt));
                    }
                    else
                    {
                        UpdateGroundVehicleChase(dt);
                    }
                    break;

                case CameraRigMode.GroundVehicleOverhead:
                    UpdateGroundVehicleOverhead(dt);
                    break;
            }

            StepOpticsFov(dt);
            StepCameraShake(dt);
            if (CurrentShakeOffset.sqrMagnitude > 1e-8f)
            {
                ControlledCamera.transform.position += ControlledCamera.transform.rotation * CurrentShakeOffset;
            }
        }

        private void UpdateThirdPersonWalk(float dt)
        {
            if (WalkFollowTarget == null) return;

            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            if (OrbitInputEnabled)
            {
                if (UpdateRmbOrbitDragState(overUi))
                {
                    _turnedOnWalk = true;
                    float ySign = InvertY ? 1f : -1f;
                    _yawDeg += Input.GetAxis("Mouse X") * mouseSensitivity * 1.6f;
                    _pitchDeg = Mathf.Clamp(_pitchDeg + ySign * Input.GetAxis("Mouse Y") * mouseSensitivity * 1.3f, -22f, 68f);
                }

                float scroll = Input.mouseScrollDelta.y;
                if (!overUi && Mathf.Abs(scroll) > 0.01f)
                {
                    float zoomScale = ZoomSpeedPct / 100f;
                    walkDistance = Mathf.Clamp(walkDistance - scroll * 0.45f * zoomScale, minWalkDistance, maxWalkDistance);
                }
            }
            else
            {
                _rmbOrbitDragging = false;
            }

            if (WalksByItself && !_turnedOnWalk)
                _yawDeg = Mathf.LerpAngle(_yawDeg, WalkFollowTarget.eulerAngles.y, 1f - Mathf.Exp(-2.5f * dt));

            Quaternion orbitRot = Quaternion.Euler(_pitchDeg, _yawDeg, 0f);
            Vector3 headCenter = WalkFollowTarget.position + Vector3.up * shoulderOffset.y;
            Vector3 shoulderDelta = Quaternion.Euler(0f, _yawDeg, 0f) * new Vector3(shoulderOffset.x, 0f, 0f);
            Vector3 desiredPivot = headCenter + shoulderDelta;
            float shoulderLen = shoulderDelta.magnitude;
            if (shoulderLen > 0.01f &&
                Physics.SphereCast(headCenter, 0.16f, shoulderDelta / shoulderLen, out RaycastHit shoulderHit, shoulderLen, ~0, QueryTriggerInteraction.Ignore))
            {
                if (shoulderHit.transform != WalkFollowTarget && !shoulderHit.transform.IsChildOf(WalkFollowTarget))
                {
                    float clampedShoulder = Mathf.Max(0f, shoulderHit.distance - 0.12f);
                    desiredPivot = headCenter + (shoulderDelta / shoulderLen) * clampedShoulder;
                }
            }

            if (!_pivotInitialized)
            {
                _smoothedPivot = desiredPivot;
                _pivotInitialized = true;
            }
            else
            {
                _smoothedPivot = Vector3.Lerp(_smoothedPivot, desiredPivot, 1f - Mathf.Exp(-16f * dt));
            }

            Vector3 backDir = orbitRot * Vector3.back;
            float safeDist = walkDistance;

            // Spherecast to prevent clipping into station bulkheads or narrow ship passageways
            if (Physics.SphereCast(_smoothedPivot, 0.22f, backDir, out RaycastHit hit, walkDistance, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.transform != WalkFollowTarget && !hit.transform.IsChildOf(WalkFollowTarget))
                {
                    safeDist = Mathf.Max(0.65f, hit.distance - 0.15f);
                }
            }

            ControlledCamera.transform.position = _smoothedPivot + backDir * safeDist;
            ControlledCamera.transform.rotation = orbitRot;
        }

        private void UpdateBridgeHolo(float dt)
        {
            if (BridgeHoloPivot == null)
            {
                if (BridgeViewAnchor != null)
                {
                    ControlledCamera.transform.position = Vector3.Lerp(ControlledCamera.transform.position, BridgeViewAnchor.position, 1f - Mathf.Exp(-8f * dt));
                    ControlledCamera.transform.rotation = Quaternion.Slerp(ControlledCamera.transform.rotation, BridgeViewAnchor.rotation, 1f - Mathf.Exp(-8f * dt));
                }
                return;
            }

            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            if (OrbitInputEnabled)
            {
                if (UpdateRmbOrbitDragState(overUi))
                {
                    float ySign = InvertY ? 1f : -1f;
                    _bridgeHoloYawDeg += Input.GetAxis("Mouse X") * mouseSensitivity * 1.5f;
                    _bridgeHoloPitchDeg = Mathf.Clamp(_bridgeHoloPitchDeg + ySign * Input.GetAxis("Mouse Y") * mouseSensitivity * 1.15f, 12f, 78f);
                }

                float scroll = Input.mouseScrollDelta.y;
                if (!overUi && Mathf.Abs(scroll) > 0.01f)
                {
                    float zoomScale = ZoomSpeedPct / 100f;
                    bridgeHoloDistance = Mathf.Clamp(bridgeHoloDistance - scroll * 0.34f * zoomScale, minBridgeHoloDistance, maxBridgeHoloDistance);
                }
                // With Shift it is `+`, which opens the command line.
                bool shift = Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
                foreach (KeyCode key in BridgeViewKeys)
                    if (!overUi && Input.GetKeyDown(key) && !(shift && key == KeyCode.Equals)) PressBridgeViewKey(key);
            }
            else
            {
                _rmbOrbitDragging = false;
            }

            Quaternion rot = Quaternion.Euler(_bridgeHoloPitchDeg, _bridgeHoloYawDeg, 0f);
            // Slightly raise pivot when zoomed out so pilot/viewport frame cleanly; center right on the solar tank when zoomed in!
            float closeT = Mathf.InverseLerp(maxBridgeHoloDistance, minBridgeHoloDistance, bridgeHoloDistance);
            Vector3 pivot = BridgeHoloPivot.position + Vector3.up * Mathf.Lerp(0.18f, 0.02f, closeT);
            Vector3 desiredPos = pivot + rot * (Vector3.back * bridgeHoloDistance);

            ControlledCamera.transform.position = Vector3.Lerp(ControlledCamera.transform.position, desiredPos, 1f - Mathf.Exp(-10f * dt));
            Vector3 lookDir = pivot - ControlledCamera.transform.position;
            if (lookDir.sqrMagnitude > 1e-6f)
                ControlledCamera.transform.rotation = Quaternion.Slerp(
                    ControlledCamera.transform.rotation,
                    Quaternion.LookRotation(lookDir.normalized, Vector3.up),
                    1f - Mathf.Exp(-12f * dt));
        }

        private void UpdateOrbitalChase(float dt)
        {
            if (OrbitalShipTarget == null) return;

            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            if (OrbitInputEnabled)
            {
                if (UpdateRmbOrbitDragState(overUi))
                {
                    float ySign = InvertY ? 1f : -1f;
                    TurnOrbitalView(Input.GetAxis("Mouse X") * mouseSensitivity * 1.8f, ySign * Input.GetAxis("Mouse Y") * mouseSensitivity * 1.4f);
                }
                float scroll = Input.mouseScrollDelta.y;
                if (!overUi && Mathf.Abs(scroll) > 0.01f)
                {
                    float zoomScale = ZoomSpeedPct / 100f;
                    orbitalDistance = Mathf.Clamp(orbitalDistance - scroll * 2.5f * zoomScale, 10f, 110f);
                }
            }
            else
            {
                _rmbOrbitDragging = false;
            }

            if (_lookBackLeftSec > 0f)
                StepLaunchLookBack(dt);
            else if (AmbientOrbitalDriftEnabled && AllowOrbitalAutoPan && !_rmbOrbitDragging)
            {
                _orbitalYawDeg = (_orbitalYawDeg + AmbientOrbitalDriftDegPerSec * dt) % 360f;
            }

            Quaternion rot = Quaternion.Euler(_orbitalPitchDeg, _orbitalYawDeg, 0f);
            Vector3 desiredPos = OrbitalShipTarget.position + rot * (Vector3.back * orbitalDistance) + Vector3.up * 2.2f;
            ControlledCamera.transform.position = Vector3.Lerp(ControlledCamera.transform.position, desiredPos, 1f - Mathf.Exp(-10f * dt));
            Vector3 toShip = OrbitalShipTarget.position - ControlledCamera.transform.position;
            if (toShip.sqrMagnitude > 1e-6f)
                ControlledCamera.transform.rotation = Quaternion.LookRotation(toShip.normalized, Vector3.up);
        }

        private void UpdateOrbitalTacticalHigh(float dt)
        {
            if (OrbitalShipTarget == null) return;

            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            if (OrbitInputEnabled)
            {
                if (UpdateRmbOrbitDragState(overUi))
                {
                    float ySign = InvertY ? 1f : -1f;
                    _tacticalYawDeg += Input.GetAxis("Mouse X") * mouseSensitivity * 1.6f;
                    _tacticalPitchDeg = Mathf.Clamp(_tacticalPitchDeg + ySign * Input.GetAxis("Mouse Y") * mouseSensitivity * 1.2f, 18f, 82f);
                }
                float scroll = Input.mouseScrollDelta.y;
                if (!overUi && Mathf.Abs(scroll) > 0.01f)
                {
                    float zoomScale = ZoomSpeedPct / 100f;
                    orbitalTacticalDistance = Mathf.Clamp(orbitalTacticalDistance - scroll * 8.5f * zoomScale, 52f, 260f);
                }
            }
            else
            {
                _rmbOrbitDragging = false;
            }

            Quaternion rot = Quaternion.Euler(_tacticalPitchDeg, _tacticalYawDeg, 0f);
            Vector3 desiredPos = OrbitalShipTarget.position + rot * (Vector3.back * orbitalTacticalDistance);
            ControlledCamera.transform.position = Vector3.Lerp(ControlledCamera.transform.position, desiredPos, 1f - Mathf.Exp(-8f * dt));
            Vector3 toShip = OrbitalShipTarget.position - ControlledCamera.transform.position;
            if (toShip.sqrMagnitude > 1e-6f)
                ControlledCamera.transform.rotation = Quaternion.LookRotation(toShip.normalized, Vector3.up);
        }

        private void UpdateGroundVehicleChase(float dt)
        {
            if (GroundVehicleTarget == null) return;

            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            if (OrbitInputEnabled)
            {
                if (UpdateRmbOrbitDragState(overUi))
                {
                    float ySign = InvertY ? 1f : -1f;
                    float zoomDamp = IsArenaOpticsZoomed ? (1f / Mathf.Sqrt(ArenaOpticsMagnification)) : 1f;
                    _vehicleYawOffsetDeg += Input.GetAxis("Mouse X") * mouseSensitivity * 1.8f * zoomDamp;
                    _vehiclePitchDeg = Mathf.Clamp(_vehiclePitchDeg + ySign * Input.GetAxis("Mouse Y") * mouseSensitivity * 1.3f * zoomDamp, 5f, 72f);
                }
                float scroll = Input.mouseScrollDelta.y;
                if (!overUi && Mathf.Abs(scroll) > 0.01f)
                {
                    float zoomScale = ZoomSpeedPct / 100f;
                    vehicleDistance = Mathf.Clamp(vehicleDistance - scroll * 2.2f * zoomScale, 6.5f, 85f);
                }
            }
            else
            {
                _rmbOrbitDragging = false;
            }

            StepAim(dt);
            float hullYaw = GroundVehicleTarget.eulerAngles.y + _vehicleYawOffsetDeg;
            Quaternion orbitRot = Quaternion.Euler(_vehiclePitchDeg, hullYaw, 0f);
            Vector3 pivot = GroundVehicleTarget.position + Vector3.up * 3.1f;
            Vector3 backDir = orbitRot * Vector3.back;
            float distance = vehicleDistance * (1f + FartherBy * _lower), safeDist = distance;

            if (Physics.SphereCast(pivot, 0.35f, backDir, out RaycastHit hit, distance, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.transform != GroundVehicleTarget && !hit.transform.IsChildOf(GroundVehicleTarget))
                {
                    safeDist = Mathf.Max(2.2f, hit.distance - 0.35f);
                }
            }

            Vector3 desiredPos = pivot + backDir * safeDist;
            ControlledCamera.transform.position = Vector3.Lerp(ControlledCamera.transform.position, desiredPos, 1f - Mathf.Exp(-14f * dt));
            Vector3 toPivot = Under(pivot, orbitRot, safeDist) - ControlledCamera.transform.position;
            if (toPivot.sqrMagnitude > 1e-6f)
                ControlledCamera.transform.rotation = Quaternion.LookRotation(toPivot.normalized, Vector3.up);
        }

        private void UpdateGroundVehicleOverhead(float dt)
        {
            if (GroundVehicleTarget == null) return;

            bool overUi = EventSystem.current != null && EventSystem.current.IsPointerOverGameObject();
            if (OrbitInputEnabled)
            {
                if (UpdateRmbOrbitDragState(overUi))
                {
                    float ySign = InvertY ? 1f : -1f;
                    _vehicleOverheadYawDeg += Input.GetAxis("Mouse X") * mouseSensitivity * 1.6f;
                    _vehicleOverheadPitchDeg = Mathf.Clamp(_vehicleOverheadPitchDeg + ySign * Input.GetAxis("Mouse Y") * mouseSensitivity * 1.2f, 32f, 82f);
                }
                float scroll = Input.mouseScrollDelta.y;
                if (!overUi && Mathf.Abs(scroll) > 0.01f)
                {
                    float zoomScale = ZoomSpeedPct / 100f;
                    vehicleOverheadDistance = Mathf.Clamp(vehicleOverheadDistance - scroll * 6.5f * zoomScale, 35f, 220f);
                }
            }
            else
            {
                _rmbOrbitDragging = false;
            }

            StepAim(dt);
            Quaternion orbitRot = Quaternion.Euler(_vehicleOverheadPitchDeg, _vehicleOverheadYawDeg, 0f);
            Vector3 pivot = GroundVehicleTarget.position + Vector3.up * 2.0f;
            Vector3 desiredPos = pivot + orbitRot * (Vector3.back * vehicleOverheadDistance * (1f + FartherBy * _lower));
            ControlledCamera.transform.position = Vector3.Lerp(ControlledCamera.transform.position, desiredPos, 1f - Mathf.Exp(-10f * dt));
            Vector3 toPivot = Under(pivot, orbitRot, vehicleOverheadDistance) - ControlledCamera.transform.position;
            if (toPivot.sqrMagnitude > 1e-6f)
                ControlledCamera.transform.rotation = Quaternion.LookRotation(toPivot.normalized, Vector3.up);
        }
    }
}
