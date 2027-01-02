using TacSim.Character;
using TacSim.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.Rendering;

namespace TacSim.UI
{
    /// <summary>
    /// Isolated RenderTexture 3D preview turntable for the Character Customizer.
    /// Renders only while the Pilot &amp; Avatar tab is open, supports drag-to-orbit
    /// and Full-Body / Face-Portrait camera framing, and degrades cleanly in headless CI.
    /// </summary>
    public sealed class TacSimAvatarPreviewStudio : MonoBehaviour
    {
        private static readonly Vector3 StudioWorldOrigin = new Vector3(-920f, -420f, -920f);

        private GameObject _studioRoot;
        private Transform _turntable;
        private CharacterVisualSpawner _spawner;
        private Camera _camera;
        private RenderTexture _renderTexture;
        private float _yawDeg;
        private bool _portraitZoom;
        private bool _isActive;

        internal const int TextureWidth = 512;
        internal const int TextureHeight = 640;
        /// <summary>What stands behind the player. The frame around the picture has it too, so that nobody sees where the picture ends.</summary>
        internal static readonly Color Backdrop = new Color(0.03f, 0.07f, 0.12f, 1f);
        public RenderTexture PreviewTexture => _renderTexture;
        public bool IsPortraitZoom => _portraitZoom;
        public float CurrentYawDeg => _yawDeg;
        public string ActiveAvatarSpec => _spawner != null ? _spawner.AppliedAvatarWireSpec : string.Empty;

        public void EnsureInitialized()
        {
            if (_studioRoot != null) return;

            _studioRoot = new GameObject("TacSimAvatarPreviewStudio_Stage");
            _studioRoot.transform.position = StudioWorldOrigin;

            // Subtle holographic turntable plinth
            var plinth = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            plinth.name = "StudioPlinth";
            plinth.transform.SetParent(_studioRoot.transform, false);
            plinth.transform.localPosition = new Vector3(0f, -0.04f, 0f);
            plinth.transform.localScale = new Vector3(1.15f, 0.04f, 1.15f);
            var col = plinth.GetComponent<Collider>();
            if (col != null)
            {
                if (Application.isPlaying) Destroy(col);
                else DestroyImmediate(col);
            }
            var plinthMr = plinth.GetComponent<MeshRenderer>();
            if (plinthMr != null)
                plinthMr.sharedMaterial = UrpMaterialFactory.GetOpaque("StudioPlinth", new Color(0.08f, 0.14f, 0.21f), 0.5f, 0.35f);

            var ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = "StudioPlinthRim";
            ring.transform.SetParent(_studioRoot.transform, false);
            ring.transform.localPosition = new Vector3(0f, -0.018f, 0f);
            ring.transform.localScale = new Vector3(1.22f, 0.008f, 1.22f);
            var rCol = ring.GetComponent<Collider>();
            if (rCol != null)
            {
                if (Application.isPlaying) Destroy(rCol);
                else DestroyImmediate(rCol);
            }
            var ringMr = ring.GetComponent<MeshRenderer>();
            if (ringMr != null)
                ringMr.sharedMaterial = UrpMaterialFactory.GetEmissive("StudioPlinthRim", new Color(0.10f, 0.45f, 0.65f), new Color(0.22f, 0.85f, 1.0f) * 1.4f);

            var ttGo = new GameObject("AvatarTurntable");
            ttGo.transform.SetParent(_studioRoot.transform, false);
            ttGo.transform.localPosition = Vector3.zero;
            ttGo.transform.localRotation = Quaternion.Euler(0f, _yawDeg, 0f);
            _turntable = ttGo.transform;
            _spawner = ttGo.AddComponent<CharacterVisualSpawner>();

            // 3-point studio lights
            CreateStudioLight(_studioRoot.transform, "KeyLight", new Vector3(1.6f, 2.5f, 2.2f), Quaternion.Euler(28f, 215f, 0f), new Color(1.0f, 0.96f, 0.92f), 9f);
            CreateStudioLight(_studioRoot.transform, "RimLight", new Vector3(-1.8f, 2.1f, -1.6f), Quaternion.Euler(20f, 45f, 0f), new Color(0.32f, 0.84f, 1.0f), 4f);
            CreateStudioLight(_studioRoot.transform, "FillLight", new Vector3(-1.5f, 1.3f, 2.0f), Quaternion.Euler(10f, 145f, 0f), new Color(0.68f, 0.80f, 0.98f), 5f);

            var camGo = new GameObject("StudioCamera");
            camGo.transform.SetParent(_studioRoot.transform, false);
            _camera = camGo.AddComponent<Camera>();
            _camera.clearFlags = CameraClearFlags.SolidColor;
            _camera.backgroundColor = Backdrop;
            _camera.fieldOfView = 30f;
            _camera.nearClipPlane = 0.1f;
            _camera.farClipPlane = 18f;
            _camera.enabled = false;

            if (SystemInfo.graphicsDeviceType != GraphicsDeviceType.Null)
            {
                _renderTexture = new RenderTexture(TextureWidth, TextureHeight, 24, RenderTextureFormat.ARGB32)
                {
                    name = "TacSimAvatarPreviewRT",
                    antiAliasing = 2
                };
                _renderTexture.Create();
                _camera.targetTexture = _renderTexture;
            }

            UpdateCameraFraming();
            _studioRoot.SetActive(false);
        }

