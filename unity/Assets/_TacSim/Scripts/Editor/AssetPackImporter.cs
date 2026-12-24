using System;
using System.Collections.Generic;
using System.IO;
using TacSim.Core;
using UnityEditor;
using UnityEngine;

namespace TacSim.Editor
{
    /// <summary>
    /// On-demand menu &amp; CLI importer for optional local commercial 3D asset packs
    /// (kept strictly gitignored outside Assets/_TacSim/ per licensing rules):
    /// 1) Imports Ida Faber characters (Stellar Trooper, Cyberpunk Street Fighter, Techwear Girls, Astra, Celeste)
    /// 2) Imports Vattalus Fenris Frigate, DOTTEAM Heavy Station Kit, MSGDI Space Hulls, Solar System Planet Creator, FORGE3D Effects
    /// 3) Unpacks nested URP shader upgrade .unitypackages
    /// 4) Converts Built-in Standard PBR materials in Heavy Station Kit &amp; MSGDI to Universal Render Pipeline/Lit
    /// 5) Configures Humanoid rigs, refreshes TacSimHumanoid.controller, and populates Resources/TacSimAssetCatalog.asset
    /// </summary>
    public static class AssetPackImporter
    {
        public const string AssetVaultEditorPrefKey = "TacSim.AssetVaultRoot";
        public const string CatalogAssetPath = "Assets/_TacSim/Resources/TacSimAssetCatalog.asset";

        private static readonly string[] CuratedVerticalSlicePackages =
        {
            // Ida Faber Player & Station Cast Characters
            "Ida Faber/3D ModelsCharactersHumanoidsSci-Fi/Stellar Trooper Sci-Fi Characters.unitypackage",
            "Ida Faber/3D ModelsCharactersHumanoidsSci-Fi/Cyberpunk Street Fighter.unitypackage",
            "Ida Faber/3D ModelsCharactersHumanoidsHumans/Techwear Girls.unitypackage",
            "Ida Faber/3D ModelsCharactersHumanoidsSci-Fi/Stellar Girl Astra.unitypackage",
            "Ida Faber/3D ModelsCharactersHumanoidsSci-Fi/Stellar Girl Celeste.unitypackage",

            // Walkable Ship Interior
            "Vattalus Assets/3D ModelsVehiclesSpace/Spaceship with Full Interior Fenris Frigate.unitypackage",

            // Ceres Freeport & Phobos Stickney Station Architecture
            "DOTTEAM/3D ModelsEnvironmentsSci-Fi/Sci-Fi Heavy Station Kit base AUGMENTED.unitypackage",
            "DOTTEAM/3D ModelsEnvironmentsSci-Fi/Sci-Fi Heavy Station Kit hangars AUGMENTED.unitypackage",
            "DOTTEAM/3D ModelsEnvironmentsSci-Fi/Sci-Fi Heavy Station Kit dugout AUGMENTED.unitypackage",

            // Orbital Space Hulls, Corvettes, Berths, Asteroids, Planets & Thruster VFX
            "MSGDI/3D ModelsVehiclesSpace/Spaceship Freighters.unitypackage",
            "MSGDI/3D ModelsVehiclesSpace/Spaceship Shipyards.unitypackage",
            "MSGDI/3D ModelsVehiclesSpace/Spaceship Mining Operation.unitypackage",
            "MSGDI/3D ModelsVehiclesSpace/Spaceship Pirate Fleet Collection I.unitypackage",
            "Galactica Studio/3D ModelsEnvironmentsSci-Fi/Solar System Planet Creator.unitypackage",
            "FORGE3D/Particle Systems/Sci-Fi Effects.unitypackage",

            // Slice 3 & OOC Red vs Blue Arena: Slava Z Rovers, Tanks & Biped Mechs
            "Slava Z/3D ModelsCharactersRobots/Mech Constructor Spiders and Tanks.unitypackage",
            "Slava Z/3D ModelsCharactersRobots/Mech Constructor Light and Medium Robots.unitypackage",
            "Slava Z/3D ModelsVehiclesAir/Sci-Fi Vehicle Constructor.unitypackage",

            // Wave 192+: Sci-Fi 9-Slice UI Interface Packs & Commodity Icons
            // (Devion Games Space Gui Pack + Carbon Concept Space Steel GUI + Kalamona Sci-Fi Icons)
            "Devion Games/Textures MaterialsGUI Skins/Space Gui Pack.unitypackage",
            "Carbon Concept/Textures MaterialsIcons UI/Space Steel GUI.unitypackage",
            "Kalamona/Textures MaterialsIcons UI/Sci-Fi Icons.unitypackage"
        };

        private static readonly string[] NestedUrpUpgradePatterns =
        {
            "URP_StellarGirlAstra",
            "URP_StellarGirlCeleste",
            "VattalusAssets_FenrisFrigate_URP",
            "Sci-Fi Effects 2.3 URP"
        };

        [MenuItem("TacSim/1. Import Vertical Slice Assets (Ida Faber + Station + Ships)", priority = 10)]
        public static void ImportFromMenu()
        {
            string root = ResolveAssetVaultRoot();
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
            {
                string picked = EditorUtility.OpenFolderPanel("Select Local 3D Asset Vault Folder (.unitypackage root)", string.Empty, string.Empty);
                if (string.IsNullOrWhiteSpace(picked) || !Directory.Exists(picked))
                    return;
                EditorPrefs.SetString(AssetVaultEditorPrefKey, picked);
                root = picked;
            }

            RunFullImportPipeline(root);
            EditorUtility.DisplayDialog(
                "TacSim Asset Import Complete",
                "Imported Vertical Slice 1 packs, applied nested URP shader packages, upgraded Standard PBR materials to URP/Lit, and populated TacSimAssetCatalog!\n\nNext: run 'TacSim -> 2. Build Vertical Slice Scene'.",
                "Awesome");
        }

