using System;
using System.Collections.Generic;
using UnityEngine;

namespace TacSim.Core
{
    public enum PlayerAvatarPreset
    {
        StellarTrooperMale = 0,
        StellarTrooperFemale = 1,
        CyberpunkStreetFighterMale = 2,
        CyberpunkStreetFighterFemale = 3,
        StellarGirlAstra = 4,
        StellarGirlCeleste = 5
    }

    /// <summary>
    /// Registry of imported commercial prefabs and generated animators.
    /// Populated automatically by TacSim -> 1. Import Vertical Slice Assets,
    /// while remaining safe (null-tolerant with clean URP fallbacks) before import.
    /// </summary>
    [CreateAssetMenu(fileName = "TacSimAssetCatalog", menuName = "TacSim/Asset Catalog")]
    public sealed class TacSimAssetCatalog : ScriptableObject
    {
        public const string ResourcePath = "TacSimAssetCatalog";

        [Header("Animation")]
        public RuntimeAnimatorController humanoidAnimator;

        [Header("Ida Faber Player Avatars")]
        public GameObject stellarTrooperMale;
        public GameObject stellarTrooperFemale;
        public GameObject cyberStreetFighterMale;
        public GameObject cyberStreetFighterFemale;
        public GameObject stellarGirlAstra;
        public GameObject stellarGirlCeleste;

        [Header("Ida Faber Modular Player Avatars (AllPartsTogether)")]
        public GameObject stellarTrooperMaleModular;
        public GameObject stellarTrooperFemaleModular;
        public GameObject cyberStreetFighterMaleModular;
        public GameObject cyberStreetFighterFemaleModular;
        public GameObject stellarGirlAstraModular;
        public GameObject stellarGirlCelesteModular;

        [Header("Ida Faber Customizer Materials (Populated by AssetPackImporter)")]
        public List<Material> trooperHeadMaterials = new List<Material>();
        public List<Material> trooperHeadDirtyMaterials = new List<Material>();
        public List<Material> trooperBodyMaterials = new List<Material>();
        public List<Material> trooperSuitMaterials = new List<Material>();
        public List<Material> trooperEyeMaterials = new List<Material>();
        public List<Material> cyberHeadMaleMaterials = new List<Material>();
        public List<Material> cyberHeadFemaleMaterials = new List<Material>();
        public List<Material> cyberClothesMaterials = new List<Material>();
        public Material cyberClothesDirtyMaterial;
        public List<Material> cyberEyeMaterials = new List<Material>();
        public List<Material> astraBodyMaterials = new List<Material>();
        public List<Material> astraCostumeMaterials = new List<Material>();
        public List<Material> astraHairMaterials = new List<Material>();
        public List<Material> astraEyeMaterials = new List<Material>();
        public List<Material> celesteHeadMaterials = new List<Material>();
        public List<Material> celesteBodyMaterials = new List<Material>();
        public List<Material> celesteSuitMaterials = new List<Material>();
        public List<Material> celesteClothMaterials = new List<Material>();
        public List<Material> celesteHairMaterials = new List<Material>();
        public List<Material> celesteEyeMaterials = new List<Material>();

        [Header("Ida Faber Station Cast NPCs (Female: Techwear Girls, Astra, Celeste)")]
        public List<GameObject> npcCharacterPrefabs = new List<GameObject>();

        [Header("Ida Faber Station Cast NPCs (Male: Cyberpunk SF Boys, Male Troopers)")]
        public List<GameObject> maleNpcCharacterPrefabs = new List<GameObject>();

        [Header("Gllow3D Ambient Static Dockworkers")]
        public List<GameObject> ambientWorkerModels = new List<GameObject>();
        public List<Texture> ambientWorkerAlbedos = new List<Texture>();

        [Header("DOTTEAM Heavy Station Kit Prefabs")]
        public GameObject stationFloorTile;
        public GameObject stationWallPanel;
        public GameObject stationDoorFrame;
        public GameObject stationLockedDoor;
        public GameObject stationWindowWall;
        public GameObject stationStairModule;
        public GameObject stationConsoleProp;
        public GameObject stationDisplayProp;
        public GameObject stationPowerConsoleProp;
        public GameObject stationCounterProp;
        public GameObject stationCrateProp;
        public GameObject stationBarrelProp;
        public GameObject stationBatteryProp;
        public GameObject stationPipeProp;
        public GameObject stationSupportProp;
        public Texture stationWallAlbedo;
        public Texture stationWallNormal;
        public Texture stationWallMetallic;
        public Texture stationFreightWallAlbedo;
        public Texture stationFreightWallNormal;
        public Texture stationFloorAlbedo;
        public Texture stationFloorNormal;
        public Texture stationFloorMetallic;
        public Texture stationRockAlbedo;
        public Texture stationRockNormal;

        [Header("Vattalus Fenris Ship Interior & URP Props")]
        public GameObject fenrisExteriorInteriorPrefab;
        public GameObject fenrisHologramPrefab;
        public GameObject shipAirlockDoorPrefab;
        public GameObject shipBlastDoorPrefab;
        public GameObject shipHelmSeatPrefab;
        public GameObject shipVentMistPrefab;
        public GameObject crewBunkPrefab;
        public GameObject crewTablePrefab;

        [Header("MSGDI Space Hulls, Berths, Drones & Asteroids")]
        public GameObject drayExteriorHullPrefab;
        public GameObject visitingFreighterPrefab;
        public GameObject shipyardCradlePrefab;
        public GameObject collectorDronePrefab;
        public List<GameObject> asteroidPrefabs = new List<GameObject>();

