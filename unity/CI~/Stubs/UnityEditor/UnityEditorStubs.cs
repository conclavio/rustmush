// Stubs for the `UnityEditor` assembly, which only an editor assembly may reference.
using System;
using System.Collections;
using System.Collections.Generic;

namespace UnityEditor
{
    public sealed class InitializeOnLoadAttribute : Attribute { }
    public sealed class InitializeOnLoadMethodAttribute : Attribute { }
    public sealed class MenuItemAttribute : Attribute
    {
        public int priority;
        public MenuItemAttribute(string itemName) { }
        public MenuItemAttribute(string itemName, bool isValidateFunction) { }
        public MenuItemAttribute(string itemName, bool isValidateFunction, int priority) { this.priority = priority; }
    }

    public static class EditorApplication
    {
        public delegate void CallbackFunction();
        public static CallbackFunction delayCall;
        public static CallbackFunction update;
        public static double timeSinceStartup => 0d;
        public static bool isPlayingOrWillChangePlaymode => false;
        public static event Action<PlayModeStateChange> playModeStateChanged { add { } remove { } }
        public static void EnterPlaymode() { }
        public static void ExitPlaymode() { }
        public static void Exit(int returnValue) { }
    }

    public enum PlayModeStateChange { EnteredEditMode, ExitingEditMode, EnteredPlayMode, ExitingPlayMode }

    public static class SessionState
    {
        public static bool GetBool(string key, bool defaultValue) => defaultValue;
        public static void SetBool(string key, bool value) { }
        public static string GetString(string key, string defaultValue) => defaultValue;
        public static void SetString(string key, string value) { }
    }

    public static class PlayModeWindow
    {
        public enum PlayModeViewTypes { GameView, SimulatorView }
        public static void SetViewType(PlayModeViewTypes type) { }
        public static void SetCustomRenderingResolution(uint width, uint height, string baseName) { }
    }

    public static class EditorPrefs
    {
        public static string GetString(string key, string defaultValue = "") => defaultValue;
        public static void SetString(string key, string value) { }
    }

    public static class ShaderUtil
    {
        public static bool allowAsyncCompilation { get; set; }
    }

    public static class EditorUtility
    {
        public static bool scriptCompilationFailed => false;
        public static void SetDirty(UnityEngine.Object target) { }
        public static void CopySerialized(UnityEngine.Object source, UnityEngine.Object dest) { }
        public static string OpenFolderPanel(string title, string folder, string defaultName) => string.Empty;
        public static string SaveFilePanel(string title, string directory, string defaultName, string extension) => string.Empty;
        public static UnityEngine.Object[] CollectDependencies(UnityEngine.Object[] roots) => roots;
        public static void RevealInFinder(string path) { }
        public static bool DisplayDialog(string title, string message, string ok, string cancel = "") => true;
    }

    public enum BuildTarget
    {
        StandaloneOSX = 2,
        StandaloneWindows64 = 19,
        StandaloneLinux64 = 24
    }

    [Flags]
    public enum BuildOptions
    {
        None = 0,
        Development = 1,
        StrictMode = 512,
        CompressWithLz4 = 4194304
    }

    public struct BuildPlayerOptions
    {
        public string[] scenes { get; set; }
        public string locationPathName { get; set; }
        public BuildTarget target { get; set; }
        public BuildOptions options { get; set; }
        public string[] extraScriptingDefines { get; set; }
    }

    public static class BuildPipeline
    {
        public static Build.Reporting.BuildReport BuildPlayer(BuildPlayerOptions buildPlayerOptions) => new Build.Reporting.BuildReport();
    }

    namespace Build
    {
        public class BuildFailedException : Exception
        {
            public BuildFailedException(string message) : base(message) { }
            public BuildFailedException(Exception innerException) : base(innerException?.Message, innerException) { }
        }

        public interface IOrderedCallback
        {
            int callbackOrder { get; }
        }

        public interface IPreprocessBuildWithReport : IOrderedCallback
        {
            void OnPreprocessBuild(Reporting.BuildReport report);
        }

        namespace Reporting
        {
            public enum BuildResult { Unknown = 0, Succeeded = 1, Failed = 2, Cancelled = 3 }

            public struct BuildSummary
            {
                public BuildResult result;
                public ulong totalSize;
                public TimeSpan totalTime;
                public int totalErrors;
                public int totalWarnings;
                public string outputPath;
            }

            public class BuildReport : UnityEngine.Object
            {
                public BuildSummary summary { get; set; }
            }
        }
    }

    [Flags]
    public enum ImportAssetOptions
    {
        Default = 0,
        ForceUpdate = 1,
        ForceSynchronousImport = 8,
        ImportRecursive = 256
    }

    public static class AssetDatabase
    {
        public delegate void ImportPackageCallback(string packageName);
        public delegate void ImportPackageFailedCallback(string packageName, string errorMessage);
        public static event ImportPackageCallback importPackageCompleted { add { } remove { } }
        public static event ImportPackageCallback importPackageCancelled { add { } remove { } }
        public static event ImportPackageFailedCallback importPackageFailed { add { } remove { } }
        public static T LoadAssetAtPath<T>(string assetPath) where T : UnityEngine.Object => null;
        public static UnityEngine.Object[] LoadAllAssetsAtPath(string assetPath) => Array.Empty<UnityEngine.Object>();
        public static string[] FindAssets(string filter) => Array.Empty<string>();
        public static string GUIDToAssetPath(string guid) => string.Empty;
        public static string GetAssetPath(UnityEngine.Object assetObject) => string.Empty;
        public static void CreateAsset(UnityEngine.Object asset, string path) { }
        public static bool IsValidFolder(string path) => true;
        public static string CreateFolder(string parentFolder, string newFolderName) => string.Empty;
        public static void SaveAssets() { }
        public static void Refresh(ImportAssetOptions options = ImportAssetOptions.Default) { }
    }