        public static void ImportAllBatch()
        {
            string root = ResolveAssetVaultRoot();
            if (string.IsNullOrEmpty(root) || !Directory.Exists(root))
                throw new DirectoryNotFoundException("Set TACSIM_3D_ASSETS environment variable to your local 3D asset vault before running ImportAllBatch.");
            RunFullImportPipeline(root);
            VerticalSliceSceneBuilder.BuildVerticalSliceScene();
            AssetDatabase.SaveAssets();
        }

        /// <summary>
        /// Batch post-processor invoked after .unitypackage assets are extracted into Assets/:
        /// upgrades Standard materials to URP/Lit, configures Ida Faber Humanoid rigs, builds
        /// TacSimHumanoid.controller, populates TacSimAssetCatalog, and rebuilds VerticalSlice1.unity.
        /// </summary>
        public static void FinalizeImportedAssetsAndRebuildScene()
        {
            SanitizeVendorScriptsForUrp();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);
            UrpBootstrap.EnsureUrpAssigned();
            int upgradedMats = UpgradeStandardMaterialsToUrpLit();
            RepairIdaFaberHairMaterials();
            EnsureIdaFaberHumanoidRigs();
            ConfigureSciFiUiSprites();

            var controller = HumanoidAnimatorBuilder.BuildOrRefreshController();
            var catalog = PopulateOrRefreshCatalog(controller);
            VerticalSliceSceneBuilder.BuildVerticalSliceScene();

            Debug.Log(
                $"[TacSim Batch Finalize] Complete! Upgraded {upgradedMats} materials to URP/Lit | " +
                $"TrooperM={(catalog.stellarTrooperMale != null)} TrooperF={(catalog.stellarTrooperFemale != null)} " +
                $"CyberM={(catalog.cyberStreetFighterMale != null)} CyberF={(catalog.cyberStreetFighterFemale != null)} " +
                $"NPCs={catalog.npcCharacterPrefabs.Count} Fenris={(catalog.fenrisExteriorInteriorPrefab != null)} " +
                $"Dray={(catalog.drayExteriorHullPrefab != null)} Ceres={(catalog.ceresPlanetPrefab != null)}");
        }

        public static string ResolveAssetVaultRoot()
        {
            string env = Environment.GetEnvironmentVariable("TACSIM_3D_ASSETS");
            if (!string.IsNullOrWhiteSpace(env) && Directory.Exists(env))
                return env;
            string saved = EditorPrefs.GetString(AssetVaultEditorPrefKey, string.Empty);
            if (!string.IsNullOrWhiteSpace(saved) && Directory.Exists(saved))
                return saved;
            return string.Empty;
        }

        public static void RunFullImportPipeline(string vaultRoot)
        {
            UrpBootstrap.EnsureUrpAssigned();
            string projectRoot = Path.GetFullPath(Path.Combine(Application.dataPath, ".."));

            int importedCount = 0;
            int extractedAssets = 0;
            foreach (string rel in CuratedVerticalSlicePackages)
            {
                string fullPath = Path.Combine(vaultRoot, rel.Replace('/', Path.DirectorySeparatorChar));
                if (!File.Exists(fullPath))
                {
                    Debug.LogWarning($"[TacSim Importer] Skipping missing package: {fullPath}");
                    continue;
                }
                Debug.Log($"[TacSim Importer] Extracting {rel} synchronously...");
                extractedAssets += UnityPackageArchiveExtractor.ExtractPackageFile(fullPath, projectRoot);
                importedCount++;
            }

            // Unpack nested URP upgrade .unitypackages shipped inside Astra, Celeste, Fenris, and FORGE3D
            // and sanitize duplicate/legacy vendor scripts on disk BEFORE triggering a synchronous AssetDatabase refresh!
            extractedAssets += InstallNestedUrpSubPackages(projectRoot);
            SanitizeVendorScriptsForUrp();
            AssetDatabase.Refresh(ImportAssetOptions.ForceSynchronousImport);

            // Convert Built-in Standard materials (DOTTEAM Heavy Station Kit, MSGDI Space Hulls) to URP/Lit
            int upgradedMats = UpgradeStandardMaterialsToUrpLit();
            RepairIdaFaberHairMaterials();
            EnsureIdaFaberHumanoidRigs();
            ConfigureSciFiUiSprites();

            var controller = HumanoidAnimatorBuilder.BuildOrRefreshController();
            var catalog = PopulateOrRefreshCatalog(controller);
            AssetDatabase.SaveAssets();

            Debug.Log(
                $"[TacSim Importer] Finished! Extracted {importedCount} packs ({extractedAssets} assets), upgraded {upgradedMats} materials to URP/Lit | " +
                $"TrooperM={(catalog.stellarTrooperMale != null)} TrooperF={(catalog.stellarTrooperFemale != null)} " +
                $"CyberM={(catalog.cyberStreetFighterMale != null)} CyberF={(catalog.cyberStreetFighterFemale != null)} " +
                $"NPCs={catalog.npcCharacterPrefabs.Count}.");
        }