        [Header("Planets & Thruster VFX")]
        public GameObject ceresPlanetPrefab;
        public GameObject marsPlanetPrefab;
        public GameObject moonPlanetPrefab;
        public Texture2D ceresSurfaceTex;
        public Texture2D marsSurfaceTex;
        public Texture2D moonSurfaceTex;
        public GameObject thrusterPlumePrefab;

        [Header("Slice 2: Zero-G Mining, Corvette & Space Combat VFX")]
        public GameObject corvetteExteriorPrefab;
        public List<GameObject> oreAsteroidPrefabs = new List<GameObject>();
        public GameObject miningContainerPrefab;
        public GameObject miningLaserBeamPrefab;
        public GameObject railgunImpactPrefab;
        public GameObject explosionVfxPrefab;
        public GameObject dugoutWallPanel;

        [Header("Slice 3 & OOC Arena: Rovers, Tanks & Biped Mechs (Slava Z)")]
        public GameObject prospectorRoverPrefab;
        public GameObject escortVehiclePrefab;
        public GameObject lineTankPrefab;
        public GameObject heavyTankPrefab;
        public GameObject tankTurretSinglePrefab;
        public GameObject tankTurretTwinPrefab;
        public GameObject bipedMechPrefab;
        public GameObject bipedCockpitPrefab;
        public GameObject bipedCannonPrefab;
        public GameObject scoutWalkerPrefab;
        public Texture spidersRedAlbedo;
        public Texture spidersBlueAlbedo;
        public Texture ltMedRedAlbedo;
        public Texture ltMedBlueAlbedo;

        [Header("Sci-Fi UI Chrome Sprites (Space Gui Pack / Space Steel GUI)")]
        public Sprite uiPanelSprite;
        public Sprite uiCardSprite;
        public Sprite uiButtonSprite;
        public Sprite uiButtonAccentSprite;
        public Sprite uiSlotSprite;
        public Sprite uiInputSprite;
        public Sprite uiBarFillSprite;
        public Sprite uiItemFrameSprite;
        public Sprite uiIconHolderSprite;

        [Header("Commodity & Inventory Icons (Kalamona Sci-Fi Icons)")]
        public Sprite iconMetals;
        public Sprite iconVolatiles;
        public Sprite iconAlloys;
        public Sprite iconIndustrialParts;
        public Sprite iconPropellant;
        public Sprite iconProvisions;
        public Sprite iconElectronics;
        public Sprite iconCarbon;
        public Sprite iconOre;
        public Sprite iconStrategicOre;
        public Sprite iconMunitions;
        public Sprite iconWeaponPart;
        public Sprite iconSensorPart;
        public Sprite iconPowerPart;

        public GameObject GetPlayerPrefab(PlayerAvatarPreset preset)
        {
            switch (preset)
            {
                case PlayerAvatarPreset.StellarTrooperMale:
                    return stellarTrooperMale != null ? stellarTrooperMale : FirstNonNullPlayer();
                case PlayerAvatarPreset.StellarTrooperFemale:
                    return stellarTrooperFemale != null ? stellarTrooperFemale : FirstNonNullPlayer();
                case PlayerAvatarPreset.CyberpunkStreetFighterMale:
                    return cyberStreetFighterMale != null ? cyberStreetFighterMale : FirstNonNullPlayer();
                case PlayerAvatarPreset.CyberpunkStreetFighterFemale:
                    return cyberStreetFighterFemale != null ? cyberStreetFighterFemale : FirstNonNullPlayer();
                case PlayerAvatarPreset.StellarGirlAstra:
                    return stellarGirlAstra != null ? stellarGirlAstra : FirstNonNullPlayer();
                case PlayerAvatarPreset.StellarGirlCeleste:
                    return stellarGirlCeleste != null ? stellarGirlCeleste : FirstNonNullPlayer();
                default:
                    return FirstNonNullPlayer();
            }
        }

        public GameObject GetModularPlayerPrefab(PlayerAvatarPreset preset)
        {
            GameObject modular = null;
            switch (preset)
            {
                case PlayerAvatarPreset.StellarTrooperMale: modular = stellarTrooperMaleModular; break;
                case PlayerAvatarPreset.StellarTrooperFemale: modular = stellarTrooperFemaleModular; break;
                case PlayerAvatarPreset.CyberpunkStreetFighterMale: modular = cyberStreetFighterMaleModular; break;
                case PlayerAvatarPreset.CyberpunkStreetFighterFemale: modular = cyberStreetFighterFemaleModular; break;
                case PlayerAvatarPreset.StellarGirlAstra: modular = stellarGirlAstraModular; break;
                case PlayerAvatarPreset.StellarGirlCeleste: modular = stellarGirlCelesteModular; break;
            }
            return modular != null ? modular : GetPlayerPrefab(preset);
        }

        private GameObject FirstNonNullPlayer()
        {
            if (stellarTrooperMale != null) return stellarTrooperMale;
            if (stellarTrooperFemale != null) return stellarTrooperFemale;
            if (cyberStreetFighterMale != null) return cyberStreetFighterMale;
            if (cyberStreetFighterFemale != null) return cyberStreetFighterFemale;
            if (stellarGirlAstra != null) return stellarGirlAstra;
            if (stellarGirlCeleste != null) return stellarGirlCeleste;
            return null;
        }