        public void SetActive(bool active)
        {
            EnsureInitialized();
            _isActive = active;
            if (_studioRoot != null)
                _studioRoot.SetActive(active);
            if (_camera != null)
                _camera.enabled = active && _renderTexture != null;
        }

        public void ApplyProfile(TacSimAssetCatalog catalog, TacSimAvatarProfile profile)
        {
            EnsureInitialized();
            if (_spawner != null)
                _spawner.BuildAvatarVisual(catalog, profile);
        }

        public void RotateYaw(float deltaDeg)
        {
            _yawDeg = Mathf.Repeat(_yawDeg + deltaDeg, 360f);
            if (_turntable != null)
                _turntable.localRotation = Quaternion.Euler(0f, _yawDeg, 0f);
        }

        public void ResetPose()
        {
            _yawDeg = 0f;
            if (_turntable != null)
                _turntable.localRotation = Quaternion.Euler(0f, _yawDeg, 0f);
        }

        public void SetPortraitZoom(bool portrait)
        {
            _portraitZoom = portrait;
            UpdateCameraFraming();
        }

        private void Update()
        {
            if (!_isActive || _spawner == null) return;
            _spawner.UpdateLocomotion(0f, false, false, Time.unscaledDeltaTime);
        }

        private void UpdateCameraFraming()
        {
            if (_camera == null) return;
            if (_portraitZoom)
            {
                _camera.transform.localPosition = new Vector3(0f, 1.54f, 1.15f);
                _camera.transform.localRotation = Quaternion.LookRotation(new Vector3(0f, 1.50f, 0f) - _camera.transform.localPosition, Vector3.up);
            }
            else
            {
                _camera.transform.localPosition = new Vector3(0f, 1.04f, 3.95f);
                _camera.transform.localRotation = Quaternion.LookRotation(new Vector3(0f, 0.96f, 0f) - _camera.transform.localPosition, Vector3.up);
            }
        }

        private static void CreateStudioLight(Transform parent, string name, Vector3 pos, Quaternion rot, Color col, float intensity)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.localPosition = pos;
            go.transform.localRotation = rot;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.range = 8f;
            light.color = col;
            light.intensity = intensity;
            light.shadows = LightShadows.None;
        }

        private void OnDestroy()
        {
            if (_camera != null) _camera.targetTexture = null;
            if (_renderTexture != null)
            {
                _renderTexture.Release();
                if (Application.isPlaying) Destroy(_renderTexture);
                else DestroyImmediate(_renderTexture);
                _renderTexture = null;
            }
            if (_studioRoot != null)
            {
                if (Application.isPlaying) Destroy(_studioRoot);
                else DestroyImmediate(_studioRoot);
                _studioRoot = null;
            }
        }
    }

    /// <summary>
    /// Pointer-drag helper attached to the customizer RawImage viewport for smooth 360-degree avatar orbit.
    /// </summary>
    public sealed class AvatarPreviewDragOrbit : MonoBehaviour, IDragHandler
    {
        public TacSimAvatarPreviewStudio Studio;

        public void OnDrag(PointerEventData eventData)
        {
            if (Studio != null && eventData != null)
                Studio.RotateYaw(-eventData.delta.x * 0.65f);
        }
    }
}
