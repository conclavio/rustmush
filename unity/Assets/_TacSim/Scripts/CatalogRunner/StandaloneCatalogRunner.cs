#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TacSim.Character;
using TacSim.Core;
using TacSim.Tests;
using TacSim.World;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;
using Object = UnityEngine.Object;

namespace TacSim.Catalog
{
    /// <summary>
    /// Standalone dev-only Unity player host for fast (~2s boot, zero Editor lock) fixture-backed
    /// screen catalog capture. Uses the exact same <see cref="ScreenStage"/>, <see cref="ScreenPictures"/>,
    /// <see cref="RecordedPortServer"/>, <see cref="ScreenStateExporter"/>, and streaming
    /// <c>progress.jsonl</c> protocol as <c>ScreenRun.cs</c>.
    ///
    /// Excluded from all production builds because <c>TACSIM_CATALOG_RUNNER</c> is only passed via
    /// <c>BuildPlayerOptions.extraScriptingDefines</c> when building <c>TacSimCatalogRunner.exe</c>.
    /// </summary>
    public sealed class StandaloneCatalogRunner : MonoBehaviour
    {
        public const int LayoutFrames = 20;
        public const int ResizeWaitFrames = 30;
        /// <summary>The smallest window (design board 1600x900) and wide 2560x1080, matching ScreenRun.Sizes.</summary>
        public static readonly (int width, int height)[] DefaultSizes = { (1600, 900), (2560, 1080) };

        public TacSimAssetCatalog AssetCatalog;
        public VolumeProfile PostProcessProfile;

        private int _failed;
        private string _thrown;
        private bool _listeningLogs;

        private void Start()
        {
            DontDestroyOnLoad(gameObject);
            StartCoroutine(Guarded(RunAll()));
        }

        private void OnLogMessage(string message, string trace, LogType type)
        {
            if (type == LogType.Exception) _thrown ??= message;
        }

        private void UnsubscribeActiveLogHandler()
        {
            if (_listeningLogs)
            {
                Application.logMessageReceived -= OnLogMessage;
                _listeningLogs = false;
            }
        }

        private IEnumerator Guarded(IEnumerator run)
        {
            int exitCode = 1;
            while (true)
            {
                bool hasNext = false;
                try
                {
                    hasNext = run.MoveNext();
                    if (!hasNext) exitCode = _failed > 0 ? 1 : 0;
                }
                catch (Exception ex)
                {
                    Debug.LogException(ex);
                }
                if (!hasNext) break;
                yield return run.Current;
            }

            UnsubscribeActiveLogHandler();
            PlayerPrefs.InMemory = null;
            TacSim.Time.EndPicture();
            AudioListener.volume = 1f;
            UnityEngine.Time.captureDeltaTime = 0f;
            Application.Quit(exitCode);
        }