        public GameObject GetNpcPrefabForKey(string stableKey, bool isMale = false)
        {
            List<GameObject> pool = isMale && maleNpcCharacterPrefabs != null && maleNpcCharacterPrefabs.Count > 0
                ? maleNpcCharacterPrefabs
                : npcCharacterPrefabs;

            if (pool == null || pool.Count == 0)
                return isMale ? FirstNonNullMaleFallback() : null;

            int validCount = 0;
            for (int i = 0; i < pool.Count; i++)
            {
                if (IsAppropriateNpcPrefab(pool[i])) validCount++;
            }
            if (validCount == 0)
                return isMale ? FirstNonNullMaleFallback() : null;

            uint hash = 2166136261u;
            if (!string.IsNullOrEmpty(stableKey))
            {
                for (int i = 0; i < stableKey.Length; i++)
                {
                    hash ^= stableKey[i];
                    hash *= 16777619u;
                }
            }
            int pick = (int)(hash % (uint)validCount);
            int seen = 0;
            for (int i = 0; i < pool.Count; i++)
            {
                if (!IsAppropriateNpcPrefab(pool[i])) continue;
                if (seen == pick) return pool[i];
                seen++;
            }
            return isMale ? FirstNonNullMaleFallback() : null;
        }

        private GameObject FirstNonNullMaleFallback()
        {
            if (cyberStreetFighterMale != null) return cyberStreetFighterMale;
            if (stellarTrooperMale != null) return stellarTrooperMale;
            return null;
        }

        public static bool IsAppropriateNpcPrefab(GameObject prefab)
        {
            if (prefab == null) return false;
            string n = prefab.name;
            return n.IndexOf("Lingerie", StringComparison.OrdinalIgnoreCase) < 0 &&
                   n.IndexOf("Underwear", StringComparison.OrdinalIgnoreCase) < 0 &&
                   n.IndexOf("Nude", StringComparison.OrdinalIgnoreCase) < 0;
        }