        private static void SanitizeVendorScriptsForUrp()
        {
            // 1. Remove Ida Faber's optional demo auto-lightmapper (triggers unwanted GI bakes on every scene open & lacks #if UNITY_EDITOR)
            string autoBakePath = Path.Combine(Application.dataPath, "IdaFaber", "Demo", "S_BakeLight_CanBeDeleted.cs");
            if (File.Exists(autoBakePath))
            {
                File.Delete(autoBakePath);
                if (File.Exists(autoBakePath + ".meta")) File.Delete(autoBakePath + ".meta");
            }

            // 2. Guard Vattalus's legacy Built-in PostProcessing v2 demo camera script when com.unity.postprocessing is absent in URP
            string vattalusPp = Path.Combine(Application.dataPath, "VattalusAssets", "Common", "Scripts", "VattalusPostProcessController.cs");
            if (File.Exists(vattalusPp))
            {
                string src = File.ReadAllText(vattalusPp);
                if (!src.Contains("UNITY_POST_PROCESSING_STACK_V2"))
                {
                    File.WriteAllText(vattalusPp,
                        "using UnityEngine;\n#if UNITY_POST_PROCESSING_STACK_V2\nusing UnityEngine.Rendering.PostProcessing;\n#endif\n" +
                        "public class VattalusPostProcessController : MonoBehaviour {}\n");
                }
            }

            // 3. Deduplicate Slava Z global-namespace Roll_Wheels.cs shipped identically in both Spiders and Vehicles
            string dupRollWheels = Path.Combine(Application.dataPath, "Mech_Constructor_Vehicles", "Scripts", "Roll_Wheels.cs");
            if (File.Exists(dupRollWheels) && File.Exists(Path.Combine(Application.dataPath, "Mech_Constructor_Spiders", "Scripts", "Roll_Wheels.cs")))
            {
                File.Delete(dupRollWheels);
                if (File.Exists(dupRollWheels + ".meta")) File.Delete(dupRollWheels + ".meta");
            }
        }

