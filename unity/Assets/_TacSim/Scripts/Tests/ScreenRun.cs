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
    /// whole client into a new one for each picture, and reads the Game view. `scripts/screens/unity.mjs` starts it.
    /// </summary>
    internal static class ScreenRun
    {
        private const string Waits = "TacSim.Screens.Waits";
        private const string Quits = "TacSim.Screens.Quits";
        /// <summary>The smallest window, which is the board that the screens are designed on, and a wide one of the same height in units.</summary>
        internal static readonly (int width, int height)[] Sizes = { (1600, 900), (2560, 1080) };
        /// <summary>The frames in which the windows are drawn after a new size.</summary>
        internal const int LayoutFrames = 20;

        [MenuItem("TacSim/Take Pictures", priority = 30)]
        private static void TakeFromMenu()
        {
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) Play(quits: false);
        }

        /// <summary>
        /// For `-executeMethod`, with a window: without one Unity draws no Game view. SCREENS_OUT is the folder for the pictures,
        /// and SCREENS_IDS names those to take. The editor closes in the end.
        /// </summary>
        public static void TakeFromCli()
        {
            // A window in the background sleeps until somebody clicks it, and does not call what waits in `delayCall`.
            var wake = typeof(EditorApplication).GetMethod("SignalTick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            if (wake != null) _awake = new System.Threading.Timer(_ => wake.Invoke(null, null), null, 0, 30);
            EditorApplication.update += Start;
        }

        private static System.Threading.Timer _awake;

        private static void Start()
        {
            EditorApplication.update -= Start;
            Play(quits: true);
        }

        private static void Play(bool quits)
        {
            UrpBootstrap.EnsureUrpAssigned();
            EditorSceneManager.NewScene(NewSceneSetup.EmptyScene, NewSceneMode.Single);
            // Not in a field: the editor can load its code anew when it starts to play.
            SessionState.SetBool(Quits, quits);
            SessionState.SetBool(Waits, true);
            EditorApplication.EnterPlaymode();
        }

        [InitializeOnLoadMethod]
        private static void Listen() => EditorApplication.playModeStateChanged += Changed;

        internal static void Changed(PlayModeStateChange change)
        {
            // Also when the person stops the run: the code stays loaded, and with it all that is set here.
            if (change == PlayModeStateChange.EnteredEditMode)
            {
                PlayerPrefs.InMemory = null;
                TacSim.Time.EndPicture();
                AudioListener.volume = 1f;
                UnityEngine.Time.captureDeltaTime = 0f;
            }
            if (change != PlayModeStateChange.EnteredPlayMode || !SessionState.GetBool(Waits, false)) return;
            SessionState.SetBool(Waits, false);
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
            if (SessionState.GetBool(Quits, false)) EditorApplication.Exit(code);
            else EditorApplication.ExitPlaymode();
        }

        private static int _failed;

        private static IEnumerator TakeAll()
        {
            string folder = Environment.GetEnvironmentVariable("SCREENS_OUT");
            if (string.IsNullOrEmpty(folder)) folder = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "screens", "unity"));
            string[] ids = (Environment.GetEnvironmentVariable("SCREENS_IDS") ?? string.Empty).Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            var wanted = ScreenPictures.All.Where(picture => ids.Length == 0 || ids.Contains(picture.Id)).ToList();
            Directory.CreateDirectory(folder);

            PlayerPrefs.InMemory = new Dictionary<string, object>();
            AudioListener.volume = 0f;
            UnityEngine.Time.captureDeltaTime = TacSim.Time.PictureFrame;
            PlayModeWindow.SetViewType(PlayModeWindow.PlayModeViewTypes.GameView);
            var catalog = TacSimAssetCatalog.LoadOrDefault();
            bool models = catalog.stationFloorTile != null || catalog.stellarTrooperFemale != null;
            Debug.Log($"[Screens] {wanted.Count} screens to {folder}{(models ? string.Empty : ", without the bought models: gray boxes stand in for them")}");

            var rows = JsonNode.NewArray();
            string thrown = null;
            void Heard(string message, string trace, LogType type) { if (type == LogType.Exception) thrown ??= message; }
            Application.logMessageReceived += Heard;
            foreach (var picture in wanted)
            {
                thrown = null;
                var last = SceneManager.GetActiveScene();
                SceneManager.SetActiveScene(SceneManager.CreateScene($"Screen {picture.Id}"));
                yield return SceneManager.UnloadSceneAsync(last);
                yield return Resources.UnloadUnusedAssets();
                Resize(Sizes[0]);
                VerticalSliceSceneBuilder.AddLights();
                VerticalSliceSceneBuilder.AddCamera();
                // Chance falls alike in each run: where people stand, and what the stars look like.
                UnityEngine.Random.InitState(2350);

                ScreenStage stage = null;
                string why = Try(() => stage = new ScreenStage(picture));
                foreach (var way in new Action<ScreenStage>[] { null }.Concat(picture.Go))
                {
                    if (why != null) break;
                    if (way != null) why = Try(() => way(stage));
                    int frames = picture.Go.Length > 0 && way == picture.Go.Last() ? picture.Settle : 60;
                    for (int frame = 0; frame < frames && why == null; frame++)
                    {
                        why = Try(() => stage.Pass(ScreenStage.SettleMs / frames));
                        yield return null;
                    }
                }
                foreach (var size in Sizes)
                {
                    string file = $"{picture.Id}@{size.width}x{size.height}.png";
                    File.Delete(Path.Combine(folder, file));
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
                        bad ??= Try(() => Write(Path.Combine(folder, file), size)) ?? thrown;
                    }
                    rows.Add(RecordedPortServer.Object(
                        ("id", JsonNode.FromString(picture.Id)), ("size", JsonNode.FromString($"{size.width}x{size.height}")),
                        ("ok", JsonNode.FromBool(bad == null)),
                        bad == null ? ("file", JsonNode.FromString(file)) : ("why", JsonNode.FromString(bad.Split('\n')[0]))));
                    if (bad != null) Debug.LogWarning($"[Screens] {picture.Id}@{size.width}x{size.height} failed: {bad}");
                }
                if (stage != null) Try(stage.Dispose);
            }
            Application.logMessageReceived -= Heard;
            File.WriteAllText(Path.Combine(folder, "index.json"), RecordedPortServer.Object(
                ("client", JsonNode.FromString("unity")), ("models", JsonNode.FromBool(models)), ("pictures", rows)).ToPrettyJson());
            _failed = rows.AsArray().Count(row => !row.Bool("ok"));
            Debug.Log($"[Screens] {rows.Count - _failed} of {rows.Count} pictures taken");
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
            texture.ReadPixels(new Rect(0f, 0f, size.width, size.height), 0, 0, false);
            byte[] png = ImageConversion.EncodeToPNG(texture);
            Object.DestroyImmediate(texture);
            File.WriteAllBytes(path, png);
        }
    }
}