        /// <summary>
        /// In the Unity Editor, automatically populates any newly added Slice 1B/1C asset slots
        /// from imported packages on disk so entering Play Mode immediately renders full commercial dressing.
        /// </summary>
        public void EnsureEditorCatalogHydrated()
        {
#if UNITY_EDITOR
            stationFloorTile = LoadIfNull(stationFloorTile, "Assets/Heavy Station Kit/BASE/Prefabs/Floors/Floor Base 1.prefab");
            stationWallPanel = LoadIfNull(stationWallPanel, "Assets/Heavy Station Kit/HANGARS/Prefabs/Walls/Wall_1.prefab");
            stationWindowWall = LoadIfNull(stationWindowWall, "Assets/Heavy Station Kit/HANGARS/Prefabs/Walls/Wall_2_Win.prefab");
            stationDoorFrame = LoadIfNull(stationDoorFrame, "Assets/Heavy Station Kit/BASE/Prefabs/Arches/Arche A1.prefab");
            stationLockedDoor = LoadIfNull(stationLockedDoor, "Assets/Heavy Station Kit/BASE/Prefabs/Doors/B2_Door_Blocked.prefab");
            stationConsoleProp = LoadIfNull(stationConsoleProp, "Assets/Heavy Station Kit/BASE/Prefabs/Equipment/B2_Cons.prefab");
            stationDisplayProp = LoadIfNull(stationDisplayProp, "Assets/Heavy Station Kit/BASE/Prefabs/Displays/B2_Disp_TB1.prefab");
            stationPowerConsoleProp = LoadIfNull(stationPowerConsoleProp, "Assets/Heavy Station Kit/BASE/Prefabs/Equipment/B2_Cons_Power.prefab");
            stationCrateProp = LoadIfNull(stationCrateProp, "Assets/Heavy Station Kit/HANGARS/Prefabs/Props/hang_box1.prefab");
            stationBarrelProp = LoadIfNull(stationBarrelProp, "Assets/Heavy Station Kit/BASE/Prefabs/Props/Barrel1.prefab");
            stationBatteryProp = LoadIfNull(stationBatteryProp, "Assets/Heavy Station Kit/HANGARS/Prefabs/Props/hang_Battery1.prefab");
            stationPipeProp = LoadIfNull(stationPipeProp, "Assets/Heavy Station Kit/BASE/Prefabs/Pipeline/B2_Pipe1.prefab");
            stationSupportProp = LoadIfNull(stationSupportProp, "Assets/Heavy Station Kit/HANGARS/Prefabs/Supports/Support52.prefab");

            if (stationWallAlbedo == null)
                stationWallAlbedo = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture>("Assets/Heavy Station Kit/BASE/Textures/Walls/B2_Walls0_A.png");
            if (stationWallNormal == null)
                stationWallNormal = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture>("Assets/Heavy Station Kit/BASE/Textures/Walls/B2_Walls0_N.png");
            if (stationWallMetallic == null)
                stationWallMetallic = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture>("Assets/Heavy Station Kit/BASE/Textures/Walls/B2_Walls0_M.tga");
            if (stationFreightWallAlbedo == null)
                stationFreightWallAlbedo = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture>("Assets/Heavy Station Kit/BASE/Textures/Walls/B2_Walls2_A.png");
            if (stationFreightWallNormal == null)
                stationFreightWallNormal = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture>("Assets/Heavy Station Kit/BASE/Textures/Walls/B2_Walls2_N.png");
            if (stationFloorAlbedo == null)
                stationFloorAlbedo = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture>("Assets/Heavy Station Kit/BASE/Textures/Floors/B2_Floors_A.png");
            if (stationFloorNormal == null)
                stationFloorNormal = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture>("Assets/Heavy Station Kit/BASE/Textures/Floors/B2_Floors_N.png");
            if (stationFloorMetallic == null)
                stationFloorMetallic = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture>("Assets/Heavy Station Kit/BASE/Textures/Floors/B2_Floors_M.tga");
            if (stationRockAlbedo == null)
                stationRockAlbedo = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture>("Assets/Heavy Station Kit/BASE/Textures/Ground/2K-ground_12_basecolor.png");
            if (stationRockNormal == null)
                stationRockNormal = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture>("Assets/Heavy Station Kit/BASE/Textures/Ground/2K-ground_12_normal.png");

            fenrisExteriorInteriorPrefab = LoadIfNull(fenrisExteriorInteriorPrefab, "Assets/VattalusAssets/FenrisFrigate/_URP/Prefabs/Fenris_Exterior+Interior_Prefab.prefab");
            shipAirlockDoorPrefab = LoadIfNull(shipAirlockDoorPrefab, "Assets/VattalusAssets/Common_URP/Prefabs/Doors/AirlockDoor_300cm_01_Skin1_Prefab.prefab");
            shipBlastDoorPrefab = LoadIfNull(shipBlastDoorPrefab, "Assets/VattalusAssets/Common_URP/Prefabs/Doors/BlastDoor_300cm_01_Skin1_Prefab.prefab");
            shipHelmSeatPrefab = LoadIfNull(shipHelmSeatPrefab, "Assets/VattalusAssets/Common_URP/Prefabs/Seats/VA_Seat01_Red_Prefab.prefab");
            shipVentMistPrefab = LoadIfNull(shipVentMistPrefab, "Assets/VattalusAssets/Common/Particles/VentMistParticlesM.prefab");

            drayExteriorHullPrefab = LoadIfNull(drayExteriorHullPrefab, "Assets/Freighters/Prefabs/FreighterClassII/Grey/FreighterClassIIGrey.prefab");
            visitingFreighterPrefab = LoadIfNull(visitingFreighterPrefab, "Assets/Freighters/Prefabs/FreighterClassIII/Yellow/FreighterClassIIIYellow.prefab");
            shipyardCradlePrefab = LoadIfNull(shipyardCradlePrefab, "Assets/Shipyards/Prefabs/FrigateShipyard/FrigateShipyardGrey.prefab");
            collectorDronePrefab = LoadIfNull(collectorDronePrefab, "Assets/MiningOperation/Prefabs/ResourceCollector/ResourceCollectorYellow.prefab");
            thrusterPlumePrefab = LoadIfNull(thrusterPlumePrefab, "Assets/VattalusAssets/Common/ThrusterEffects/ThrusterParticles_MainL.prefab");
            thrusterPlumePrefab = LoadIfNull(thrusterPlumePrefab, "Assets/FORGE3D/Sci-Fi Effects/Effects/Flames/flames_flame_blue.prefab");

            // Slice 2: Zero-G Mining, Corvette & Space Combat VFX
            corvetteExteriorPrefab = LoadIfNull(corvetteExteriorPrefab, "Assets/PirateFleetMegaPackI/Prefabs/HammerheadClassPirateFrigate/Grey/HammerheadClassPirateFrigateGrey.prefab");
            miningContainerPrefab = LoadIfNull(miningContainerPrefab, "Assets/MiningOperation/Prefabs/ResourceContainerMediumMasterPrefab.prefab");
            miningLaserBeamPrefab = LoadIfNull(miningLaserBeamPrefab, "Assets/Mech_Constructor_Spiders/Prefabs/FX_Laser_Ray.prefab");
            explosionVfxPrefab = LoadIfNull(explosionVfxPrefab, "Assets/FORGE3D/Sci-Fi Effects/Effects/Explosions/Explosion_001.prefab");

            if (oreAsteroidPrefabs == null) oreAsteroidPrefabs = new List<GameObject>();
            if (oreAsteroidPrefabs.Count == 0)
            {
                string[] orePaths =
                {
                    "Assets/MiningOperation/Prefabs/Asteroids/Asteroid1Resource.prefab",
                    "Assets/MiningOperation/Prefabs/Asteroids/Asteroid2Resource.prefab",
                    "Assets/MiningOperation/Prefabs/Asteroids/Asteroid3Resource.prefab"
                };
                for (int i = 0; i < orePaths.Length; i++)
                {
                    var go = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(orePaths[i]);
                    if (go != null) oreAsteroidPrefabs.Add(go);
                }
            }

            // Slice 3 & OOC Arena: Slava Z Rovers, Tanks, Biped Mechs & Red/Blue Squadron Liveries
            prospectorRoverPrefab = LoadIfNull(prospectorRoverPrefab, "Assets/Mech_Constructor_Vehicles/Prefabs/X_Demo_Units/Bug_Rover.prefab");
            escortVehiclePrefab = LoadIfNull(escortVehiclePrefab, "Assets/Mech_Constructor_Vehicles/Prefabs/X_Demo_Units/Quad_Police.prefab");
            lineTankPrefab = LoadIfNull(lineTankPrefab, "Assets/Mech_Constructor_Spiders/Prefabs/Tanks/Chassis_Tank_Lvl2.prefab");
            heavyTankPrefab = LoadIfNull(heavyTankPrefab, "Assets/Mech_Constructor_Spiders/Prefabs/Tanks/Chassis_Tank_Lvl3.prefab");
            tankTurretSinglePrefab = LoadIfNull(tankTurretSinglePrefab, "Assets/Mech_Constructor_Spiders/Prefabs/Cockpit_Gun.prefab");
            tankTurretTwinPrefab = LoadIfNull(tankTurretTwinPrefab, "Assets/Mech_Constructor_Spiders/Prefabs/Cockpit_Gun_2x.prefab");
            bipedMechPrefab = LoadIfNull(bipedMechPrefab, "Assets/Mech_Constructor_LtMed/Prefabs/Legs_Med.prefab");
            bipedCockpitPrefab = LoadIfNull(bipedCockpitPrefab, "Assets/Mech_Constructor_LtMed/Prefabs/Cockpit_fox.prefab");
            bipedCannonPrefab = LoadIfNull(bipedCannonPrefab, "Assets/Mech_Constructor_LtMed/Prefabs/Weapon_cannon_lvl3.prefab");
            scoutWalkerPrefab = LoadIfNull(scoutWalkerPrefab, "Assets/Mech_Constructor_Spiders/Prefabs/Legs_Spider_Lt.prefab");

            if (spidersRedAlbedo == null)
                spidersRedAlbedo = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture>("Assets/Mech_Constructor_Spiders/Materials/MC_Spiders_Diffuse_Red.png");
            if (spidersBlueAlbedo == null)
                spidersBlueAlbedo = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture>("Assets/Mech_Constructor_Spiders/Materials/MC_Spiders_Diffuse_Blue.png");
            if (ltMedRedAlbedo == null)
                ltMedRedAlbedo = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture>("Assets/Mech_Constructor_LtMed/Materials/MC_LtMed_Diffuse_Red.png");
            if (ltMedBlueAlbedo == null)
                ltMedBlueAlbedo = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture>("Assets/Mech_Constructor_LtMed/Materials/MC_LtMed_Diffuse_Blue.png");

            if (maleNpcCharacterPrefabs == null) maleNpcCharacterPrefabs = new List<GameObject>();
            if (maleNpcCharacterPrefabs.Count == 0)
            {
                string[] malePaths =
                {
                    "Assets/IdaFaber/Prefabs/Boy/SK_CYBER_SF_M_01 Variant.prefab",
                    "Assets/IdaFaber/Prefabs/Boy/SK_CYBER_SF_M_02 Variant.prefab",
                    "Assets/IdaFaber/Prefabs/Boy/SK_CYBER_SF_M_03 Variant.prefab",
                    "Assets/IdaFaber/Prefabs/Boy/SK_CYBER_SF_M_04 Variant.prefab",
                    "Assets/Ida Faber/Stellar Trooper/Prefabs/SK_M_TROOPER_01 Variant.prefab",
                    "Assets/Ida Faber/Stellar Trooper/Prefabs/SK_M_TROOPER_02 Variant.prefab",
                    "Assets/Ida Faber/Stellar Trooper/Prefabs/SK_M_TROOPER_03 Variant.prefab"
                };
                for (int i = 0; i < malePaths.Length; i++)
                {
                    var go = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(malePaths[i]);
                    if (IsAppropriateNpcPrefab(go) && !maleNpcCharacterPrefabs.Contains(go))
                        maleNpcCharacterPrefabs.Add(go);
                }
            }

            if (ambientWorkerModels == null) ambientWorkerModels = new List<GameObject>();
            if (ambientWorkerAlbedos == null) ambientWorkerAlbedos = new List<Texture>();
            if (ambientWorkerModels.Count == 0)
            {
                string[] gllowStems = { "Gllow_DockWorker_01", "Gllow_StationEngineer", "Gllow_ColonyGuard", "Gllow_CorpoFactor" };
                for (int i = 0; i < gllowStems.Length; i++)
                {
                    var mdl = UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>($"Assets/Gllow3D/{gllowStems[i]}.fbx");
                    var tex = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture>($"Assets/Gllow3D/{gllowStems[i]}_Albedo.png");
                    if (mdl != null)
                    {
                        ambientWorkerModels.Add(mdl);
                        ambientWorkerAlbedos.Add(tex);
                    }
                }
            }

            // Crew compartment furniture (Heavy Station Kit Dugout) & URP planet albedo textures
            crewBunkPrefab = LoadIfNull(crewBunkPrefab, "Assets/Heavy Station Kit/DUGOUT/Prefabs/Type S Props/DSP_II_Bed.prefab");
            crewTablePrefab = LoadIfNull(crewTablePrefab, "Assets/Heavy Station Kit/DUGOUT/Prefabs/Type S Props/DSP_II_Table_1.prefab");
            if (ceresSurfaceTex == null)
                ceresSurfaceTex = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Solar System Planets/Texturemap/Dwarf Planets/Ceres_Tex.png");
            if (marsSurfaceTex == null)
                marsSurfaceTex = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Solar System Planets/Texturemap/Solar System/Mars_Tex.png");
            if (moonSurfaceTex == null)
                moonSurfaceTex = UnityEditor.AssetDatabase.LoadAssetAtPath<Texture2D>("Assets/Solar System Planets/Texturemap/Solar System/Moon_Tex.png");

            // Wave 192 / 195: Edge-to-edge 9-slice Sci-Fi UI sprites (zero transparent outer padding or protruding icons)
            uiPanelSprite = LoadPreferredSprite(uiPanelSprite,
                "Assets/Space Gui Pack/Space UI Sliced/Slot 1.png",
                "Assets/CarbonConcept/SpaceSteelUI/PNG/BG/smallPanel_withBG_bg.png");
            uiCardSprite = LoadPreferredSprite(uiCardSprite,
                "Assets/CarbonConcept/SpaceSteelUI/PNG/BG/smallPanel_withBG_bg.png",
                "Assets/Space Gui Pack/Space UI Sliced/Slot 1.png");
            uiButtonSprite = LoadPreferredSprite(uiButtonSprite,
                "Assets/Space Gui Pack/Space UI Sliced/Button 3.png",
                "Assets/Space Gui Pack/Space UI Sliced/Frame 1.png");
            uiButtonAccentSprite = LoadPreferredSprite(uiButtonAccentSprite,
                "Assets/Space Gui Pack/Space UI Sliced/Button 3.png",
                "Assets/Space Gui Pack/Space UI Sliced/Frame 1.png");
            uiSlotSprite = LoadPreferredSprite(uiSlotSprite,
                "Assets/Space Gui Pack/Space UI Sliced/Frame 1.png",
                "Assets/Space Gui Pack/Space UI Sliced/Slot 1.png");
            uiInputSprite = LoadPreferredSprite(uiInputSprite,
                "Assets/Space Gui Pack/Space UI Sliced/Input 2.png",
                "Assets/CarbonConcept/SpaceSteelUI/PNG/BG/Panel_bg_noBlack.png");
            uiBarFillSprite = LoadPreferredSprite(uiBarFillSprite,
                "Assets/CarbonConcept/SpaceSteelUI/PNG/Bars/energy_bar.png",
                "Assets/Space Gui Pack/Space UI Sliced/Bar Green.png");
            uiItemFrameSprite = LoadPreferredSprite(uiItemFrameSprite,
                "Assets/Space Gui Pack/Space UI Sliced/Item Frame.png",
                "Assets/Space Gui Pack/Space UI Sliced/Slot 2.png");
            uiIconHolderSprite = LoadPreferredSprite(uiIconHolderSprite,
                "Assets/CarbonConcept/SpaceSteelUI/PNG/Misc/iconHolder.png",
                "Assets/CarbonConcept/SpaceSteelUI/PNG/Misc/IconHolder_big.png");

            iconMetals = LoadPreferredSprite(iconMetals,
                "Assets/SF_Icons/SFI_64/crate02_64.png",
                "Assets/SF_Icons/SFI_64/crate03_64.png");
            iconVolatiles = LoadPreferredSprite(iconVolatiles,
                "Assets/SF_Icons/SFI_64/crystal_64.png",
                "Assets/SF_Icons/SFI_64/crystal2_64.png");
            iconAlloys = LoadPreferredSprite(iconAlloys,
                "Assets/SF_Icons/SFI_64/armor01_64.png",
                "Assets/SF_Icons/SFI_64/crate03_64.png");
            iconIndustrialParts = LoadPreferredSprite(iconIndustrialParts,
                "Assets/SF_Icons/SFI_64/gadget01_64.png",
                "Assets/SF_Icons/SFI_64/crate03_64.png");
            iconPropellant = LoadPreferredSprite(iconPropellant,
                "Assets/SF_Icons/SFI_64/thruster_64.png",
                "Assets/SF_Icons/SFI_64/powerCore_64.png");
            iconProvisions = LoadPreferredSprite(iconProvisions,
                "Assets/SF_Icons/Additional/64/09_backpack_64.png",
                "Assets/SF_Icons/SFI_64/chest01_64.png");
            iconElectronics = LoadPreferredSprite(iconElectronics,
                "Assets/SF_Icons/SFI_64/circuit_64.png",
                "Assets/SF_Icons/SFI_64/processor01_64.png");
            iconCarbon = LoadPreferredSprite(iconCarbon,
                "Assets/SF_Icons/SFI_64/crate03_64.png",
                "Assets/SF_Icons/SFI_64/asteroid1_64.png");
            iconOre = LoadPreferredSprite(iconOre,
                "Assets/SF_Icons/SFI_64/asteroidMining_64.png",
                "Assets/SF_Icons/SFI_64/asteroid1_64.png");
            iconStrategicOre = LoadPreferredSprite(iconStrategicOre,
                "Assets/SF_Icons/SFI_64/crystal2_64.png",
                "Assets/SF_Icons/SFI_64/crystal_64.png");
            iconMunitions = LoadPreferredSprite(iconMunitions,
                "Assets/SF_Icons/SFI_64/rocket01_64.png",
                "Assets/SF_Icons/SFI_64/bombs01_64.png");
            iconWeaponPart = LoadPreferredSprite(iconWeaponPart,
                "Assets/SF_Icons/SFI_64/turret01_64.png",
                "Assets/SF_Icons/SFI_64/rocket01_64.png");
            iconSensorPart = LoadPreferredSprite(iconSensorPart,
                "Assets/SF_Icons/SFI_64/radar_scan01_64.png",
                "Assets/SF_Icons/SFI_64/processor01_64.png");
            iconPowerPart = LoadPreferredSprite(iconPowerPart,
                "Assets/SF_Icons/SFI_64/powerCore_64.png",
                "Assets/SF_Icons/SFI_64/thruster_64.png");

            // Wave N: Playable Astra/Celeste + 6 Modular AllPartsTogether Rigs & Customizer Material Palettes
            stellarGirlAstra = LoadIfNull(stellarGirlAstra, "Assets/Ida Faber/Stellar Girl Astra/Prefabs/SK_StellarGirl_01 Variant.prefab");
            stellarGirlCeleste = LoadIfNull(stellarGirlCeleste, "Assets/Ida Faber/Stellar Girl Celeste/Prefabs/SK_Celeste_01 Variant.prefab");
            stellarTrooperMaleModular = LoadIfNull(stellarTrooperMaleModular, "Assets/Ida Faber/Stellar Trooper/Prefabs/SK_M_TROOPER_AllPartsTogether Variant.prefab");
            stellarTrooperFemaleModular = LoadIfNull(stellarTrooperFemaleModular, "Assets/Ida Faber/Stellar Trooper/Prefabs/SK_F_TROOPER_AllPartsTogether Variant.prefab");
            cyberStreetFighterMaleModular = LoadIfNull(cyberStreetFighterMaleModular, "Assets/IdaFaber/Prefabs/Boy/SK_CYBER_SF_M_AllPartsTogether Variant.prefab");
            cyberStreetFighterFemaleModular = LoadIfNull(cyberStreetFighterFemaleModular, "Assets/IdaFaber/Prefabs/Girl/SK_CYBER_SF_F_AllPartsTogether Variant.prefab");
            stellarGirlAstraModular = LoadIfNull(stellarGirlAstraModular, "Assets/Ida Faber/Stellar Girl Astra/Prefabs/SK_StellarGirl_AllPartsTogether Variant.prefab");
            stellarGirlCelesteModular = LoadIfNull(stellarGirlCelesteModular, "Assets/Ida Faber/Stellar Girl Celeste/Prefabs/SK_Celeste_AllPartsTogether Variant.prefab");

            PopulateMaterialsIfEmpty(ref trooperHeadMaterials,
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_HEAD_01.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_HEAD_02.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_HEAD_03.mat");
            PopulateMaterialsIfEmpty(ref trooperHeadDirtyMaterials,
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_HEAD_01_Dirty.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_HEAD_02_Dirty.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_HEAD_03.mat");
            PopulateMaterialsIfEmpty(ref trooperBodyMaterials,
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_BODY_01.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_BODY_02.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_BODY_03.mat");
            PopulateMaterialsIfEmpty(ref trooperSuitMaterials,
                "Assets/Ida Faber/Stellar Trooper/Materials/MAT_TROOPER_SUIT_01.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/MAT_TROOPER_SUIT_02.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/MAT_TROOPER_SUIT_03.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/MAT_TROOPER_SUIT_04.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/MAT_TROOPER_SUIT_01_Dirty.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/MAT_TROOPER_SUIT_05_Custom.mat");
            PopulateMaterialsIfEmpty(ref trooperEyeMaterials,
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_EYES_07_Brown.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_EYES_06_Blue.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_EYES_14_Green.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_EYES_13_Gray.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_EYES_17_Yellow.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_EYES_15_Purple.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_EYES_16_Red.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_EYES_05_Arcane.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_EYES_08_Cosmic_01.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_EYES_09_Cosmic_02.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_EYES_10_Cosmic_03.mat",
                "Assets/Ida Faber/Stellar Trooper/Materials/Base/MAT_TROOPER_EYES_01_Alternative.mat");

            PopulateMaterialsIfEmpty(ref cyberHeadMaleMaterials,
                "Assets/IdaFaber/Materials/Base/MAT_HEAD_M_01.mat",
                "Assets/IdaFaber/Materials/Base/MAT_HEAD_M_03.mat",
                "Assets/IdaFaber/Materials/Base/MAT_HEAD_M_06.mat");
            PopulateMaterialsIfEmpty(ref cyberHeadFemaleMaterials,
                "Assets/IdaFaber/Materials/Base/MAT_HEAD_F_09.mat",
                "Assets/IdaFaber/Materials/Base/MAT_HEAD_F_16_02.mat",
                "Assets/IdaFaber/Materials/Base/MAT_HEAD_F_17_01.mat",
                "Assets/IdaFaber/Materials/Base/MAT_HEAD_F_19.mat",
                "Assets/IdaFaber/Materials/Base/MAT_HEAD_F_24.mat");
            PopulateMaterialsIfEmpty(ref cyberClothesMaterials,
                "Assets/IdaFaber/Materials/MAT_CYBER_SF_CLOTHES_01.mat",
                "Assets/IdaFaber/Materials/MAT_CYBER_SF_CLOTHES_02.mat",
                "Assets/IdaFaber/Materials/MAT_CYBER_SF_CLOTHES_03.mat",
                "Assets/IdaFaber/Materials/MAT_CYBER_SF_CLOTHES_04.mat",
                "Assets/IdaFaber/Materials/MAT_CYBER_SF_CLOTHES_05.mat",
                "Assets/IdaFaber/Materials/MAT_CYBER_SF_CLOTHES_06_Custom.mat");
            if (cyberClothesDirtyMaterial == null)
                cyberClothesDirtyMaterial = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>("Assets/IdaFaber/Materials/MAT_CYBER_SF_CLOTHES_01_Dirty.mat");
            PopulateMaterialsIfEmpty(ref cyberEyeMaterials,
                "Assets/IdaFaber/Materials/Base/MAT_EYES_01.mat",
                "Assets/IdaFaber/Materials/Base/MAT_EYES_04.mat",
                "Assets/IdaFaber/Materials/Base/MAT_EYES_07.mat",
                "Assets/IdaFaber/Materials/Base/MAT_EYES_10.mat",
                "Assets/IdaFaber/Materials/Base/MAT_EYES_13.mat",
                "Assets/IdaFaber/Materials/Base/MAT_EYES_16.mat",
                "Assets/IdaFaber/Materials/Base/MAT_EYES_19.mat",
                "Assets/IdaFaber/Materials/Base/MAT_EYES_22.mat",
                "Assets/IdaFaber/Materials/Base/MAT_EYES_25.mat",
                "Assets/IdaFaber/Materials/Base/MAT_EYES_28.mat",
                "Assets/IdaFaber/Materials/Base/MAT_EYES_31.mat",
                "Assets/IdaFaber/Materials/Base/MAT_EYES_34.mat");

            PopulateMaterialsIfEmpty(ref astraBodyMaterials,
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_BODY.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_BODY_Emissive.mat");
            PopulateMaterialsIfEmpty(ref astraCostumeMaterials,
                "Assets/Ida Faber/Stellar Girl Astra/Materials/MAT_STELLARGIRL_COSTUME_White.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/MAT_STELLARGIRL_COSTUME_Black.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/MAT_STELLARGIRL_COSTUME_Blue.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/MAT_STELLARGIRL_COSTUME_Violet.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/MAT_STELLARGIRL_COSTUME_Green.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/MAT_STELLARGIRL_COSTUME_White.mat");
            PopulateMaterialsIfEmpty(ref astraHairMaterials,
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_HAIR_Black.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_HAIR_Brown.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_HAIR_Beige.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_HAIR_Red_01.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_HAIR_Red_02.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_HAIR_Blonde_01.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_HAIR_Gray.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_HAIR_White.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_HAIR_Blue.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_HAIR_Blue.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_HAIR_Purple.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_HAIR_Red_01.mat");
            PopulateMaterialsIfEmpty(ref astraEyeMaterials,
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_EYES.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_EYES_Blue.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_EYES_Green_01.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_EYES_Gray.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_EYES_Yellow_01.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_EYES_Purple_01.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_EYES_Red_01.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_EYES_Arcane.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_EYES_Cosmic_01.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_EYES_Cosmic_02.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_EYES_Cosmic_03.mat",
                "Assets/Ida Faber/Stellar Girl Astra/Materials/Base/MAT_STELLARGIRL_EYES_Cosmic_04.mat");

            PopulateMaterialsIfEmpty(ref celesteHeadMaterials,
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_HEAD.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_HEAD_02.mat");
            PopulateMaterialsIfEmpty(ref celesteBodyMaterials,
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_BODY.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_BODY_02.mat");
            PopulateMaterialsIfEmpty(ref celesteSuitMaterials,
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/MAT_CELESTE_SUIT_White.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/MAT_CELESTE_SUIT_Black.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/MAT_CELESTE_SUIT_Blue.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/MAT_CELESTE_SUIT_Red.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/MAT_CELESTE_SUIT_Green.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/MAT_CELESTE_SUIT_Violet.mat");
            PopulateMaterialsIfEmpty(ref celesteClothMaterials,
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/MAT_CELESTE_CLOTH_White.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/MAT_CELESTE_CLOTH_Black.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/MAT_CELESTE_CLOTH_Blue.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/MAT_CELESTE_CLOTH_Red.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/MAT_CELESTE_CLOTH_Green.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/MAT_CELESTE_CLOTH_Violet.mat");
            PopulateMaterialsIfEmpty(ref celesteHairMaterials,
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_HAIR_Black.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_HAIR_Brown.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_HAIR_Beige.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_HAIR_Red_01.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_HAIR_Red_02.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_HAIR_Blonde_01.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_HAIR_Gray.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_HAIR_White.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_HAIR_Blue.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_HAIR_Blue.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_HAIR_Purple.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_HAIR_Red_01.mat");
            PopulateMaterialsIfEmpty(ref celesteEyeMaterials,
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_EYES_Brown.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_EYES_Blue.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_EYES_Green_01.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_EYES_Gray.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_EYES_Yellow_01.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_EYES_Purple_01.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_EYES_Red_01.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_EYES_Arcane.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_EYES_Cosmic_01.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_EYES_Cosmic_02.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_EYES_Cosmic_03.mat",
                "Assets/Ida Faber/Stellar Girl Celeste/Materials/Base/MAT_CELESTE_EYES_Alternative.mat");
#endif
        }

#if UNITY_EDITOR
        private static void PopulateMaterialsIfEmpty(ref List<Material> target, params string[] paths)
        {
            if (target == null) target = new List<Material>();
            if (target.Count > 0) return;
            for (int i = 0; i < paths.Length; i++)
            {
                var mat = UnityEditor.AssetDatabase.LoadAssetAtPath<Material>(paths[i]);
                if (mat != null) target.Add(mat);
            }
        }
        private static GameObject LoadIfNull(GameObject current, string assetPath)
        {
            if (current != null) return current;
            return UnityEditor.AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
        }

        private static Sprite LoadPreferredSprite(Sprite current, string primaryPath, string fallbackPath)
        {
            var s = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(primaryPath);
            if (s != null) return s;
            var fb = UnityEditor.AssetDatabase.LoadAssetAtPath<Sprite>(fallbackPath);
            if (fb != null) return fb;
            return current;
        }
#endif

        public static TacSimAssetCatalog LoadOrDefault()
        {
            var cat = Resources.Load<TacSimAssetCatalog>(ResourcePath);
            if (cat == null)
            {
                cat = CreateInstance<TacSimAssetCatalog>();
            }
            cat.EnsureEditorCatalogHydrated();
            return cat;
        }
    }
}