        internal static (int width, int height)[] ParseSizes(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return DefaultSizes;
            var list = new List<(int width, int height)>();
            foreach (string token in raw.Split(new[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string[] parts = token.Trim().Split(new[] { 'x', 'X' }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length == 2
                    && int.TryParse(parts[0], out int w)
                    && int.TryParse(parts[1], out int h)
                    && w >= 320 && h >= 240 && w <= 7680 && h <= 4320)
                {
                    list.Add((w, h));
                }
            }
            return list.Count > 0 ? list.ToArray() : DefaultSizes;
        }

        private static string GetArgOrEnv(string cliFlag, string envVar)
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], cliFlag, StringComparison.OrdinalIgnoreCase))
                    return args[i + 1];
            }
            return Environment.GetEnvironmentVariable(envVar);
        }

        private static bool IsCancelled(string cancelFile) =>
            !string.IsNullOrWhiteSpace(cancelFile) && File.Exists(cancelFile);

        private static void AppendProgress(string progressPath, JsonNode payload)
        {
            if (string.IsNullOrEmpty(progressPath)) return;
            try
            {
                File.AppendAllText(progressPath, payload.ToJson() + "\n");
            }
            catch
            {
                // Ignore transient progress append contention
            }
        }

        private void SetupSceneLightingAndCamera()
        {
            InteriorLighting.ApplyAmbient();

            var keyLightGo = new GameObject("DirectionalKeyLight");
            keyLightGo.transform.rotation = Quaternion.Euler(46f, -38f, 0f);
            var dirLight = keyLightGo.AddComponent<Light>();
            dirLight.type = LightType.Directional;
            dirLight.color = new Color(0.95f, 0.97f, 1.0f);
            dirLight.intensity = 1.15f;
            dirLight.shadows = LightShadows.Soft;

            if (PostProcessProfile != null)
            {
                var volGo = new GameObject("GlobalPostProcessVolume");
                var vol = volGo.AddComponent<Volume>();
                vol.isGlobal = true;
                vol.sharedProfile = PostProcessProfile;
            }

            var camGo = new GameObject("Main Camera");
            camGo.tag = "MainCamera";
            var cam = camGo.AddComponent<Camera>();
            cam.clearFlags = CameraClearFlags.SolidColor;
            cam.backgroundColor = new Color(0.02f, 0.03f, 0.06f);
            camGo.AddComponent<AudioListener>();
            var camRig = camGo.AddComponent<TacSimCameraRig>();
            camRig.ControlledCamera = cam;
        }

        private IEnumerator RunAll()
        {
            string repoOverride = GetArgOrEnv("--repo", "SCREENS_REPO_ROOT");
            if (!string.IsNullOrWhiteSpace(repoOverride))
                Environment.SetEnvironmentVariable("SCREENS_REPO_ROOT", repoOverride);

            string folder = GetArgOrEnv("--out", "SCREENS_OUT");
            if (string.IsNullOrWhiteSpace(folder))
                folder = Path.Combine(Directory.GetCurrentDirectory(), "screens", "unity-standalone");

            string rawIds = GetArgOrEnv("--ids", "SCREENS_IDS") ?? string.Empty;
            string[] ids = rawIds.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            var wanted = ids.Length == 0
                ? ScreenPictures.All.ToList()
                : ids.Select(id => ScreenPictures.All.FirstOrDefault(p => p.Id == id)).Where(p => p != null).ToList();

            var sizes = ParseSizes(GetArgOrEnv("--sizes", "SCREENS_SIZES"));
            string studioEnv = GetArgOrEnv("--studio-state", "SCREENS_STUDIO_STATE");
            bool exportStudioState = string.IsNullOrWhiteSpace(studioEnv)
                                     || string.Equals(studioEnv, "1", StringComparison.Ordinal)
                                     || string.Equals(studioEnv, "true", StringComparison.OrdinalIgnoreCase);
            string cancelFile = GetArgOrEnv("--cancel-file", "SCREENS_CANCEL_FILE");

            Directory.CreateDirectory(folder);
            string progressPath = exportStudioState ? Path.Combine(folder, "progress.jsonl") : null;
            if (progressPath != null && File.Exists(progressPath)) File.Delete(progressPath);

            Application.runInBackground = true;
            PlayerPrefs.InMemory = new Dictionary<string, object>();
            AudioListener.volume = 0f;
            UnityEngine.Time.captureDeltaTime = TacSim.Time.PictureFrame;

            var catalog = AssetCatalog != null ? AssetCatalog : TacSimAssetCatalog.LoadOrDefault();
            bool models = catalog != null && (catalog.stationFloorTile != null || catalog.stellarTrooperFemale != null);
            string unityVersion = typeof(Application).GetProperty("unityVersion", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public)?.GetValue(null) as string ?? string.Empty;

            int totalCaptures = wanted.Count * sizes.Length;
            int completedIndex = 0;
            bool cancelled = false;

            Debug.Log($"[StandaloneCatalogRunner] {wanted.Count} screens ({sizes.Length} size(s)) -> {folder} ({(models ? "bought 3D models" : "graybox models")})");

            AppendProgress(progressPath, RecordedPortServer.Object(
                ("event", JsonNode.FromString("started")),
                ("total", JsonNode.FromLong(totalCaptures)),
                ("screenCount", JsonNode.FromLong(wanted.Count)),
                ("models", JsonNode.FromBool(models)),
                ("unityVersion", JsonNode.FromString(unityVersion))));

            var rows = JsonNode.NewArray();
            _thrown = null;
            UnsubscribeActiveLogHandler();
            Application.logMessageReceived += OnLogMessage;
            _listeningLogs = true;

            // Ensure initial resolution matches first requested size
            if (sizes.Length > 0 && (Screen.width != sizes[0].width || Screen.height != sizes[0].height))
            {
                Screen.SetResolution(sizes[0].width, sizes[0].height, FullScreenMode.Windowed);
                for (int w = 0; w < ResizeWaitFrames && (Screen.width != sizes[0].width || Screen.height != sizes[0].height); w++)
                    yield return null;
            }

            foreach (var picture in wanted)
            {
                if (IsCancelled(cancelFile))
                {
                    cancelled = true;
                    break;
                }

                _thrown = null;
                var prevScene = SceneManager.GetActiveScene();
                var nextScene = SceneManager.CreateScene($"Screen {picture.Id}");
                SceneManager.SetActiveScene(nextScene);
                yield return SceneManager.UnloadSceneAsync(prevScene);
                yield return Resources.UnloadUnusedAssets();

                SetupSceneLightingAndCamera();
                UnityEngine.Random.InitState(2350);

                ScreenStage stage = null;
                string why = Try(() => stage = new ScreenStage(picture));
                if (why == null && stage != null && catalog != null)
                    stage.Game.AssetCatalog = catalog;

                foreach (var way in new Action<ScreenStage>[] { null }.Concat(picture.Go))
                {
                    if (why != null || IsCancelled(cancelFile)) break;
                    if (way != null) why = Try(() => way(stage));
                    int frames = picture.Go.Length > 0 && way == picture.Go.Last() ? picture.Settle : 60;
                    for (int frame = 0; frame < frames && why == null; frame++)
                    {
                        why = Try(() => stage.Pass(ScreenStage.SettleMs / frames));
                        yield return null;
                    }
                }

                if (IsCancelled(cancelFile))
                {
                    if (stage != null) Try(stage.Dispose);
                    cancelled = true;
                    break;
                }

                // Preserve any setup-time exception before clearing per-size exception state
                why ??= _thrown;

                foreach (var size in sizes)
                {
                    if (IsCancelled(cancelFile))
                    {
                        cancelled = true;
                        break;
                    }

                    _thrown = null;
                    completedIndex++;
                    string file = $"{picture.Id}@{size.width}x{size.height}.png";
                    string stateFile = exportStudioState ? $"{picture.Id}@{size.width}x{size.height}.state.json" : null;
                    if (File.Exists(Path.Combine(folder, file))) File.Delete(Path.Combine(folder, file));
                    if (stateFile != null && File.Exists(Path.Combine(folder, stateFile))) File.Delete(Path.Combine(folder, stateFile));

                    string bad = why;
                    if (bad == null)
                    {
                        if (Screen.width != size.width || Screen.height != size.height)
                        {
                            Screen.SetResolution(size.width, size.height, FullScreenMode.Windowed);
                            for (int f = 0; f < ResizeWaitFrames && (Screen.width != size.width || Screen.height != size.height); f++)
                                yield return null;
                        }

                        for (int frame = 0; frame < LayoutFrames; frame++) yield return null;

                        bad = Try(() =>
                        {
                            stage.CheckPlace(picture);
                            stage.HoldCarets();
                            if (picture.Top != null) stage.Show(picture.Top);
                        });
                        yield return null;
                        yield return new WaitForEndOfFrame();
                        bad ??= Try(() => WriteFramePng(Path.Combine(folder, file), size)) ?? _thrown;

                        if (bad == null && stateFile != null)
                        {
                            string stateErr = Try(() =>
                            {
                                var snapshot = ScreenStateExporter.Export(stage, picture, size.width, size.height, models);
                                File.WriteAllText(Path.Combine(folder, stateFile), snapshot.ToJson());
                            });
                            if (stateErr != null)
                                Debug.LogWarning($"[StandaloneCatalogRunner] {picture.Id} state export warning: {stateErr}");
                        }
                    }

                    bool ok = bad == null;
                    string reason = ok ? null : bad.Split('\n')[0];
                    var row = RecordedPortServer.Object(
                        ("id", JsonNode.FromString(picture.Id)),
                        ("size", JsonNode.FromString($"{size.width}x{size.height}")),
                        ("ok", JsonNode.FromBool(ok)),
                        ok ? ("file", JsonNode.FromString(file)) : ("why", JsonNode.FromString(reason)));
                    if (ok && stateFile != null && File.Exists(Path.Combine(folder, stateFile)))
                        row["stateFile"] = JsonNode.FromString(stateFile);
                    rows.Add(row);

                    AppendProgress(progressPath, RecordedPortServer.Object(
                        ("event", JsonNode.FromString("screen")),
                        ("index", JsonNode.FromLong(completedIndex)),
                        ("total", JsonNode.FromLong(totalCaptures)),
                        ("id", JsonNode.FromString(picture.Id)),
                        ("size", JsonNode.FromString($"{size.width}x{size.height}")),
                        ("width", JsonNode.FromLong(size.width)),
                        ("height", JsonNode.FromLong(size.height)),
                        ("ok", JsonNode.FromBool(ok)),
                        ok ? ("file", JsonNode.FromString(file)) : ("why", JsonNode.FromString(reason)),
                        ("stateFile", ok && stateFile != null && File.Exists(Path.Combine(folder, stateFile))
                            ? JsonNode.FromString(stateFile)
                            : JsonNode.Null)));

                    if (!ok) Debug.LogWarning($"[StandaloneCatalogRunner] {picture.Id}@{size.width}x{size.height} failed: {bad}");
                }

                if (stage != null) Try(stage.Dispose);
                if (cancelled) break;
            }

            UnsubscribeActiveLogHandler();
            File.WriteAllText(Path.Combine(folder, "index.json"), RecordedPortServer.Object(
                ("client", JsonNode.FromString("unity")),
                ("runner", JsonNode.FromString("standalone")),
                ("models", JsonNode.FromBool(models)),
                ("cancelled", JsonNode.FromBool(cancelled)),
                ("pictures", rows)).ToPrettyJson());

            _failed = rows.AsArray().Count(row => !row.Bool("ok"));
            int succeeded = rows.Count - _failed;
            AppendProgress(progressPath, RecordedPortServer.Object(
                ("event", JsonNode.FromString("done")),
                ("captured", JsonNode.FromLong(succeeded)),
                ("failed", JsonNode.FromLong(_failed)),
                ("cancelled", JsonNode.FromBool(cancelled))));

            Debug.Log($"[StandaloneCatalogRunner] {succeeded} of {rows.Count} pictures taken{(cancelled ? " (cancelled)" : string.Empty)}");
        }

        private static string Try(Action act)
        {
            try
            {
                act();
                return null;
            }
            catch (Exception ex)
            {
                return ex.Message;
            }
        }

        private static void WriteFramePng(string path, (int width, int height) size)
        {
            if (Screen.width != size.width || Screen.height != size.height)
                throw new InvalidOperationException(
                    $"player window rendered at {Screen.width}x{Screen.height}, not {size.width}x{size.height} " +
                    "(requested resolution exceeds this display; pick a size <= display resolution or use Unity Editor runner)");
            var texture = new Texture2D(size.width, size.height, TextureFormat.RGB24, false);
            byte[] png;
            try
            {
                texture.ReadPixels(new Rect(0f, 0f, size.width, size.height), 0, 0, false);
                png = ImageConversion.EncodeToPNG(texture);
            }
            finally
            {
                Object.DestroyImmediate(texture);
            }
            File.WriteAllBytes(path, png);
        }
    }
}
#endif
