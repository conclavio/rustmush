using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using TacSim.Character;
using TacSim.Core;
using TacSim.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>
    /// Draws how each figure of the client walks and runs: twelve frames of one stride from the side, from behind and from
    /// three quarters, over a floor with a line at each half meter. It also measures what the eye can miss, on the bones and
    /// the skin of the models. `Unity -batchmode -projectPath unity -executeMethod TacSim.Tests.GaitStrips.TakeFromCli`, with
    /// the folder in GAIT_OUT; GAIT_RIGS and GAIT_SPEEDS name a part of them. The pictures show bought models: keep them out
    /// of the repository.
    /// </summary>
    internal static class GaitStrips
    {
        private const int Frames = 12, Width = 180, Height = 280, Steps = 10;
        private static readonly (string name, Vector3 from)[] Views =
        {
            ("side", new Vector3(5f, 1f, 0f)), ("behind", new Vector3(0f, 1.3f, -5f)), ("three quarters", new Vector3(3.6f, 1.4f, 3.6f)),
        };

        private static readonly MethodInfo Late = typeof(CharacterVisualSpawner).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic);

        public static void TakeFromCli()
        {
            int code = 1;
            try
            {
                Take();
                code = 0;
            }
            catch (Exception problem)
            {
                Debug.LogException(problem);
            }
            EditorApplication.Exit(code);
        }

        private static void Take()
        {
            string folder = Environment.GetEnvironmentVariable("GAIT_OUT");
            if (string.IsNullOrEmpty(folder)) throw new InvalidOperationException("GAIT_OUT names no folder");
            Directory.CreateDirectory(folder);
            string[] rigs = Named("GAIT_RIGS");
            string[] speeds = Named("GAIT_SPEEDS");
            if (speeds.Length == 0) speeds = new[] { "1.4", "3", "5", "7.8", "ramp", "up", "down" };

            UrpBootstrap.EnsureUrpAssigned();
            ShaderUtil.allowAsyncCompilation = false;
            var report = new StringBuilder();
            foreach (var (name, build) in Figures())
            {
                if (rigs.Length > 0 && Array.IndexOf(rigs, name) < 0) continue;
                foreach (string speed in speeds)
                {
                    EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
                    VerticalSliceSceneBuilder.AddLights();
                    float slope = speed == "up" ? 0.5f : speed == "down" ? -0.5f : 0f;
                    Floor(slope);
                    var figure = new Figure(build);
                    string file = Path.Combine(folder, $"{name}-{speed}.png");
                    if (speed == "ramp") report.AppendLine($"{name} ramp: {Ramp(figure, file)}");
                    else if (slope != 0f) report.AppendLine($"{name} {speed} stairs: {Stride(figure, 3.4f, file, slope)}");
                    else report.AppendLine($"{name} {speed} m/s: {Stride(figure, float.Parse(speed, System.Globalization.CultureInfo.InvariantCulture), file)}");
                }
            }
            File.WriteAllText(Path.Combine(folder, "measured.txt"), report.ToString());
        }

        private static string[] Named(string variable) =>
            (Environment.GetEnvironmentVariable(variable) ?? string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);

        private static IEnumerable<(string, Action<CharacterVisualSpawner>)> Figures()
        {
            // Asked for anew by each figure: a new scene drops the assets that nothing in it holds.
            foreach (PlayerAvatarPreset preset in Enum.GetValues(typeof(PlayerAvatarPreset)))
                yield return (preset.ToString(), spawner => spawner.BuildPlayerVisual(TacSimAssetCatalog.LoadOrDefault(), preset));
            yield return ("npc", spawner => spawner.BuildNpcVisual(TacSimAssetCatalog.LoadOrDefault(), "npc.gait"));
            yield return ("npc-male", spawner => spawner.BuildNpcVisual(TacSimAssetCatalog.LoadOrDefault(), "npc.gait", isMale: true));
            yield return ("fallback", spawner => spawner.BuildPlayerVisual(null, PlayerAvatarPreset.StellarTrooperMale));
        }

        /// <summary>A floor of stripes, or a stair of them, which the figure goes along as over a ramp.</summary>
        private static void Floor(float slope)
        {
            for (int i = -20; i < 130; i++)
            {
                var slab = GameObject.CreatePrimitive(PrimitiveType.Cube);
                slab.transform.position = new Vector3(0f, -0.05f + slope * i * 0.36f, slope == 0f ? i * 0.5f + 0.25f : i * 0.36f);
                slab.transform.localScale = new Vector3(6f, 0.1f, slope == 0f ? 0.5f : 0.36f);
                float gray = i % 2 == 0 ? 0.30f : 0.42f;
                slab.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetOpaque($"Gait{gray}", new Color(gray, gray, gray), 0f, 0f);
            }
        }

        private static string Stride(Figure figure, float speed, string file, float slope = 0f)
        {
            bool sprints = speed > 5.1f;
            var strikes = new List<float>();
            float clock = 0f;
            figure.Spawner.OnFootstepStrike += (_, __) => strikes.Add(clock);
            for (int i = 0; i < 120; i++) figure.Pass(0f, false, 1f / 60f);
            strikes.Clear();
            while (strikes.Count < 9 && clock < 20f)
            {
                clock += 1f / 240f;
                figure.Pass(speed, sprints, 1f / 240f, slope);
            }
            float period = strikes[8] - strikes[6];
            var picture = new Picture(Frames, Views.Length);
            var seen = new Measure();
            for (int frame = 0; frame < Frames; frame++)
            {
                for (int view = 0; view < Views.Length; view++) picture.Draw(figure, Views[view].from + Vector3.up * (slope * Views[view].from.z), frame, view);
                for (int i = 0; i < Steps; i++)
                {
                    if (slope == 0f) seen.Look(figure);
                    figure.Pass(speed, sprints, period / Frames / Steps, slope);
                }
            }
            picture.Save(file);
            return $"{1f / period:0.00} strides a second; {seen}";
        }

        /// <summary>From a look at the slate to a walk, a sprint and a stop, as the keys of the player do it: a frame each fifteenth of a second.</summary>
        private static string Ramp(Figure figure, string file)
        {
            const int across = 16, rows = 5;
            var picture = new Picture(across, rows);
            for (int i = 0; i < 120; i++) figure.Pass(0f, false, 1f / 60f);
            figure.Spawner.TriggerIdleFidget(CharacterIdleFidgetKind.WristSlateCheck);
            for (int i = 0; i < 40; i++) figure.Pass(0f, false, 1f / 60f);
            float speed = 0f, fastest = 0f;
            Vector3 last = figure.LeftForearm;
            for (int frame = 0; frame < across * rows; frame++)
            {
                picture.Draw(figure, Views[0].from, frame % across, frame / across);
                float clock = frame / 15f;
                bool sprints = clock >= 1.8f && clock < 3.6f;
                float wanted = clock < 0.3f || clock >= 4.4f ? 0f : sprints ? 7.8f : 4.6f;
                for (int i = 0; i < 4; i++)
                {
                    speed = Mathf.MoveTowards(speed, wanted, (wanted > speed ? 22f : 28f) / 60f);
                    figure.Pass(speed, sprints && speed > 5.1f, 1f / 60f);
                    fastest = Mathf.Max(fastest, Vector3.Angle(last, figure.LeftForearm));
                    last = figure.LeftForearm;
                }
            }
            picture.Save(file);
            return figure.Animator == null ? "not measured" : $"the left forearm turns at most {fastest:0} degrees in a sixtieth of a second";
        }

        private sealed class Figure
        {
            internal readonly CharacterVisualSpawner Spawner;
            internal readonly Animator Animator;
            /// <summary>The skins as plain meshes. The editor skins a model once a frame, and all of this is one frame.</summary>
            internal readonly List<(SkinnedMeshRenderer skin, Mesh mesh, Transform shown)> Skins = new List<(SkinnedMeshRenderer, Mesh, Transform)>();

            internal Figure(Action<CharacterVisualSpawner> build)
            {
                Spawner = new GameObject("Figure").AddComponent<CharacterVisualSpawner>();
                build(Spawner);
                Animator = Spawner.GetComponentInChildren<Animator>();
                foreach (var skin in Spawner.GetComponentsInChildren<SkinnedMeshRenderer>())
                {
                    if (!skin.enabled || skin.sharedMesh == null) continue;
                    var shown = new GameObject("Skin", typeof(MeshFilter), typeof(MeshRenderer));
                    var mesh = new Mesh();
                    shown.GetComponent<MeshFilter>().sharedMesh = mesh;
                    shown.GetComponent<MeshRenderer>().sharedMaterials = skin.sharedMaterials;
                    skin.forceRenderingOff = true;
                    Skins.Add((skin, mesh, shown.transform));
                }
            }

            internal Vector3 LeftForearm => Animator == null ? Vector3.down :
                Animator.GetBoneTransform(HumanBodyBones.LeftHand).position - Animator.GetBoneTransform(HumanBodyBones.LeftLowerArm).position;

            internal void Bake()
            {
                foreach (var (skin, mesh, shown) in Skins)
                {
                    skin.BakeMesh(mesh, true);
                    shown.SetPositionAndRotation(skin.transform.position, skin.transform.rotation);
                    shown.localScale = skin.transform.lossyScale;
                }
            }

            internal void Pass(float speed, bool sprints, float dt, float slope = 0f)
            {
                Spawner.transform.position += new Vector3(0f, slope, 1f) * (speed * dt);
                Spawner.UpdateLocomotion(speed, sprints, false, dt, 0f, 0f, 0f, speed * slope);
                if (Animator != null) Animator.Update(dt);
                Late.Invoke(Spawner, null);
            }
        }

        /// <summary>How far the ball of a foot slips while it holds the floor, the lowest point of the skin, and the bends of the joints.</summary>
        private sealed class Measure
        {
            private float _knee, _elbowLow = 180f, _elbowHigh, _low = 1f, _high = -1f, _headLow = 9f, _headHigh;
            private float _slip, _ballFrom, _ballTo;
            private bool _held;
            private int _looks, _air;

            internal void Look(Figure figure)
            {
                var animator = figure.Animator;
                if (animator == null || !animator.isHuman) return;
                Transform Bone(HumanBodyBones bone) => animator.GetBoneTransform(bone);
                float Bend(HumanBodyBones a, HumanBodyBones b, HumanBodyBones c) =>
                    Vector3.Angle(Bone(b).position - Bone(a).position, Bone(c).position - Bone(b).position);
                _knee = Mathf.Max(_knee, Bend(HumanBodyBones.LeftUpperLeg, HumanBodyBones.LeftLowerLeg, HumanBodyBones.LeftFoot));
                float elbow = Bend(HumanBodyBones.LeftUpperArm, HumanBodyBones.LeftLowerArm, HumanBodyBones.LeftHand);
                _elbowLow = Mathf.Min(_elbowLow, elbow);
                _elbowHigh = Mathf.Max(_elbowHigh, elbow);
                float head = Bone(HumanBodyBones.Head).position.y;
                _headLow = Mathf.Min(_headLow, head);
                _headHigh = Mathf.Max(_headHigh, head);
                var leg = figure.Spawner.CurrentGait.Left;
                bool holds = leg.Down && leg.Foot <= 0f;
                float ball = Bone(HumanBodyBones.LeftToes).position.z;
                _ballFrom = holds && _held ? Mathf.Min(_ballFrom, ball) : ball;
                _ballTo = holds && _held ? Mathf.Max(_ballTo, ball) : ball;
                _held = holds;
                _slip = Mathf.Max(_slip, _ballTo - _ballFrom);
                float lowest = 9f;
                figure.Bake();
                foreach (var (_, mesh, shown) in figure.Skins)
                    foreach (var point in mesh.vertices) lowest = Mathf.Min(lowest, shown.TransformPoint(point).y);
                _low = Mathf.Min(_low, lowest);
                _high = Mathf.Max(_high, lowest);
                _looks++;
                if (lowest > 0.02f) _air++;
            }

            public override string ToString() => _looks == 0 ? "not measured" :
                $"a foot slips {_slip * 100f:0.0} cm; in the air {100f * _air / Mathf.Max(1, _looks):0}% of it; the lowest skin from {_low * 100f:0.0} to {_high * 100f:0.0} cm; " +
                $"knee up to {_knee:0}; elbow {_elbowLow:0} to {_elbowHigh:0}; the head goes up and down {(_headHigh - _headLow) * 100f:0.0} cm";
        }

        private sealed class Picture
        {
            private readonly Texture2D _sheet;
            private readonly RenderTexture _target;
            private readonly Camera _camera;

            internal Picture(int across, int down)
            {
                _sheet = new Texture2D(across * Width, down * Height, TextureFormat.RGB24, false);
                _target = new RenderTexture(Width, Height, 24);
                _camera = new GameObject("Camera").AddComponent<Camera>();
                _camera.targetTexture = _target;
                _camera.fieldOfView = 25f;
                _camera.clearFlags = CameraClearFlags.SolidColor;
                _camera.backgroundColor = new Color(0.62f, 0.68f, 0.74f);
            }

            internal void Draw(Figure figure, Vector3 from, int column, int row)
            {
                figure.Bake();
                Vector3 at = figure.Spawner.transform.position;
                _camera.transform.position = at + from;
                _camera.transform.LookAt(at + Vector3.up * 0.9f);
                _camera.Render();
                RenderTexture.active = _target;
                _sheet.ReadPixels(new Rect(0f, 0f, Width, Height), column * Width, _sheet.height - (row + 1) * Height, false);
                RenderTexture.active = null;
            }

            internal void Save(string file)
            {
                _sheet.Apply();
                File.WriteAllBytes(file, ImageConversion.EncodeToPNG(_sheet));
                Object.DestroyImmediate(_camera.gameObject);
            }
        }
    }
}