        private static int InstallNestedUrpSubPackages(string projectRoot)
        {
            string assetsDiskRoot = Application.dataPath;
            if (!Directory.Exists(assetsDiskRoot))
                return 0;

            string tacSimPrefix = Path.GetFullPath(Path.Combine(assetsDiskRoot, "_TacSim"))
                .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            int extracted = 0;
            string[] nestedPackages = Directory.GetFiles(assetsDiskRoot, "*.unitypackage", SearchOption.AllDirectories);
            foreach (string pkgPath in nestedPackages)
            {
                string fullPkgPath = Path.GetFullPath(pkgPath);
                if (fullPkgPath.StartsWith(tacSimPrefix, StringComparison.OrdinalIgnoreCase))
                    continue;
                string fileName = Path.GetFileNameWithoutExtension(pkgPath);
                foreach (string pattern in NestedUrpUpgradePatterns)
                {
                    if (fileName.IndexOf(pattern, StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        Debug.Log($"[TacSim Importer] Extracting nested URP upgrade package synchronously: {fileName}");
                        extracted += UnityPackageArchiveExtractor.ExtractPackageFile(pkgPath, projectRoot);
                        break;
                    }
                }
            }
            return extracted;
        }

        [MenuItem("TacSim/Utilities/Upgrade All Standard Materials to URP Lit", priority = 40)]
        public static int UpgradeStandardMaterialsToUrpLit()
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit");
            if (urpLit == null)
            {
                Debug.LogWarning("[TacSim Importer] Could not find Universal Render Pipeline/Lit shader.");
                return 0;
            }

            string[] matGuids = AssetDatabase.FindAssets("t:Material");
            int converted = 0;

            foreach (string guid in matGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path) || path.StartsWith("Packages/", StringComparison.Ordinal))
                    continue;

                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null || mat.shader == null) continue;

                string shaderName = mat.shader.name;
                bool isBuiltInStandard = shaderName == "Standard" ||
                                         shaderName == "Standard (Specular setup)" ||
                                         shaderName.StartsWith("Legacy Shaders/", StringComparison.Ordinal);
                if (!isBuiltInStandard) continue;

                Texture mainTex = mat.HasProperty("_MainTex") ? mat.GetTexture("_MainTex") : null;
                Vector2 mainScale = mat.HasProperty("_MainTex") ? mat.GetTextureScale("_MainTex") : Vector2.one;
                Vector2 mainOffset = mat.HasProperty("_MainTex") ? mat.GetTextureOffset("_MainTex") : Vector2.zero;
                Color baseColor = mat.HasProperty("_Color") ? mat.GetColor("_Color") : Color.white;
                Texture bumpMap = mat.HasProperty("_BumpMap") ? mat.GetTexture("_BumpMap") : null;
                float bumpScale = mat.HasProperty("_BumpScale") ? mat.GetFloat("_BumpScale") : 1f;
                Texture metalMap = mat.HasProperty("_MetallicGlossMap") ? mat.GetTexture("_MetallicGlossMap") : null;
                float metallic = mat.HasProperty("_Metallic") ? mat.GetFloat("_Metallic") : 0f;
                float smoothness = mat.HasProperty("_Glossiness") ? mat.GetFloat("_Glossiness") : 0.45f;
                Texture occlusion = mat.HasProperty("_OcclusionMap") ? mat.GetTexture("_OcclusionMap") : null;
                bool hadEmission = mat.IsKeywordEnabled("_EMISSION");
                Texture emissionMap = mat.HasProperty("_EmissionMap") ? mat.GetTexture("_EmissionMap") : null;
                Color emissionColor = mat.HasProperty("_EmissionColor") ? mat.GetColor("_EmissionColor") : Color.black;
                float standardMode = mat.HasProperty("_Mode") ? mat.GetFloat("_Mode") : 0f;
                float cutoff = mat.HasProperty("_Cutoff") ? mat.GetFloat("_Cutoff") : 0.5f;
                bool isLegacyTransparent = shaderName.IndexOf("Transparent", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isLegacyCutout = shaderName.IndexOf("Cutout", StringComparison.OrdinalIgnoreCase) >= 0;

                mat.shader = urpLit;
                if (mainTex != null && mat.HasProperty("_BaseMap"))
                {
                    mat.SetTexture("_BaseMap", mainTex);
                    mat.SetTextureScale("_BaseMap", mainScale);
                    mat.SetTextureOffset("_BaseMap", mainOffset);
                }
                if (mat.HasProperty("_BaseColor")) mat.SetColor("_BaseColor", baseColor);
                if (bumpMap != null && mat.HasProperty("_BumpMap"))
                {
                    mat.SetTexture("_BumpMap", bumpMap);
                    mat.EnableKeyword("_NORMALMAP");
                    if (mat.HasProperty("_BumpScale")) mat.SetFloat("_BumpScale", bumpScale);
                }
                if (metalMap != null && mat.HasProperty("_MetallicGlossMap"))
                {
                    mat.SetTexture("_MetallicGlossMap", metalMap);
                    mat.EnableKeyword("_METALLICSPECGLOSSMAP");
                }
                if (mat.HasProperty("_Metallic")) mat.SetFloat("_Metallic", metallic);
                if (mat.HasProperty("_Smoothness")) mat.SetFloat("_Smoothness", smoothness);
                if (occlusion != null && mat.HasProperty("_OcclusionMap"))
                    mat.SetTexture("_OcclusionMap", occlusion);

                // Preserve Standard _Mode (0=Opaque, 1=Cutout, 2=Fade, 3=Transparent) & _Cutoff in URP Lit!
                int modeInt = Mathf.RoundToInt(standardMode);
                if (modeInt == 1 || (modeInt == 0 && isLegacyCutout))
                {
                    if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 0f);
                    if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 1f);
                    if (mat.HasProperty("_Cutoff")) mat.SetFloat("_Cutoff", cutoff);
                    mat.EnableKeyword("_ALPHATEST_ON");
                    mat.DisableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    mat.SetOverrideTag("RenderType", "TransparentCutout");
                    mat.SetInt("_ZWrite", 1);
                    mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.AlphaTest;
                }
                else if (modeInt == 2 || modeInt == 3 || (modeInt == 0 && isLegacyTransparent))
                {
                    bool premul = modeInt == 3;
                    if (mat.HasProperty("_Surface")) mat.SetFloat("_Surface", 1f);
                    if (mat.HasProperty("_Blend")) mat.SetFloat("_Blend", premul ? 1f : 0f);
                    if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 0f);
                    mat.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
                    if (premul) mat.EnableKeyword("_ALPHAPREMULTIPLY_ON");
                    else mat.DisableKeyword("_ALPHAPREMULTIPLY_ON");
                    mat.SetOverrideTag("RenderType", "Transparent");
                    mat.SetInt("_SrcBlend", premul ? (int)UnityEngine.Rendering.BlendMode.One : (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
                    mat.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
                    mat.SetInt("_ZWrite", 0);
                    mat.renderQueue = (int)UnityEngine.Rendering.RenderQueue.Transparent;
                }

                if (hadEmission || emissionMap != null || emissionColor.maxColorComponent > 0.01f)
                {
                    mat.EnableKeyword("_EMISSION");
                    if (emissionMap != null && mat.HasProperty("_EmissionMap"))
                        mat.SetTexture("_EmissionMap", emissionMap);
                    if (mat.HasProperty("_EmissionColor"))
                        mat.SetColor("_EmissionColor", emissionColor);
                }

                EditorUtility.SetDirty(mat);
                converted++;
            }

            if (converted > 0)
                AssetDatabase.SaveAssets();
            return converted;
        }

        private static void RepairIdaFaberHairMaterials()
        {
            string[] matGuids = AssetDatabase.FindAssets("t:Material");
            int repaired = 0;

            foreach (string guid in matGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (string.IsNullOrEmpty(path) ||
                    (path.IndexOf("Ida Faber", StringComparison.OrdinalIgnoreCase) < 0 &&
                     path.IndexOf("IdaFaber", StringComparison.OrdinalIgnoreCase) < 0))
                    continue;

                var mat = AssetDatabase.LoadAssetAtPath<Material>(path);
                if (mat == null || mat.shader == null || !mat.HasProperty("_Basecolor_Map"))
                    continue;

                bool dirty = false;
                Texture cur = mat.GetTexture("_Basecolor_Map");
                if (cur == null || cur.name.IndexOf("Placeholder", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    var so = new SerializedObject(mat);
                    try
                    {
                        var texEnvs = so.FindProperty("m_SavedProperties.m_TexEnvs");
                        Texture replacement = null;
                        if (texEnvs != null && texEnvs.isArray)
                        {
                            for (int i = 0; i < texEnvs.arraySize; i++)
                            {
                                var elem = texEnvs.GetArrayElementAtIndex(i);
                                string key = elem.FindPropertyRelative("first")?.stringValue;
                                if (key == "_BaseColor_Map" || key == "_BaseColorMap" || key == "_BaseMap")
                                {
                                    var texObj = elem.FindPropertyRelative("second.m_Texture")?.objectReferenceValue as Texture;
                                    if (texObj != null && texObj.name.IndexOf("Placeholder", StringComparison.OrdinalIgnoreCase) < 0)
                                    {
                                        replacement = texObj;
                                        break;
                                    }
                                }
                            }
                        }

                        if (replacement != null)
                        {
                            mat.SetTexture("_Basecolor_Map", replacement);
                            dirty = true;
                        }
                    }
                    finally
                    {
                        (so as IDisposable)?.Dispose();
                    }
                }

                if (mat.name.IndexOf("HAIRHAT", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    mat.EnableKeyword("_ALPHATEST_ON");
                    if (mat.HasProperty("_AlphaClip")) mat.SetFloat("_AlphaClip", 1f);
                    if (mat.HasProperty("_AlphaCutoffEnable")) mat.SetFloat("_AlphaCutoffEnable", 1f);
                    if (mat.HasProperty("_Root_Color")) mat.SetColor("_Root_Color", new Color(0.11f, 0.09f, 0.08f, 1f));
                    dirty = true;
                }

                if (dirty)
                {
                    EditorUtility.SetDirty(mat);
                    repaired++;
                }
            }

            if (repaired > 0)
                AssetDatabase.SaveAssets();
        }

        public static void EnsureIdaFaberHumanoidRigs()
        {
            string[] modelGuids = AssetDatabase.FindAssets("t:Model");
            foreach (string guid in modelGuids)
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                string fileName = Path.GetFileNameWithoutExtension(path);
                bool isIdaFaber = path.IndexOf("Ida Faber", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                  path.IndexOf("IdaFaber", StringComparison.OrdinalIgnoreCase) >= 0;
                bool isAuthoredMocapFile = fileName.StartsWith("A_Idle", StringComparison.OrdinalIgnoreCase) ||
                                           fileName.StartsWith("A_Walk", StringComparison.OrdinalIgnoreCase) ||
                                           fileName.StartsWith("A_Run", StringComparison.OrdinalIgnoreCase) ||
                                           fileName.StartsWith("A_Sit", StringComparison.OrdinalIgnoreCase) ||
                                           path.IndexOf("/Mocap/", StringComparison.OrdinalIgnoreCase) >= 0;
                if (!isIdaFaber && !isAuthoredMocapFile)
                    continue;

                var importer = AssetImporter.GetAtPath(path) as ModelImporter;
                if (importer == null)
                    continue;

                bool isLoopingClip = fileName.IndexOf("Idle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     fileName.IndexOf("Walk", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     fileName.IndexOf("Run", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     fileName.IndexOf("Jog", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     fileName.IndexOf("Sprint", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                     fileName.IndexOf("Sit", StringComparison.OrdinalIgnoreCase) >= 0;
                bool needsReimport = false;

                if (importer.animationType != ModelImporterAnimationType.Human)
                {
                    importer.animationType = ModelImporterAnimationType.Human;
                    needsReimport = true;
                }

                if (isLoopingClip && !importer.importAnimation)
                {
                    importer.importAnimation = true;
                    needsReimport = true;
                }

                if (needsReimport)
                    importer.SaveAndReimport();

                if (isLoopingClip)
                {
                    var clips = importer.clipAnimations;
                    if (clips == null || clips.Length == 0)
                        clips = importer.defaultClipAnimations;

                    if (clips != null && clips.Length > 0)
                    {
                        bool loopUpdated = false;
                        for (int i = 0; i < clips.Length; i++)
                        {
                            if (!clips[i].loopTime || !clips[i].loopPose)
                            {
                                clips[i].loopTime = true;
                                clips[i].loopPose = true;
                                clips[i].keepOriginalPositionY = true;
                                clips[i].keepOriginalOrientation = true;
                                loopUpdated = true;
                            }
                        }

                        if (loopUpdated)
                        {
                            importer.clipAnimations = clips;
                            importer.SaveAndReimport();
                        }
                    }
                }
            }
        }

        public static void ConfigureSciFiUiSprites()
        {
            var uiSpriteSpecs = new (string path, Vector4 border)[]
            {
                // Edge-to-edge 9-slice UI sprites (no outer transparent margins or protruding icons)
                ("Assets/Space Gui Pack/Space UI Sliced/Slot 1.png", new Vector4(22f, 22f, 22f, 22f)),
                ("Assets/Space Gui Pack/Space UI Sliced/Slot 2.png", new Vector4(18f, 18f, 18f, 18f)),
                ("Assets/Space Gui Pack/Space UI Sliced/Item Frame.png", new Vector4(16f, 16f, 16f, 16f)),
                ("Assets/Space Gui Pack/Space UI Sliced/Seperator 1.png", new Vector4(10f, 2f, 10f, 2f)),
                ("Assets/Space Gui Pack/Space UI Sliced/Button 3.png", new Vector4(22f, 22f, 22f, 22f)),
                ("Assets/Space Gui Pack/Space UI Sliced/Frame 1.png", new Vector4(14f, 14f, 14f, 14f)),
                ("Assets/Space Gui Pack/Space UI Sliced/Input 2.png", new Vector4(14f, 14f, 14f, 14f)),
                ("Assets/Space Gui Pack/Space UI Sliced/Bar Green.png", new Vector4(12f, 6f, 12f, 6f)),
                ("Assets/CarbonConcept/SpaceSteelUI/PNG/BG/smallPanel_withBG_bg.png", new Vector4(18f, 18f, 18f, 18f)),
                ("Assets/CarbonConcept/SpaceSteelUI/PNG/BG/Panel_bg_noBlack.png", new Vector4(16f, 16f, 16f, 16f)),
                ("Assets/CarbonConcept/SpaceSteelUI/PNG/Misc/IconHolder_big.png", new Vector4(14f, 14f, 14f, 14f)),
                ("Assets/CarbonConcept/SpaceSteelUI/PNG/Misc/iconHolder.png", new Vector4(12f, 12f, 12f, 12f)),
                ("Assets/CarbonConcept/SpaceSteelUI/PNG/Bars/energy_bar.png", new Vector4(12f, 6f, 12f, 6f)),
                ("Assets/CarbonConcept/SpaceSteelUI/PNG/Bars/hp_bar.png", new Vector4(12f, 6f, 12f, 6f)),
                ("Assets/CarbonConcept/SpaceSteelUI/PNG/Bars/greyBar.png", new Vector4(12f, 6f, 12f, 6f)),
            };

            foreach (var spec in uiSpriteSpecs)
            {
                var importer = AssetImporter.GetAtPath(spec.path) as TextureImporter;
                if (importer == null) continue;
                bool dirty = false;
                if (importer.textureType != TextureImporterType.Sprite)
                {
                    importer.textureType = TextureImporterType.Sprite;
                    dirty = true;
                }
                if (importer.spriteImportMode != SpriteImportMode.Single)
                {
                    importer.spriteImportMode = SpriteImportMode.Single;
                    dirty = true;
                }
                if (importer.spriteBorder != spec.border)
                {
                    importer.spriteBorder = spec.border;
                    dirty = true;
                }
                if (!importer.isReadable)
                {
                    importer.isReadable = true;
                    dirty = true;
                }
                if (dirty)
                    importer.SaveAndReimport();
            }

            // Configure Kalamona Sci-Fi Icons (64px) as non-sliced UI Sprites for Vendor & Cargo Inventory rows.
            string[] iconPaths =
            {
                "Assets/SF_Icons/SFI_64/crate02_64.png",
                "Assets/SF_Icons/SFI_64/crate03_64.png",
                "Assets/SF_Icons/SFI_64/crystal_64.png",
                "Assets/SF_Icons/SFI_64/crystal2_64.png",
                "Assets/SF_Icons/SFI_64/thruster_64.png",
                "Assets/SF_Icons/Additional/64/09_backpack_64.png",
                "Assets/SF_Icons/SFI_64/chest01_64.png",
                "Assets/SF_Icons/SFI_64/circuit_64.png",
                "Assets/SF_Icons/SFI_64/processor01_64.png",
                "Assets/SF_Icons/SFI_64/asteroid1_64.png",
                "Assets/SF_Icons/SFI_64/asteroidMining_64.png",
                "Assets/SF_Icons/SFI_64/bombs01_64.png",
                "Assets/SF_Icons/SFI_64/rocket01_64.png",
                "Assets/SF_Icons/SFI_64/turret01_64.png",
                "Assets/SF_Icons/SFI_64/radar_scan01_64.png",
                "Assets/SF_Icons/SFI_64/powerCore_64.png",
                "Assets/SF_Icons/SFI_64/armor01_64.png",
                "Assets/SF_Icons/SFI_64/gadget01_64.png",
            };
            foreach (string iconPath in iconPaths)
            {
                var importer = AssetImporter.GetAtPath(iconPath) as TextureImporter;
                if (importer == null) continue;
                bool dirty = false;
                if (importer.textureType != TextureImporterType.Sprite)
                {
                    importer.textureType = TextureImporterType.Sprite;
                    dirty = true;
                }
                if (importer.spriteImportMode != SpriteImportMode.Single)
                {
                    importer.spriteImportMode = SpriteImportMode.Single;
                    dirty = true;
                }
                if (dirty)
                    importer.SaveAndReimport();
            }
        }

        public static TacSimAssetCatalog PopulateOrRefreshCatalog(RuntimeAnimatorController controller = null)
        {
            EnsureFolder("Assets/_TacSim", "Resources");
            var catalog = AssetDatabase.LoadAssetAtPath<TacSimAssetCatalog>(CatalogAssetPath);
            if (catalog == null)
            {
                catalog = ScriptableObject.CreateInstance<TacSimAssetCatalog>();
                AssetDatabase.CreateAsset(catalog, CatalogAssetPath);
            }

            if (controller == null)
                controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(HumanoidAnimatorBuilder.ControllerPath)
                             ?? HumanoidAnimatorBuilder.BuildOrRefreshController();
            catalog.humanoidAnimator = controller;

            // Player Avatars (Ida Faber Stellar Trooper, Cyberpunk Street Fighter, Astra & Celeste — Techwear Girl kept for NPCs)
            catalog.stellarTrooperMale = LoadFirstExistingPrefab(
                "Assets/Ida Faber/Stellar Trooper/Prefabs/SK_M_TROOPER_01 Variant.prefab",
                "SK_M_TROOPER");
            catalog.stellarTrooperFemale = LoadFirstExistingPrefab(
                "Assets/Ida Faber/Stellar Trooper/Prefabs/SK_F_TROOPER_01 Variant.prefab",
                "SK_F_TROOPER");
            catalog.cyberStreetFighterMale = LoadFirstExistingPrefab(
                "Assets/IdaFaber/Prefabs/Boy/SK_CYBER_SF_M_01 Variant.prefab",
                "SK_CYBER_SF_M");
            catalog.cyberStreetFighterFemale = LoadFirstExistingPrefab(
                "Assets/IdaFaber/Prefabs/Girl/SK_CYBER_SF_F_01 Variant.prefab",
                "SK_CYBER_SF_F");
            catalog.stellarGirlAstra = LoadFirstExistingPrefab(
                "Assets/Ida Faber/Stellar Girl Astra/Prefabs/SK_StellarGirl_01 Variant.prefab",
                "SK_StellarGirl");
            catalog.stellarGirlCeleste = LoadFirstExistingPrefab(
                "Assets/Ida Faber/Stellar Girl Celeste/Prefabs/SK_Celeste_01 Variant.prefab",
                "SK_Celeste");

            // Modular AllPartsTogether master rigs for live 3D Character Customizer
            catalog.stellarTrooperMaleModular = LoadFirstExistingPrefab(
                "Assets/Ida Faber/Stellar Trooper/Prefabs/SK_M_TROOPER_AllPartsTogether Variant.prefab",
                string.Empty);
            catalog.stellarTrooperFemaleModular = LoadFirstExistingPrefab(
                "Assets/Ida Faber/Stellar Trooper/Prefabs/SK_F_TROOPER_AllPartsTogether Variant.prefab",
                string.Empty);
            catalog.cyberStreetFighterMaleModular = LoadFirstExistingPrefab(
                "Assets/IdaFaber/Prefabs/Boy/SK_CYBER_SF_M_AllPartsTogether Variant.prefab",
                string.Empty);
            catalog.cyberStreetFighterFemaleModular = LoadFirstExistingPrefab(
                "Assets/IdaFaber/Prefabs/Girl/SK_CYBER_SF_F_AllPartsTogether Variant.prefab",
                string.Empty);
            catalog.stellarGirlAstraModular = LoadFirstExistingPrefab(
                "Assets/Ida Faber/Stellar Girl Astra/Prefabs/SK_StellarGirl_AllPartsTogether Variant.prefab",
                string.Empty);
            catalog.stellarGirlCelesteModular = LoadFirstExistingPrefab(
                "Assets/Ida Faber/Stellar Girl Celeste/Prefabs/SK_Celeste_AllPartsTogether Variant.prefab",
                string.Empty);

            // Female NPC Cast (Techwear Girls, Stellar Girl Astra, Stellar Girl Celeste — excluding Lingerie & AllPartsTogether masters)
            catalog.npcCharacterPrefabs.Clear();
            CollectMatchingPrefabs(catalog.npcCharacterPrefabs, "SK_TWG_", maxAdded: 3);
            CollectMatchingPrefabs(catalog.npcCharacterPrefabs, "SK_StellarGirl_", maxAdded: 3);
            CollectMatchingPrefabs(catalog.npcCharacterPrefabs, "SK_Celeste_", maxAdded: 3);

            // Male NPC Cast (Cyberpunk SF Boys & Stellar Male Troopers — excluding Lingerie & AllPartsTogether masters)
            catalog.maleNpcCharacterPrefabs.Clear();
            CollectMatchingPrefabs(catalog.maleNpcCharacterPrefabs, "SK_CYBER_SF_M_", maxAdded: 3);
            CollectMatchingPrefabs(catalog.maleNpcCharacterPrefabs, "SK_M_TROOPER_", maxAdded: 3);

            // DOTTEAM Heavy Station Kit (BASE + HANGARS)
            catalog.stationFloorTile = LoadFirstExistingPrefab("Assets/Heavy Station Kit/BASE/Prefabs/Floors/Floor Base 1.prefab", "Floor Base 1");
            catalog.stationWallPanel = LoadFirstExistingPrefab("Assets/Heavy Station Kit/HANGARS/Prefabs/Walls/Wall_1.prefab", "Wall_1");
            catalog.stationWindowWall = LoadFirstExistingPrefab("Assets/Heavy Station Kit/HANGARS/Prefabs/Walls/Wall_2_Win.prefab", "Wall_2_Win");
            catalog.stationDoorFrame = LoadFirstExistingPrefab("Assets/Heavy Station Kit/BASE/Prefabs/Arches/Arche A1.prefab", "Arche A1");
            catalog.stationLockedDoor = LoadFirstExistingPrefab("Assets/Heavy Station Kit/BASE/Prefabs/Doors/B2_Door_Blocked.prefab", "B2_Door_Blocked");
            catalog.stationConsoleProp = LoadFirstExistingPrefab("Assets/Heavy Station Kit/BASE/Prefabs/Equipment/B2_Cons.prefab", "B2_Cons");
            catalog.stationDisplayProp = LoadFirstExistingPrefab("Assets/Heavy Station Kit/BASE/Prefabs/Displays/B2_Disp_TB1.prefab", "B2_Disp_TB1");
            catalog.stationPowerConsoleProp = LoadFirstExistingPrefab("Assets/Heavy Station Kit/BASE/Prefabs/Equipment/B2_Cons_Power.prefab", "B2_Cons_Power");
            catalog.stationCrateProp = LoadFirstExistingPrefab("Assets/Heavy Station Kit/HANGARS/Prefabs/Props/hang_box1.prefab", "hang_box1");
            catalog.stationBarrelProp = LoadFirstExistingPrefab("Assets/Heavy Station Kit/BASE/Prefabs/Props/Barrel1.prefab", "Barrel1");
            catalog.stationBatteryProp = LoadFirstExistingPrefab("Assets/Heavy Station Kit/HANGARS/Prefabs/Props/hang_Battery1.prefab", "hang_Battery1");
            catalog.stationPipeProp = LoadFirstExistingPrefab("Assets/Heavy Station Kit/BASE/Prefabs/Pipeline/B2_Pipe1.prefab", "B2_Pipe1");
            catalog.stationSupportProp = LoadFirstExistingPrefab("Assets/Heavy Station Kit/HANGARS/Prefabs/Supports/Support52.prefab", "Support52");

            // Vattalus Fenris Frigate Interior & URP Ship Props
            catalog.fenrisExteriorInteriorPrefab = LoadFirstExistingPrefab(
                "Assets/VattalusAssets/FenrisFrigate/_URP/Prefabs/Fenris_Exterior+Interior_Prefab.prefab",
                "Fenris_Exterior+Interior");
            catalog.shipAirlockDoorPrefab = LoadFirstExistingPrefab(
                "Assets/VattalusAssets/Common_URP/Prefabs/Doors/AirlockDoor_300cm_01_Skin1_Prefab.prefab",
                "AirlockDoor_300cm");
            catalog.shipBlastDoorPrefab = LoadFirstExistingPrefab(
                "Assets/VattalusAssets/Common_URP/Prefabs/Doors/BlastDoor_300cm_01_Skin1_Prefab.prefab",
                "BlastDoor_300cm");
            catalog.shipHelmSeatPrefab = LoadFirstExistingPrefab(
                "Assets/VattalusAssets/Common_URP/Prefabs/Seats/VA_Seat01_Red_Prefab.prefab",
                "VA_Seat01");
            catalog.shipVentMistPrefab = LoadFirstExistingPrefab(
                "Assets/VattalusAssets/Common/Particles/VentMistParticlesM.prefab",
                "VentMistParticlesM");

            // MSGDI Hulls, Shipyards, Drones, Asteroids + Planet + Thruster Plumes
            catalog.drayExteriorHullPrefab = LoadFirstExistingPrefab(
                "Assets/Freighters/Prefabs/FreighterClassII/Grey/FreighterClassIIGrey.prefab",
                "FreighterClassII");
            catalog.visitingFreighterPrefab = LoadFirstExistingPrefab(
                "Assets/Freighters/Prefabs/FreighterClassIII/Yellow/FreighterClassIIIYellow.prefab",
                "FreighterClassIII");
            catalog.shipyardCradlePrefab = LoadFirstExistingPrefab(
                "Assets/Shipyards/Prefabs/FrigateShipyard/FrigateShipyardGrey.prefab",
                "FrigateShipyard");
            catalog.collectorDronePrefab = LoadFirstExistingPrefab(
                "Assets/MiningOperation/Prefabs/ResourceCollector/ResourceCollectorYellow.prefab",
                "ResourceCollector");
            catalog.ceresPlanetPrefab = LoadFirstExistingPrefab("", "Planet2");
            catalog.thrusterPlumePrefab = LoadFirstExistingPrefab(
                "Assets/VattalusAssets/Common/ThrusterEffects/ThrusterParticles_MainL.prefab",
                "flames_flame_blue");

            catalog.asteroidPrefabs.Clear();
            CollectMatchingPrefabs(catalog.asteroidPrefabs, "Asteroid", maxAdded: 6);

            // Staged Gllow3D Ambient Static Dockworkers (when present in gitignored Assets/Gllow3D/)
            catalog.ambientWorkerModels.Clear();
            catalog.ambientWorkerAlbedos.Clear();
            string[] gllowStems = { "Gllow_DockWorker_01", "Gllow_StationEngineer", "Gllow_ColonyGuard", "Gllow_CorpoFactor" };
            for (int i = 0; i < gllowStems.Length; i++)
            {
                var mdl = AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Gllow3D/{gllowStems[i]}.fbx");
                var tex = AssetDatabase.LoadAssetAtPath<Texture>($"Assets/Gllow3D/{gllowStems[i]}_Albedo.png");
                if (mdl != null)
                {
                    catalog.ambientWorkerModels.Add(mdl);
                    catalog.ambientWorkerAlbedos.Add(tex);
                }
            }

            // A catalog from before may hold these in another order.
            catalog.cyberEyeMaterials.Clear();
            catalog.EnsureEditorCatalogHydrated();
            EditorUtility.SetDirty(catalog);
            AssetDatabase.SaveAssets();
            return catalog;
        }

        private static GameObject LoadFirstExistingPrefab(string exactPath, string searchSubstring)
        {
            if (!string.IsNullOrEmpty(exactPath))
            {
                var direct = AssetDatabase.LoadAssetAtPath<GameObject>(exactPath);
                if (direct != null) return direct;
            }
            if (string.IsNullOrEmpty(searchSubstring)) return null;
            string[] guids = AssetDatabase.FindAssets($"{searchSubstring} t:Prefab");
            foreach (string guid in guids)
            {
                string p = AssetDatabase.GUIDToAssetPath(guid);
                var go = AssetDatabase.LoadAssetAtPath<GameObject>(p);
                if (go != null && TacSimAssetCatalog.IsAppropriateNpcPrefab(go)) return go;
            }
            return null;
        }

        private static void CollectMatchingPrefabs(List<GameObject> target, string substring, int maxAdded = 20)
        {
            int added = 0;
            string[] guids = AssetDatabase.FindAssets($"{substring} t:Prefab");
            Array.Sort(guids, StringComparer.Ordinal);
            foreach (string guid in guids)
            {
                if (added >= maxAdded) break;
                string path = AssetDatabase.GUIDToAssetPath(guid);
                if (path.IndexOf("AllPartsTogether", StringComparison.OrdinalIgnoreCase) >= 0 ||
                    path.IndexOf("Modular", StringComparison.OrdinalIgnoreCase) >= 0)
                    continue;
                var prefab = AssetDatabase.LoadAssetAtPath<GameObject>(path);
                if (TacSimAssetCatalog.IsAppropriateNpcPrefab(prefab) && !target.Contains(prefab))
                {
                    target.Add(prefab);
                    added++;
                }
            }
        }

        private static void EnsureFolder(string parent, string child)
        {
            string full = $"{parent}/{child}";
            if (!AssetDatabase.IsValidFolder(full))
                AssetDatabase.CreateFolder(parent, child);
        }
    }
}
