using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using TacSim.Core;
using TacSim.Editor;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>
    /// Takes the pictures of the Unity client in the editor (`docs/interface/09-screens.md`). It plays an empty scene, puts a
    /// whole client into a new one for each picture, and reads the Game view. `scripts/screens/unity.mjs` and
    /// `tools/tacsim-shot` Studio Catalog Capture start it.
    /// </summary>
    internal static class ScreenRun
    {
        private const string Waits = "TacSim.Screens.Waits";
        private const string WaitsUntilUtc = "TacSim.Screens.WaitsUntilUtc";
        private const string Quits = "TacSim.Screens.Quits";
        private const string StudioRequestFileName = "tacsim-studio-request.json";
        private const string StudioActiveRequestFileName = "tacsim-studio-active-request.json";

        /// <summary>The smallest window, which is the board that the screens are designed on, and a wide one of the same height in units.</summary>
        internal static readonly (int width, int height)[] Sizes = { (1600, 900), (2560, 1080) };
        /// <summary>The frames in which the windows are drawn after a new size.</summary>
        internal const int LayoutFrames = 20;

        private static System.Threading.Timer _awake;
        private static double _nextStudioPollAt;
        private static string _activeProgressPath;
        private static bool _wroteDone;
        private static string _thrown;
        private static bool _listeningLogs;

        private static string TempFile(string name) =>
            Path.Combine(Path.GetFullPath(Path.Combine(Application.dataPath, "..")), "Temp", name);

        [MenuItem("TacSim/Take Pictures", priority = 30)]
        private static void TakeFromMenu()
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                Try(() => File.Delete(TempFile(StudioActiveRequestFileName)));
                Play(quits: false);
            }
        }

        /// <summary>
        /// For `-executeMethod`, with a window: without one Unity draws no Game view. SCREENS_OUT is the folder for the pictures,
        /// SCREENS_IDS names those to take, SCREENS_SIZES overrides resolutions (e.g. `1920x1080`), SCREENS_STUDIO_STATE=1 writes
        /// rich `.state.json` + streaming `progress.jsonl` for TacSim Shot Studio, and SCREENS_CANCEL_FILE stops cleanly if created.
        /// The editor closes in the end.
        /// </summary>
        public static void TakeFromCli()
        {
            // A window in the background sleeps until somebody clicks it, and does not call what waits in `delayCall`.
            var wake = typeof(EditorApplication).GetMethod("SignalTick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            if (wake != null) _awake = new System.Threading.Timer(_ => wake.Invoke(null, null), null, 0, 30);
            Try(() => File.Delete(TempFile(StudioActiveRequestFileName)));
            EditorApplication.update += Start;
        }

        private static void Start()
        {
            EditorApplication.update -= Start;
            Play(quits: true);
        }

        private static void ClearPendingPlayState()
        {
            SessionState.SetBool(Waits, false);
            SessionState.SetString(WaitsUntilUtc, string.Empty);
            Try(() => File.Delete(TempFile(StudioActiveRequestFileName)));
        }

        private static bool IsPendingPlayStateValid()
        {
            if (!SessionState.GetBool(Waits, false)) return false;
            string untilRaw = SessionState.GetString(WaitsUntilUtc, string.Empty);
            if (!string.IsNullOrEmpty(untilRaw)
                && DateTime.TryParse(untilRaw, null, System.Globalization.DateTimeStyles.RoundtripKind, out DateTime untilUtc)
                && DateTime.UtcNow > untilUtc)
            {
                ClearPendingPlayState();
                return false;
            }
            return true;
        }

        private static void Play(bool quits)
        {
            UrpBootstrap.EnsureUrpAssigned();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            // Not in a field: the editor can load its code anew when it starts to play.
            SessionState.SetBool(Quits, quits);
            SessionState.SetBool(Waits, true);
            SessionState.SetString(WaitsUntilUtc, DateTime.UtcNow.AddSeconds(25).ToString("o"));
            EditorApplication.EnterPlaymode();
            if (!EditorApplication.isPlayingOrWillChangePlaymode)
                ClearPendingPlayState();
        }

        [InitializeOnLoadMethod]
        private static void Listen()
        {
            EditorApplication.playModeStateChanged += Changed;
            EditorApplication.update += PollStudioRequest;
        }

        private static void WriteAbortedDoneFromRequest(string rawJson, string reason, bool cancelled)
        {
            try
            {
                var doc = JsonNode.Parse(rawJson);
                string outDir = doc.Str("outDir");
                if (string.IsNullOrWhiteSpace(outDir)) return;
                Directory.CreateDirectory(outDir);
                string progressPath = Path.Combine(outDir, "progress.jsonl");
                AppendProgress(progressPath, RecordedPortServer.Object(
                    ("event", JsonNode.FromString("done")),
                    ("captured", JsonNode.FromLong(0)),
                    ("failed", JsonNode.FromLong(cancelled ? 0 : 1)),
                    ("cancelled", JsonNode.FromBool(cancelled)),
                    ("aborted", JsonNode.FromBool(true)),
                    ("why", JsonNode.FromString(reason))), critical: true);
            }
            catch { }
        }

        /// <summary>
        /// Lets TacSim Shot Studio trigger a catalog sweep inside an already-open Unity Editor
        /// without hitting UnityLockfile or cold-booting a second Editor instance.
        /// </summary>
        private static void PollStudioRequest()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;
            double now = EditorApplication.timeSinceStartup;
            if (now < _nextStudioPollAt) return;
            _nextStudioPollAt = now + 0.5;

            string triggerPath = TempFile(StudioRequestFileName);
            if (!File.Exists(triggerPath)) return;

            string raw;
            try
            {
                raw = File.ReadAllText(triggerPath);
                File.Delete(triggerPath);
            }
            catch
            {
                return;
            }

            if (string.IsNullOrWhiteSpace(raw)) return;
            if (EditorUtility.scriptCompilationFailed)
            {
                WriteAbortedDoneFromRequest(raw, "Unity Editor has script compilation errors.", cancelled: false);
                return;
            }
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
            {
                WriteAbortedDoneFromRequest(raw, "Cancelled because unsaved scenes were not saved.", cancelled: true);
                return;
            }
            File.WriteAllText(TempFile(StudioActiveRequestFileName), raw);
            Play(quits: false);
        }

        private static void OnLogMessage(string message, string trace, LogType type)
        {
            if (type == LogType.Exception) _thrown ??= message;
        }

        private static void UnsubscribeActiveLogHandler()
        {
            if (_listeningLogs)
            {
                Application.logMessageReceived -= OnLogMessage;
                _listeningLogs = false;
            }
        }

        private static void EmitAbortedDoneIfNeeded()
        {
            if (!_wroteDone && !string.IsNullOrEmpty(_activeProgressPath))
            {
                _wroteDone = true;
                AppendProgress(_activeProgressPath, RecordedPortServer.Object(
                    ("event", JsonNode.FromString("done")),
                    ("captured", JsonNode.FromLong(0)),
                    ("failed", JsonNode.FromLong(Math.Max(1, _failed))),
                    ("cancelled", JsonNode.FromBool(true)),
                    ("aborted", JsonNode.FromBool(true))), critical: true);
            }
            _activeProgressPath = null;
        }

        internal static void Changed(PlayModeStateChange change)
        {
            // Also when the person stops the run: the code stays loaded, and with it all that is set here.
            if (change == PlayModeStateChange.EnteredEditMode)
            {
                UnsubscribeActiveLogHandler();
                EmitAbortedDoneIfNeeded();
                IsPendingPlayStateValid();
                PlayerPrefs.InMemory = null;
                TacSim.Time.EndPicture();
                AudioListener.volume = 1f;
                UnityEngine.Time.captureDeltaTime = 0f;
            }
            if (change != PlayModeStateChange.EnteredPlayMode || !IsPendingPlayStateValid()) return;
            SessionState.SetBool(Waits, false);
            SessionState.SetString(WaitsUntilUtc, string.Empty);
            // A coroutine needs a component, and one of the test assembly cannot be on an object.
            var host = new GameObject("ScreenRun").AddComponent<LayoutElement>();
            Object.DontDestroyOnLoad(host.gameObject);
            host.StartCoroutine(Guarded(TakeAll()));
        }

        /// <summary>Runs all of it, and leaves the play mode also when something breaks that no picture answers for.</summary>
        private static IEnumerator Guarded(IEnumerator run)
        {
            int code = 1;
            while (true)
            {
                bool goes = false;
                try
                {
                    goes = run.MoveNext();
                    if (!goes) code = _failed > 0 ? 1 : 0;
                }
                catch (Exception problem)
                {
                    Debug.LogException(problem);
                }
                if (!goes) break;
                yield return run.Current;
            }
            UnsubscribeActiveLogHandler();
            EmitAbortedDoneIfNeeded();
            if (SessionState.GetBool(Quits, false)) EditorApplication.Exit(code);
            else EditorApplication.ExitPlaymode();
        }

        private static int _failed;

        internal static (int width, int height)[] ParseSizes(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw)) return Sizes;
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
            return list.Count > 0 ? list.ToArray() : Sizes;
        }

        private sealed class RunRequest
        {
            public string OutDir;
            public string[] Ids;
            public (int width, int height)[] Sizes;
            public bool ExportStudioState;
            public string CancelFile;
        }

        private static RunRequest ResolveRunRequest()
        {
            string stored = string.Empty;
            string activePath = TempFile(StudioActiveRequestFileName);
            if (File.Exists(activePath))
            {
                try
                {
                    stored = File.ReadAllText(activePath);
                    File.Delete(activePath);
                }
                catch { }
            }

            if (!string.IsNullOrWhiteSpace(stored))
            {
                var doc = JsonNode.Parse(stored);
                var ids = doc["ids"].IsArray
                    ? doc["ids"].AsArray().Select(x => x.AsString()).Where(s => !string.IsNullOrWhiteSpace(s)).ToArray()
                    : Array.Empty<string>();
                string sizesRaw = doc["sizes"].IsArray
                    ? string.Join(",", doc["sizes"].AsArray().Select(x => x.AsString()))
                    : doc.Str("sizes");
                string outDir = doc.Str("outDir");
                if (string.IsNullOrWhiteSpace(outDir))
                    outDir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "screens", "unity"));
                return new RunRequest
                {
                    OutDir = outDir,
                    Ids = ids,
                    Sizes = ParseSizes(sizesRaw),
                    ExportStudioState = doc.Bool("studioState", true),
                    CancelFile = doc.Str("cancelFile"),
                };
            }

            string folder = Environment.GetEnvironmentVariable("SCREENS_OUT");
            if (string.IsNullOrEmpty(folder)) folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "screens", "unity"));
            string[] envIds = (Environment.GetEnvironmentVariable("SCREENS_IDS") ?? string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            string envSizes = Environment.GetEnvironmentVariable("SCREENS_SIZES");
            string envStudio = Environment.GetEnvironmentVariable("SCREENS_STUDIO_STATE");
            bool studioState = string.Equals(envStudio, "1", StringComparison.Ordinal)
                               || string.Equals(envStudio, "true", StringComparison.OrdinalIgnoreCase);

            return new RunRequest
            {
                OutDir = folder,
                Ids = envIds,
                Sizes = ParseSizes(envSizes),
                ExportStudioState = studioState,
                CancelFile = Environment.GetEnvironmentVariable("SCREENS_CANCEL_FILE"),
            };
        }

        private static bool IsCancelled(string cancelFile) =>
            !string.IsNullOrWhiteSpace(cancelFile) && File.Exists(cancelFile);

        private static void AppendProgress(string progressPath, JsonNode payload, bool critical = false)
        {
            if (string.IsNullOrEmpty(progressPath)) return;
            string line = payload.ToJson() + "\n";
            int attempts = critical ? 6 : 1;
            for (int i = 0; i < attempts; i++)
            {
                try
                {
                    File.AppendAllText(progressPath, line);
                    return;
                }
                catch
                {
                    if (i + 1 < attempts)
                        System.Threading.Thread.Sleep(50 * (i + 1));
                }
            }
        }

        private static IEnumerator TakeAll()
        {
            RunRequest req = ResolveRunRequest();
            string folder = req.OutDir;
            var wanted = req.Ids.Length == 0
                ? ScreenPictures.All.ToList()
                : req.Ids.Select(id => ScreenPictures.All.FirstOrDefault(p => p.Id == id)).Where(p => p != null).ToList();
            var sizes = req.Sizes;
            Directory.CreateDirectory(folder);

            string progressPath = req.ExportStudioState ? Path.Combine(folder, "progress.jsonl") : null;
            if (progressPath != null) File.Delete(progressPath);
            _activeProgressPath = progressPath;
            _wroteDone = false;

            PlayerPrefs.InMemory = new Dictionary<string, object>();
            AudioListener.volume = 0f;
            UnityEngine.Time.captureDeltaTime = TacSim.Time.PictureFrame;
            PlayModeWindow.SetViewType(PlayModeWindow.PlayModeViewTypes.GameView);
            var catalog = TacSimAssetCatalog.LoadOrDefault();
            bool models = catalog.stationFloorTile != null || catalog.stellarTrooperFemale != null;
            Debug.Log($"[Screens] {wanted.Count} screens ({sizes.Length} size(s)) to {folder}{(models ? string.Empty : ", without the bought models: gray boxes stand in for them")}");

            int totalCaptures = wanted.Count * sizes.Length;
            int completedIndex = 0;
            bool cancelled = false;
            string unityVersion = typeof(Application).GetProperty("unityVersion", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public)?.GetValue(null) as string ?? string.Empty;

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

            foreach (var picture in wanted)
            {
                if (IsCancelled(req.CancelFile))
                {
                    cancelled = true;
                    break;
                }

                _thrown = null;
                var last = SceneManager.GetActiveScene();
                SceneManager.SetActiveScene(SceneManager.CreateScene($"Screen {picture.Id}"));
                yield return SceneManager.UnloadSceneAsync(last);
                yield return Resources.UnloadUnusedAssets();
                Resize(sizes[0]);
                VerticalSliceSceneBuilder.AddLights();
                VerticalSliceSceneBuilder.AddCamera();
                // Chance falls alike in each run: where people stand, and what the stars look like.
                UnityEngine.Random.InitState(2350);

                ScreenStage stage = null;
                string why = Try(() => stage = new ScreenStage(picture));
                foreach (var way in new Action<ScreenStage>[] { null }.Concat(picture.Go))
                {
                    if (why != null || IsCancelled(req.CancelFile)) break;
                    if (way != null) why = Try(() => way(stage));
                    int frames = picture.Go.Length > 0 && way == picture.Go.Last() ? picture.Settle : 60;
                    for (int frame = 0; frame < frames && why == null; frame++)
                    {
                        why = Try(() => stage.Pass(ScreenStage.SettleMs / frames));
                        yield return null;
                    }
                }

                if (IsCancelled(req.CancelFile))
                {
                    if (stage != null) Try(stage.Dispose);
                    cancelled = true;
                    break;
                }

                // Preserve any setup-time exception before clearing per-size exception state
                why ??= _thrown;

                foreach (var size in sizes)
                {
                    if (IsCancelled(req.CancelFile))
                    {
                        cancelled = true;
                        break;
                    }

                    _thrown = null;
                    completedIndex++;
                    string file = $"{picture.Id}@{size.width}x{size.height}.png";
                    string stateFile = req.ExportStudioState ? $"{picture.Id}@{size.width}x{size.height}.state.json" : null;
                    File.Delete(Path.Combine(folder, file));
                    if (stateFile != null) File.Delete(Path.Combine(folder, stateFile));

                    string bad = why;
                    if (bad == null)
                    {
                        Resize(size);
                        for (int frame = 0; frame < LayoutFrames; frame++) yield return null;
                        bad = Try(() =>
                        {
                            stage.CheckPlace(picture);
                            stage.HoldCarets();
                            if (picture.Top != null) stage.Show(picture.Top);
                        });
                        yield return null;
                        yield return new WaitForEndOfFrame();
                        bad ??= Try(() => Write(Path.Combine(folder, file), size)) ?? _thrown;

                        if (bad == null && stateFile != null)
                        {
                            string stateErr = Try(() =>
                            {
                                var snapshot = ScreenStateExporter.Export(stage, picture, size.width, size.height, models);
                                File.WriteAllText(Path.Combine(folder, stateFile), snapshot.ToJson());
                            });
                            if (stateErr != null)
                                Debug.LogWarning($"[Screens] {picture.Id} state export warning: {stateErr}");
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

                    if (!ok) Debug.LogWarning($"[Screens] {picture.Id}@{size.width}x{size.height} failed: {bad}");
                }

                if (stage != null) Try(stage.Dispose);
                if (cancelled) break;
            }

            UnsubscribeActiveLogHandler();
            File.WriteAllText(Path.Combine(folder, "index.json"), RecordedPortServer.Object(
                ("client", JsonNode.FromString("unity")),
                ("models", JsonNode.FromBool(models)),
                ("cancelled", JsonNode.FromBool(cancelled)),
                ("pictures", rows)).ToPrettyJson());

            _failed = rows.AsArray().Count(row => !row.Bool("ok"));
            int succeeded = rows.Count - _failed;
            _wroteDone = true;
            AppendProgress(progressPath, RecordedPortServer.Object(
                ("event", JsonNode.FromString("done")),
                ("captured", JsonNode.FromLong(succeeded)),
                ("failed", JsonNode.FromLong(_failed)),
                ("cancelled", JsonNode.FromBool(cancelled))), critical: true);
            _activeProgressPath = null;

            Debug.Log($"[Screens] {succeeded} of {rows.Count} pictures taken{(cancelled ? " (cancelled)" : string.Empty)}");
        }

        private static void Resize((int width, int height) size) =>
            PlayModeWindow.SetCustomRenderingResolution((uint)size.width, (uint)size.height, "TacSim pictures");

        /// <summary>Null, or why it did not work. A coroutine cannot wait inside a `try`.</summary>
        private static string Try(Action act)
        {
            try
            {
                act();
                return null;
            }
            catch (Exception problem)
            {
                return problem.Message;
            }
        }

        /// <summary>Reads the Game view, as the bug report does. It works at the end of a frame alone.</summary>
        private static void Write(string path, (int width, int height) size)
        {
            if (Screen.width != size.width || Screen.height != size.height)
                throw new InvalidOperationException($"the Game view has {Screen.width}x{Screen.height}, not {size.width}x{size.height}");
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