    public class AssetImporter : UnityEngine.Object
    {
        public static AssetImporter GetAtPath(string path) => null;
        public void SaveAndReimport() { }
    }

    public enum ModelImporterAnimationType { None = 0, Legacy = 1, Generic = 2, Human = 3 }

    public class ModelImporterClipAnimation
    {
        public string name { get; set; }
        public bool loopTime { get; set; }
        public bool loopPose { get; set; }
        public bool keepOriginalPositionY { get; set; }
        public bool keepOriginalPositionXZ { get; set; }
        public bool keepOriginalOrientation { get; set; }
    }

    public class ModelImporter : AssetImporter
    {
        public ModelImporterAnimationType animationType { get; set; }
        public bool importAnimation { get; set; } = true;
        public ModelImporterClipAnimation[] defaultClipAnimations { get; set; } = Array.Empty<ModelImporterClipAnimation>();
        public ModelImporterClipAnimation[] clipAnimations { get; set; } = Array.Empty<ModelImporterClipAnimation>();
    }

    public enum TextureImporterType { Default, NormalMap, GUI, Sprite, Cursor, Cookie, Lightmap, SingleChannel }
    public enum SpriteImportMode { None, Single, Multiple, Polygon }

    public class TextureImporter : AssetImporter
    {
        public TextureImporterType textureType { get; set; }
        public SpriteImportMode spriteImportMode { get; set; }
        public UnityEngine.Vector4 spriteBorder { get; set; }
        public bool isReadable { get; set; }
    }

    public class SerializedProperty
    {
        public bool isArray => false;
        public int arraySize => 0;
        public string stringValue { get; set; }
        public bool boolValue { get; set; }
        public UnityEngine.Object objectReferenceValue { get; set; }
        public SerializedProperty GetArrayElementAtIndex(int index) => new SerializedProperty();
        public SerializedProperty FindPropertyRelative(string relativePropertyPath) => new SerializedProperty();
    }

    public class SerializedObject
    {
        public SerializedObject(UnityEngine.Object obj) { }
        public SerializedProperty FindProperty(string propertyPath) => new SerializedProperty();
        public bool ApplyModifiedPropertiesWithoutUndo() => true;
    }

    public class EditorBuildSettingsScene
    {
        public EditorBuildSettingsScene(string path, bool enabled) { }
    }

    public static class EditorBuildSettings
    {
        public static EditorBuildSettingsScene[] scenes { get; set; } = Array.Empty<EditorBuildSettingsScene>();
    }

    namespace AssetPackage
    {
        public static class Package
        {
            public static void Import(string packagePath, bool interactive = false) { }
        }
    }

    namespace SceneManagement
    {
        public enum NewSceneSetup { EmptyScene, DefaultGameObjects }
        public enum NewSceneMode { Single, Additive }
        public static class EditorSceneManager
        {
            public static UnityEngine.SceneManagement.Scene NewScene(NewSceneSetup setup, NewSceneMode mode = NewSceneMode.Single) => default;
            public static bool SaveCurrentModifiedScenesIfUserWantsTo() => true;
            public static bool SaveScene(UnityEngine.SceneManagement.Scene scene, string dstScenePath = "") => true;
        }
    }

    namespace Animations
    {
        public enum AnimatorConditionMode { If = 1, IfNot = 2, Greater = 3, Less = 4, Equals = 6, NotEqual = 7 }

        public class AnimatorStateTransition : UnityEngine.Object
        {
            public bool hasExitTime { get; set; }
            public bool canTransitionToSelf { get; set; }
            public float duration { get; set; }
            public void AddCondition(AnimatorConditionMode mode, float threshold, string parameter) { }
        }

        public class AnimatorState : UnityEngine.Object
        {
            public UnityEngine.Motion motion { get; set; }
            public AnimatorStateTransition AddTransition(AnimatorState destinationState) => new AnimatorStateTransition();
        }

        public struct ChildAnimatorState
        {
            public AnimatorState state { get; set; }
            public UnityEngine.Vector3 position { get; set; }
        }

        public class AnimatorStateMachine : UnityEngine.Object
        {
            private readonly List<ChildAnimatorState> _states = new List<ChildAnimatorState>();
            public ChildAnimatorState[] states { get => _states.ToArray(); set { _states.Clear(); if (value != null) _states.AddRange(value); } }
            public AnimatorState defaultState { get; set; }
            public AnimatorState AddState(string name, UnityEngine.Vector3 position)
            {
                var st = new AnimatorState { name = name };
                _states.Add(new ChildAnimatorState { state = st, position = position });
                return st;
            }
            public AnimatorStateTransition AddAnyStateTransition(AnimatorState destinationState) => new AnimatorStateTransition();
        }

        public class AnimatorControllerLayer
        {
            public AnimatorStateMachine stateMachine { get; set; } = new AnimatorStateMachine();
        }

        public class AnimatorController : UnityEngine.RuntimeAnimatorController
        {
            public AnimatorControllerLayer[] layers { get; set; } = new[] { new AnimatorControllerLayer() };
            public static AnimatorController CreateAnimatorControllerAtPath(string path) => new AnimatorController();
            public void AddParameter(string name, UnityEngine.AnimatorControllerParameterType type) { }
        }
    }
}
