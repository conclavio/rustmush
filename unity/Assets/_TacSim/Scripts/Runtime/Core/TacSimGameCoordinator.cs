using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Arena;
using TacSim.Character;
using TacSim.Net;
using TacSim.Space;
using TacSim.Surface;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Core
{
    /// <summary>
    /// Authoritative pure-online runtime coordinator across all 5 TacSim 3D gameplay stages:
    /// Wires MushWsClient &amp; TacSimContentSync &lt;-&gt; Multi-Port 3D Stations &amp; OOC Simulator Centre
    /// &lt;-&gt; Multi-Hull Ship Interiors (Dray / Dray-P / Corvette) &lt;-&gt; 3D Orbital Flight, Zero-G Mining
    /// &amp; 60 Hz Docking &lt;-&gt; Planetary Surface Rovers &lt;-&gt; Live 6v6 Red vs Blue Arena.
    /// </summary>
    public sealed class TacSimGameCoordinator : MonoBehaviour
    {
        public TacSimAssetCatalog AssetCatalog;
        public StationWorldController StationWorld;
        public ShipInteriorController ShipInterior;
        public SpaceFlightController SpaceStage;
        public SurfaceMiningController SurfaceStage;
        public OocArenaController ArenaStage;
        public TacSimCameraRig CameraRig;
        public ThirdPersonPlayerController Player;
        public TacSimHudController Hud;
        public TacSimAudioSynthesizer Audio;
        public TacSimWayfinder3D Wayfinder;
        public TacSimTargetRing3D TargetRing;

        public TacSimTradeAndShipState TradeState { get; private set; }
        public TacSimActiveStage ActiveStage => _stageDirector != null ? _stageDirector.CurrentStage : TacSimActiveStage.StationWalk;

        public event Action<string> OnCommandDispatched;

        private MushWsClient _ws;
        private MushAuthSession _lastAuthSession;
        private ClientUpdateCheckResult _latestUpdateCheck;
        private string _latestUpdateServerUrl;
        private bool _updateInstallInFlight;
        private TacSimContentSync _contentSync;
        private TacSimStageDirector _stageDirector;

        private bool _eventsBound;
        private bool _authInFlight;
        private bool _connectInFlight;
        private bool _isAboardShip;
        private bool _hullIsDocked = true;
        private bool _playerChoseBridgeInteriorForCurrentVoyage;
        private bool _pendingLeaveShipAtAirlock;
        private bool _awaitingInitialRoomSync;
        private bool _limboAutoEnterAttempted;
        private ulong _lastCelebratedSimDebriefMatchId;
        private MushRoomView _lastRoomView;
        private string _serverStationRoomEntry;
        private string _serverShipCompartment;
        private readonly RoomBoundNavWalker _navWalker = new RoomBoundNavWalker();
        private float _nextMoveStepAllowedAt;
        private bool _simulateConnectedForTests;
        private string _currentClockStr = "08:15 UTC";
        private string _currentHullBadge = "NO CHARTER";
        private MushWsConnectionState _lastBadgeState = MushWsConnectionState.Disconnected;
        private float _lastAutoTradeRefreshAt = -10f;
        private float _pendingPostTradeRefreshAt = -1f;

        /// <summary>The client's words are English, as the server's are, so a number has a decimal point on every computer (53a B-278).</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void WriteNumbersOneWay()
        {
            System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
            System.Globalization.CultureInfo.DefaultThreadCurrentCulture = System.Globalization.CultureInfo.InvariantCulture;
        }

        private void Start()
        {
            EnsureSubsystems();
            BindEvents();
            if (Application.isPlaying && Hud != null)
            {
                TriggerClientUpdateCheck(Hud.CurrentServerUrlText);
            }
        }

        public void EnsureSubsystems()
        {
            if (AssetCatalog == null)
                AssetCatalog = TacSimAssetCatalog.LoadOrDefault();
            else
                AssetCatalog.EnsureEditorCatalogHydrated();

            if (Audio == null)
            {
                Audio = FindAnyObjectByType<TacSimAudioSynthesizer>();
                if (Audio == null)
                    Audio = gameObject.GetComponent<TacSimAudioSynthesizer>() ?? gameObject.AddComponent<TacSimAudioSynthesizer>();
            }

            if (TradeState == null)
                TradeState = new TacSimTradeAndShipState();

            if (StationWorld == null)
            {
                StationWorld = FindAnyObjectByType<StationWorldController>();
                if (StationWorld == null)
                {
                    var go = new GameObject("CeresFreeportStation");
                    StationWorld = go.AddComponent<StationWorldController>();
                    StationWorld.BuildStation(AssetCatalog);
                }
            }
            else if (StationWorld.Pack == null)
            {
                StationWorld.BuildStation(AssetCatalog);
            }

            if (ShipInterior == null)
            {
                ShipInterior = FindAnyObjectByType<ShipInteriorController>();
                if (ShipInterior == null)
                {
                    var go = new GameObject("DrayShipInterior");
                    ShipInterior = go.AddComponent<ShipInteriorController>();
                    ShipInterior.BuildInterior(AssetCatalog);
                }
            }
            else if (ShipInterior.Template == null)
            {
                ShipInterior.BuildInterior(AssetCatalog);
            }

            if (SpaceStage == null)
            {
                SpaceStage = FindAnyObjectByType<SpaceFlightController>();
                if (SpaceStage == null)
                {
                    var go = new GameObject("OrbitalSpaceStage");
                    SpaceStage = go.AddComponent<SpaceFlightController>();
                    SpaceStage.BuildSpaceStage(AssetCatalog);
                }
            }
            else if (SpaceStage.PlayerShipTransform == null)
            {
                SpaceStage.BuildSpaceStage(AssetCatalog);
            }

            if (SurfaceStage == null)
            {
                SurfaceStage = FindAnyObjectByType<SurfaceMiningController>();
                if (SurfaceStage == null)
                {
                    var go = new GameObject("PlanetarySurfaceStage");
                    SurfaceStage = go.AddComponent<SurfaceMiningController>();
                    SurfaceStage.BuildSurfaceStage(AssetCatalog, "occator_rim");
                }
            }
            else if (SurfaceStage.TerrainGrid == null)
            {
                SurfaceStage.BuildSurfaceStage(AssetCatalog, "occator_rim");
            }

            if (ArenaStage == null)
            {
                ArenaStage = FindAnyObjectByType<OocArenaController>();
                if (ArenaStage == null)
                {
                    var go = new GameObject("OocArenaStage");
                    ArenaStage = go.AddComponent<OocArenaController>();
                    ArenaStage.Catalog = AssetCatalog;
                }
            }
            else
            {
                ArenaStage.Catalog = AssetCatalog;
            }

            if (CameraRig == null)
            {
                CameraRig = FindAnyObjectByType<TacSimCameraRig>();
                if (CameraRig == null)
                {
                    var camGo = Camera.main != null ? Camera.main.gameObject : new GameObject("Main Camera", typeof(Camera), typeof(AudioListener));
                    camGo.tag = "MainCamera";
                    CameraRig = camGo.GetComponent<TacSimCameraRig>() ?? camGo.AddComponent<TacSimCameraRig>();
                    CameraRig.ControlledCamera = camGo.GetComponent<Camera>();
                }
            }

            bool playerCreated = false;
            if (Player == null)
            {
                Player = FindAnyObjectByType<ThirdPersonPlayerController>();
                if (Player == null)
                {
                    var pGo = new GameObject("PlayerCharacter");
                    pGo.tag = "Player";
                    pGo.AddComponent<CharacterController>();
                    var vis = pGo.AddComponent<CharacterVisualSpawner>();
                    Player = pGo.AddComponent<ThirdPersonPlayerController>();
                    Player.VisualSpawner = vis;
                    vis.BuildPlayerVisual(AssetCatalog, PlayerAvatarPreset.StellarTrooperFemale);
                    Player.TeleportTo(StationWorld.GetRoomSpawnPosition("room.c03_arrivals"), 90f);
                    playerCreated = true;
                }
            }

            if (Player.VisualSpawner == null)
                Player.VisualSpawner = Player.GetComponent<CharacterVisualSpawner>() ?? Player.gameObject.AddComponent<CharacterVisualSpawner>();
            if (!Player.VisualSpawner.HasActiveVisual)
                Player.VisualSpawner.BuildPlayerVisual(AssetCatalog, PlayerAvatarPreset.StellarTrooperFemale);
            Player.VisualSpawner.OnFootstepStrike -= HandlePlayerFootstepStrike;
            Player.VisualSpawner.OnFootstepStrike += HandlePlayerFootstepStrike;
            if (StationWorld != null && Player != null)
                StationWorld.PlayerTransform = Player.transform;
            if (ShipInterior != null && Player != null)
                ShipInterior.PlayerTransform = Player.transform;

            if (CameraRig.ControlledCamera == null)
                CameraRig.ControlledCamera = CameraRig.GetComponentInChildren<Camera>() ?? Camera.main;

            Player.CameraTransform = CameraRig.ControlledCamera.transform;
            CameraRig.WalkFollowTarget = Player.transform;
            CameraRig.BridgeViewAnchor = ShipInterior.BridgeCameraAnchor;
            CameraRig.BridgeHoloPivot = ShipInterior.BridgeHoloCenter;
            CameraRig.OrbitalShipTarget = SpaceStage.PlayerShipTransform;
            CameraRig.BowDockingAnchor = SpaceStage.BowDockingCameraAnchor;
            if (playerCreated)
                CameraRig.SnapBehindTarget(90f);

            if (Hud == null)
            {
                Hud = FindAnyObjectByType<TacSimHudController>();
                if (Hud == null)
                {
                    var hudGo = new GameObject("TacSimHud");
                    Hud = hudGo.AddComponent<TacSimHudController>();
                }
            }
            if (!Hud.IsInitialized)
                Hud.BuildHud();

            Hud.BindTradeState(TradeState);
            Hud.BindSpaceStage(SpaceStage);
            if (Hud.Overlays != null)
                Hud.Overlays.BindControllers(SurfaceStage, ArenaStage, SpaceStage);
            if (Hud.ReplayHud != null)
                Hud.ReplayHud.BindArena(ArenaStage);
            if (Hud.Minimap != null)
                Hud.Minimap.BindWorldSources(StationWorld, ShipInterior, SpaceStage, SurfaceStage, ArenaStage);
            if (Hud.CharacterSheet != null)
                Hud.CharacterSheet.BindSources(TradeState, SpaceStage, SurfaceStage, ArenaStage);
            if (Hud.TacticalBrackets != null)
                Hud.TacticalBrackets.BindControllers(SpaceStage, SurfaceStage, ArenaStage);
            if (Hud.TacticalOverview != null)
                Hud.TacticalOverview.BindControllers(SpaceStage, SurfaceStage, ArenaStage);
            if (Hud.DisplayOptions != null)
            {
                Hud.DisplayOptions.BindSubsystems(Audio, CameraRig);
                Hud.DisplayOptions.OnArenaVfxPreferencesChanged += () => ArenaStage?.SyncArenaTacticalVisuals();
            }

            if (Wayfinder == null)
            {
                Wayfinder = FindAnyObjectByType<TacSimWayfinder3D>();
                if (Wayfinder == null)
                {
                    var wfGo = new GameObject("TacSimWayfinder3D");
                    Wayfinder = wfGo.AddComponent<TacSimWayfinder3D>();
                }
            }
            Wayfinder.EnsureVisuals();

            if (TargetRing == null)
            {
                TargetRing = FindAnyObjectByType<TacSimTargetRing3D>();
                if (TargetRing == null)
                {
                    var trGo = new GameObject("TacSimTargetRing3D");
                    TargetRing = trGo.AddComponent<TacSimTargetRing3D>();
                }
            }
            TargetRing.EnsureVisuals();

            if (Hud.OpsDirectory != null)
                Hud.OpsDirectory.BindSources(StationWorld, ShipInterior, Wayfinder, TradeState, SpaceStage, SurfaceStage, ArenaStage);
            if (Hud.CommandPalette != null)
            {
                Hud.CommandPalette.BindWorldSources(StationWorld, ShipInterior, ArenaStage, SpaceStage);
                Hud.CommandPalette.BindQuestJournal(Hud.QuestJournal);
                Hud.CommandPalette.BindTradeState(TradeState);
            }

            if (_ws == null)
                _ws = new MushWsClient();
            if (_contentSync == null)
                _contentSync = new TacSimContentSync();
            if (_stageDirector == null)
            {
                _stageDirector = new TacSimStageDirector(
                    StationWorld,
                    ShipInterior,
                    SpaceStage,
                    SurfaceStage,
                    ArenaStage,
                    CameraRig,
                    Player,
                    Audio,
                    Hud);
            }

            BindEvents();
        }

        private void BindEvents()
        {
            if (_eventsBound) return;
            _eventsBound = true;

            TradeState.OnStateChanged += () =>
            {
                if (ShipInterior != null)
                    ShipInterior.UpdateCargoVisualFill(TradeState.HoldMassTonnes);
                StationWorld?.RefreshQuestMarkersForRecoveryState(IsStep6RigRecoveryRequired());
                if (Player != null)
                {
                    if (Player.FocusedInteractable != null)
                        Hud?.SetFocusedInteractable(Player.FocusedInteractable);
                    if (Player.EffectiveTarget != null)
                        SyncTargetFrameForInteractable(Player.EffectiveTarget);
                }
                SyncMinimapQuestObjective();
            };

            Player.OnFocusedInteractableChanged += wi =>
            {
                if (Hud != null)
                {
                    Hud.SetFocusedInteractable(wi);
                    SyncTargetFrameForInteractable(Player.EffectiveTarget);
                }
            };
            Player.OnSelectedTargetChanged += wi =>
            {
                if (wi != null && Audio != null)
                    Audio.PlayUiClick();
                SyncTargetFrameForInteractable(Player.EffectiveTarget);
            };

            StationWorld.OnInteractableTriggered += HandleWorldInteractable;
            ShipInterior.OnInteractableTriggered += HandleWorldInteractable;
            ShipInterior.OnInteriorRebuilt += () =>
            {
                if (CameraRig != null && ShipInterior != null)
                {
                    CameraRig.BridgeViewAnchor = ShipInterior.BridgeCameraAnchor;
                    CameraRig.BridgeHoloPivot = ShipInterior.BridgeHoloCenter;
                }
            };
            ShipInterior.OnHoloContactClicked += (id, isRock) =>
            {
                if (!MushProtocol.TryValidateSafeCommandToken(id, out string safeId)) return;
                if (Audio != null) Audio.PlayRadarScanPing();
                if (isRock)
                {
                    if (TryOrderSpaceRockApproach(safeId))
                        Hud?.FloatingCallouts?.ShowCallout($"HOLO APPROACH: ROCK {safeId.ToUpperInvariant()}", new Color(1f, 0.80f, 0.32f, 1f), 1.5f);
                }
                else
                {
                    Hud?.FloatingCallouts?.ShowCallout($"HOLO LOCK: {safeId.ToUpperInvariant()}", new Color(1f, 0.42f, 0.30f, 1f), 1.5f);
                    ExecutePlayerCommand($"+tac/lock {safeId}");
                }
            };
            ShipInterior.OnHoloPlanetClicked += bodyOrPortId =>
            {
                if (Audio != null) Audio.PlayUiClick();
                Hud?.FloatingCallouts?.ShowCallout($"HOLO CHART: {bodyOrPortId.ToUpperInvariant()}", new Color(0.40f, 0.92f, 1f, 1f), 1.5f);
                Hud?.SolarMap?.FocusPort(bodyOrPortId);
            };
            ShipInterior.OnAlertLevelChanged += alert =>
            {
                if (alert == ShipAlertLevel.RedAlert)
                {
                    Audio?.PlayRedAlertKlaxon();
                    Hud?.FloatingCallouts?.ShowCallout("RED ALERT — TORPEDO INBOUND!", new Color(1.0f, 0.24f, 0.18f, 1f), 2.4f);
                }
                else if (alert == ShipAlertLevel.Caution)
                {
                    Audio?.PlayRadarScanPing();
                    Hud?.FloatingCallouts?.ShowCallout("YELLOW ALERT — HOSTILE CONTACT", new Color(1.0f, 0.76f, 0.24f, 1f), 2.0f);
                }
            };

            StationWorld.OnPortalCrossed += HandleStationPortalCrossed;
            ShipInterior.OnPortalCrossed += HandleShipPortalCrossed;

            SpaceStage.OnDockingTapeReadyToSubmit += HandleDockingTapeReady;
            SpaceStage.OnDockingAborted += HandleDockingAborted;
            SpaceStage.OnDockingEndedByServer += HandleDockingEndedByServer;
            SpaceStage.OnSpaceAlert += msg =>
            {
                if (Hud != null)
                    Hud.AppendLogLine($"<color=#FFAA44>[HELM]</color> {MushProtocol.EscapeUnityRichText(msg)}");
            };
            SpaceStage.OnSpaceCriticalAlarm += _ =>
            {
                if (Audio != null) Audio.PlayRedAlertKlaxon();
            };
            SpaceStage.OnOrbitalTargetClicked += (id, isRock) =>
            {
                if (!MushProtocol.TryValidateSafeCommandToken(id, out string safeToken))
                    return;
                if (Audio != null) Audio.PlayRadarScanPing();
                string safeId = MushProtocol.EscapeUnityRichText(safeToken);
                if (isRock)
                {
                    if (RefusedAsMatchedAlready(safeToken)) return;
                    SpaceStage.NotifyApproachOrdered(safeToken);
                    RefreshOrbitalReadout();
                    if (Hud != null)
                        Hud.AppendLogLine($"<color=#66FFCC>[MINING]</color> Ordering approach toward Asteroid Pocket <b>{safeId}</b> — click <b>MATCH VEL</b> (`+helm/match {safeId}`) once inside 2,000 m & ‹ 5 m/s.");
                    if (_ws != null && _ws.IsConnected)
                        _ws.SendLine($"+helm/approach {safeToken}");
                }
                else
                {
                    if (Hud != null)
                        Hud.AppendLogLine($"<color=#FFBB55>[TAC]</color> Requesting target lock on <b>{safeId}</b>...");
                    if (_ws != null && _ws.IsConnected)
                        _ws.SendLine($"+tac/lock {safeToken}");
                }
            };

            SurfaceStage.OnTerrainCellDriveClicked += (sx, sy) =>
            {
                if (_ws != null && _ws.IsConnected)
                    _ws.SendLine($"+tv/{SurfaceStage.AddressedRigSlot} drive {sx},{sy} go");
            };
            SurfaceStage.OnRigSlotSelected += _ =>
            {
                if (_ws != null && _ws.IsConnected)
                    SendSiteMapPull(SurfaceStage.ActiveOreFamily);
            };
            SurfaceStage.OnSurfaceLogEvent += ln =>
            {
                if (Hud != null)
                    Hud.AppendLogLine($"<color=#FFCC66>[SURFACE]</color> {MushProtocol.EscapeUnityRichText(ln)}");
            };

            ArenaStage.OnLiveCockpitVerbRequested += verb =>
            {
                if (string.IsNullOrWhiteSpace(verb) || MushProtocol.ContainsControlChars(verb))
                    return;
                if (Audio != null) Audio.PlayForCommandLine(verb);
                if (_ws != null && _ws.IsConnected)
                    _ws.SendLine(verb);
            };
            ArenaStage.OnFireHeldBack += line =>
            {
                Hud?.AppendLogLine(MushProtocol.EscapeUnityRichText(line));
                Hud?.FloatingCallouts?.ShowCallout(line, new Color(1f, 0.78f, 0.32f, 1f), 2.4f);
            };
            ArenaStage.OnWeaponShotFired += isLaser =>
            {
                if (Audio != null)
                {
                    if (isLaser) Audio.PlayLaserPulse();
                    else Audio.PlayRailgunCrack();
                }
                CameraRig?.TriggerCameraShake(isLaser ? 0.14f : 0.38f, isLaser ? 0.16f : 0.28f);
                Hud?.FloatingCallouts?.ShowCallout(
                    isLaser ? "LASER STRIKE" : "MAIN GUN SALVO",
                    isLaser ? new Color(1f, 0.36f, 0.42f, 1f) : new Color(1f, 0.84f, 0.34f, 1f));
            };
            ArenaStage.OnPlayerArmorDamaged += (facetLabel, deltaPct, internalHit) =>
            {
                CameraRig?.TriggerCameraShake(internalHit ? 0.72f : 0.45f, internalHit ? 0.42f : 0.30f);
                Hud?.TacticalBrackets?.TriggerDirectionalDamageArc(facetLabel, internalHit);
                if (Audio != null)
                {
                    if (internalHit) Audio.PlayRedAlertKlaxon();
                    else Audio.PlayArmorImpactThud();
                }
                string safeFacet = MushProtocol.EscapeUnityRichText(facetLabel ?? "HULL");
                Hud?.FloatingCallouts?.ShowCallout(
                    internalHit ? $"INTERNAL BREACH -{deltaPct}%!" : $"{safeFacet} ARMOR HIT -{deltaPct}%",
                    internalHit ? new Color(1f, 0.20f, 0.18f, 1f) : new Color(1f, 0.62f, 0.22f, 1f),
                    internalHit ? 2.4f : 1.7f);
            };
            ArenaStage.OnArenaNoticeReceived += HandleArenaCombatNotice;
            ArenaStage.OnRequestArenaMapSubscribe += () =>
            {
                if (_ws != null && _ws.IsConnected)
                    _ws.SendPanelSubscribe("arena.map");
            };
            ArenaStage.OnRequestReplayDocumentSubscribe += () =>
            {
                if (_ws != null && _ws.IsConnected)
                    _ws.SendPanelSubscribe("arena.replay");
            };
            ArenaStage.OnReplayStateChanged += () =>
            {
                if (ArenaStage != null && ArenaStage.IsSpectatorTheaterActive)
                {
                    _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);
                    BindCameraToArenaRig();
                    Hud?.ReplayHud?.RefreshView();
                }
            };
            ArenaStage.OnReplayClosed += HandleReplayOrObserverClosed;
            ArenaStage.OnArenaCombatLog += ln => { if (Hud != null) Hud.AppendLogLine(ln); };
            ArenaStage.OnNewDetachmentOrderReceived += ord =>
            {
                if (ord == null) return;
                Audio?.PlayMarketChime();
                Hud?.FloatingCallouts?.ShowCallout($"ORDER FROM {ord.From.ToUpperInvariant()}: {ord.Objective}", new Color(1.0f, 0.86f, 0.34f, 1f), 2.8f);
            };
            ArenaStage.OnToggleCameraViewRequested += ToggleGroundVehicleCameraMode;
            ArenaStage.OnCycleOpticsZoomRequested += CycleArenaOpticsZoom;

            Hud.OnCloseReplayRequested += CloseActiveReplayOrObserver;
            Hud.OnEscapePressedWithNoModal += () =>
            {
                if (ActiveStage == TacSimActiveStage.StationWalk || ActiveStage == TacSimActiveStage.ShipInteriorWalk)
                    Player?.ClearSelectedTarget();
            };
            if (Hud.ReplayHud != null)
            {
                Hud.ReplayHud.OnCloseRequested += CloseActiveReplayOrObserver;
                Hud.ReplayHud.OnStopLiveWatchRequested += () =>
                {
                    if (_ws != null && _ws.IsConnected)
                        _ws.SendLine("@arena/watch off");
                };
                Hud.ReplayHud.OnToggleCameraModeRequested += ToggleGroundVehicleCameraMode;
                Hud.ReplayHud.OnCycleOpticsRequested += CycleArenaOpticsZoom;
                Hud.ReplayHud.OnFocusUnitChanged += BindCameraToArenaRig;
            }

            Hud.OnAuthSubmitted += HandleAuthSubmitted;
            Hud.OnCharacterSelected += HandleCharacterSelected;
            Hud.OnCommandSubmitted += ExecutePlayerCommand;
            Hud.OnComposingChanged += active =>
            {
                if (_ws != null && _ws.IsConnected)
                    _ws.SendComposing(active);
            };
            Hud.OnRefreshTradeRequested += RequestPortTradeRefresh;
            Hud.OnLoadMoreTradeRequested += HandleLoadMoreTradeRequested;
            Hud.OnMarketBuyRequested += HandleMarketBuyRequested;
            Hud.OnMarketSellRequested += HandleMarketSellRequested;
            Hud.OnRequestChoiceSubmitted += (req, choice) => _ws?.SendChoiceResponse(req, choice);
            Hud.OnCameraModeRequested += SetCameraMode;
            Hud.OnStandFromHelmRequested += StandFromHelm;
            Hud.OnCycleTargetRequested += HandleCycleTarget;
            Hud.OnCycleTargetDirectionRequested += HandleCycleTargetDirection;
            Hud.OnCycleOrbitalCameraRequested += HandleCycleOrbitalCamera;
            Hud.OnCycleBridgeHoloZoomRequested += HandleCycleBridgeHoloZoom;
            Hud.OnSpaceQuickFireRequested += HandleSpaceQuickFire;
            Hud.OnSpaceCombatHotkeyRequested += HandleSpaceCombatHotkey;
            Hud.OnBugReportRequested += () =>
            {
                Hud?.BugReportModal?.BeginCaptureAndOpen(CaptureBugReportContext);
            };
            if (Hud.BugReportModal != null)
            {
                Hud.BugReportModal.OnSubmitRequested += HandleBugReportSubmitted;
            }
            Hud.OnClientUpdateInstallRequested += HandleClientUpdateInstallRequested;
            Hud.OnNarrativeBacklogRequested += beforeSeq =>
            {
                if (_ws != null && _ws.IsConnected)
                    _ws.SendNarrativeBacklogQuery(beforeSeq, 30);
            };

            if (Hud.Minimap != null)
            {
                Hud.Minimap.OnStationRoomClicked += targetRoomEntry =>
                {
                    PlotStationWayfinderRoute(targetRoomEntry, autoWalk: true);
                };
                Hud.Minimap.OnShipCompartmentClicked += targetComp =>
                {
                    PlotShipWayfinderRoute(targetComp, autoWalk: true);
                };
                Hud.Minimap.OnOrbitalBlipClicked += (id, isRock) =>
                {
                    if (SpaceStage != null && SpaceStage.IsDockingActive) return;
                    if (!MushProtocol.TryValidateSafeCommandToken(id, out string safeId)) return;
                    if (isRock) TryOrderSpaceRockApproach(safeId);
                    else ExecutePlayerCommand($"+tac/lock {safeId}");
                };
                Hud.Minimap.OnSurfaceCellClicked += (sx, sy) =>
                {
                    if (SurfaceStage != null && _ws != null && _ws.IsConnected)
                        _ws.SendLine($"+tv/{SurfaceStage.AddressedRigSlot} drive {sx},{sy} go");
                };
                Hud.Minimap.OnArenaMinimapContactClicked += desig =>
                {
                    if (ArenaStage != null && MushProtocol.TryValidateSafeCommandToken(desig, out string safeDesig))
                        ArenaStage.ExecuteCockpitAction($"lock {safeDesig}");
                };
                Hud.Minimap.OnArenaMinimapCellClicked += (cx, cy) =>
                {
                    ArenaStage?.ExecuteCockpitAction($"drive {cx},{cy}");
                };
                Hud.Minimap.OnReplayMinimapUnitClicked += rosterIdx =>
                {
                    if (ArenaStage != null && ArenaStage.IsSpectatorTheaterActive)
                    {
                        ArenaStage.SelectReplayFocusUnit(rosterIdx);
                        BindCameraToArenaRig();
                        Hud?.ReplayHud?.RefreshView();
                    }
                };
                Hud.Minimap.OnOpenSolarChartRequested += () => Hud.SolarMap?.SetOpen(true);
            }

            if (Hud.Overlays != null)
            {
                Hud.Overlays.OnCommandRequested += ExecutePlayerCommand;
                Hud.Overlays.OnExitSurfaceExcursionRequested += ExitPlanetarySurfaceStage;
                Hud.Overlays.OnOpenGroundChartRequested += () => Hud.GroundChart?.SetOpen(true);
                Hud.Overlays.OnArenaCockpitVerbRequested += HandleArenaCockpitVerb;
                Hud.Overlays.OnPrefillChatRequested += prefix => Hud?.PrefillChatInput(prefix);
                Hud.Overlays.OnSimReceiptCopied += _ => Hud?.FloatingCallouts?.ShowCallout("SIM RECEIPT COPIED TO CLIPBOARD", new Color(0.45f, 0.94f, 1f, 1f), 1.6f);
                Hud.Overlays.OnToggleVehicleCameraViewRequested += ToggleGroundVehicleCameraMode;
                Hud.Overlays.OnCycleArenaOpticsRequested += CycleArenaOpticsZoom;
                Hud.Overlays.OnOpsDrawerToggled += _ => Hud?.SyncHelmBarMode();
            }

            if (SpaceStage != null)
            {
                SpaceStage.OnStationClearedLineOfSight += dest =>
                {
                    string lbl = string.IsNullOrWhiteSpace(dest)
                        ? "STATION CLEARED — ORBITAL CRUISE"
                        : $"STATION CLEARED — ORBITAL CRUISE TO {dest.ToUpperInvariant()}";
                    Hud?.FloatingCallouts?.ShowCallout(lbl, new Color(0.38f, 0.90f, 1f, 1f), 2.8f);
                };
            }

            if (Hud.SolarMap != null)
            {
                Hud.SolarMap.OnRefreshChartRequested += () =>
                {
                    if (_ws == null || !_ws.IsConnected)
                    {
                        Hud.SolarMap.ApplyStatusMessage(
                            "OFFLINE",
                            "Not connected to server — sign in or wait for reconnect, then press <b>REFRESH SKY</b>.");
                        return;
                    }
                    if (!_ws.HasAdvertisedPanel("sky.chart"))
                    {
                        Hud.SolarMap.ApplyStatusMessage(
                            "SKY.CHART NOT ADVERTISED",
                            "Server did not advertise the <i>sky.chart</i> panel feed in this session's hello manifest. Probing feed now — if unavailable, reconnect after gateway sync or click <b>LAUNCH WINDOWS</b>.");
                        _ws.SendPanelSubscribe("sky.chart");
                        return;
                    }
                    Hud.SolarMap.ApplyStatusMessage(
                        "QUERYING LIVE SKY CHART...",
                        "Requesting live <i>sky.chart</i> ephemeris from server...");
                    _ws.SendPanelSubscribe("sky.chart");
                };
                Hud.SolarMap.OnCommandRequested += ExecutePlayerCommand;
                Hud.SolarMap.OnOpenSailingPlanRequested += destPort =>
                {
                    if (!string.IsNullOrEmpty(destPort) && TradeState != null)
                        TradeState.SelectedDestinationPort = destPort;
                    OpenVisualTradeTerminal("SAILING PLAN & CORRIDOR ROUTE BUILDER", openSailingTab: true);
                };
                Hud.SolarMap.OnOpenGroundChartRequested += () =>
                {
                    Hud.SolarMap.SetOpen(false);
                    Hud.GroundChart?.SetOpen(true);
                };
                Hud.SolarMap.OnOpenExchangeRequested += () =>
                    OpenVisualTradeTerminal("PORT EXCHANGE & SHIP LOGISTICS", openSailingTab: false);
                Hud.SolarMap.OnTurnaroundCommandsRequested += cmds =>
                {
                    if (cmds == null || cmds.Count == 0) return;
                    // Review B-154: Pace Fuel + Stores turnaround buys sequentially on server commits.
                    _coordinatorBatchQueue.Enqueue(cmds, ExecutePlayerCommand, RequestPortTradeRefresh);
                };
            }

            if (Hud.GroundChart != null)
            {
                Hud.GroundChart.OnRefreshGroundChartRequested += fam =>
                {
                    if (_ws != null && _ws.IsConnected && _ws.HasAdvertisedPanel("body.ground"))
                    {
                        JsonNode q = null;
                        if (!string.IsNullOrWhiteSpace(fam))
                        {
                            q = JsonNode.NewObject();
                            q["family"] = JsonNode.FromString(fam.Trim().ToLowerInvariant());
                        }
                        _ws.SendPanelSubscribe("body.ground", q);
                    }
                };
                Hud.GroundChart.OnCommandRequested += ExecutePlayerCommand;
                Hud.GroundChart.OnOpenSailingPlanRequested += destVenue =>
                {
                    if (!string.IsNullOrEmpty(destVenue) && TradeState != null)
                        TradeState.SelectedDestinationPort = destVenue;
                    OpenVisualTradeTerminal("SAILING PLAN & CORRIDOR ROUTE BUILDER", openSailingTab: true);
                };
            }

            if (Hud.CharacterSheet != null)
            {
                Hud.CharacterSheet.BindAssetCatalog(AssetCatalog);
                Hud.CharacterSheet.OnAvatarPresetSelected += preset =>
                {
                    _activeAvatarPreset = preset;
                    if (_activeAvatarProfile == null)
                        _activeAvatarProfile = TacSimAvatarProfile.CreateDefault(preset);
                    else
                        _activeAvatarProfile.SwitchArchetype(preset);
                    if (Player != null && Player.VisualSpawner != null)
                        Player.VisualSpawner.BuildAvatarVisual(AssetCatalog, _activeAvatarProfile);
                    Hud.AppendLogLine($"<color=#66EEAA>[AVATAR]</color> Showing <b>{TacSimAvatarProfile.GetArchetypeLabel(preset)}</b>. SAVE & SYNC LOOK keeps it.");
                };
                Hud.CharacterSheet.OnAvatarProfilePreviewed += profile =>
                {
                    if (profile == null) return;
                    _activeAvatarProfile = profile.Clone();
                    _activeAvatarPreset = _activeAvatarProfile.Archetype;
                    if (Player != null && Player.VisualSpawner != null)
                        Player.VisualSpawner.BuildAvatarVisual(AssetCatalog, _activeAvatarProfile);
                };
                Hud.CharacterSheet.OnAvatarProfileSaved += profile =>
                {
                    if (profile == null) return;
                    _activeAvatarProfile = profile.Clone();
                    _activeAvatarPreset = _activeAvatarProfile.Archetype;
                    if (Player != null && Player.VisualSpawner != null)
                        Player.VisualSpawner.BuildAvatarVisual(AssetCatalog, _activeAvatarProfile);
                    string wire = _activeAvatarProfile.ToWireSpec();
                    _ownAvatarSent = _ws != null && _ws.IsConnected;
                    if (_ownAvatarSent)
                    {
                        _activeAvatarProfile.SaveLocal(ActiveAvatarCharacterKey);
                        ExecutePlayerCommand($"+avatar/set {wire}");
                        return;
                    }
                    Hud.CharacterSheet.AdoptServerAvatar(_activeAvatarProfile, string.Empty);
                    Hud.AppendLogLine($"<color=#66EEAA>[AVATAR]</color> Saved customized look locally (connect to sync with other players).");
                };
                Hud.CharacterSheet.OnAvatarProfileResetRequested += () =>
                {
                    _activeAvatarProfile = TacSimAvatarProfile.CreateDefault(_activeAvatarPreset);
                    TacSimAvatarProfile.ClearLocal(ActiveAvatarCharacterKey);
                    _ownAvatarSent = true;
                    if (Player != null && Player.VisualSpawner != null)
                        Player.VisualSpawner.BuildAvatarVisual(AssetCatalog, _activeAvatarProfile);
                    if (_ws != null && _ws.IsConnected)
                        ExecutePlayerCommand("+avatar/reset");
                };
                Hud.CharacterSheet.OnCommandRequested += ExecutePlayerCommand;
                Hud.CharacterSheet.OnArenaActionRequested += HandleArenaCockpitVerb;
                Hud.CharacterSheet.OnOpenTradeTerminalRequested += () =>
                    OpenVisualTradeTerminal("CERES PORT EXCHANGE & SHIP LOGISTICS", openSailingTab: false);
                Hud.CharacterSheet.OnOpenInventoryRequested += () => Hud.InventoryModal?.SetOpen(true);
                Hud.CharacterSheet.OnOpenSailingPlanRequested += () =>
                    OpenVisualTradeTerminal("SAILING PLAN & CORRIDOR ROUTE BUILDER", openSailingTab: true);
                Hud.CharacterSheet.OnOpenSolarChartRequested += () => Hud.SolarMap?.SetOpen(true);
                Hud.CharacterSheet.OnOpenQuestJournalRequested += () => Hud.QuestJournal?.SetOpen(true);
                Hud.CharacterSheet.OnRefreshSheetRequested += RequestLiveSheetHydration;
                Hud.CharacterSheet.OnRefreshUnitAndVitalsRequested += RequestLiveVitalsAndUnitHydration;
            }
            if (Hud.InventoryModal != null)
            {
                Hud.InventoryModal.OnRefreshRequested += () =>
                {
                    if (_ws != null && _ws.IsConnected && _ws.HasAdvertisedPanel("port.trade"))
                    {
                        _ws.SendPanelSubscribe("port.trade");
                    }
                    else
                    {
                        ExecutePlayerCommand("+ship/hold");
                    }
                };
                Hud.InventoryModal.OnOpenExchangeRequested += () =>
                    OpenVisualTradeTerminal("PORT EXCHANGE & SHIP LOGISTICS", openSailingTab: false);
                Hud.InventoryModal.OnSellAtCurrentPortRequested += _ =>
                    OpenVendorShop("PORT EXCHANGE — SELL CARGO", TacSimHudController.ExchangeListingFilter.SellBids, 0);
                Hud.InventoryModal.OnPlotCourseRequested += portId =>
                {
                    if (!string.IsNullOrWhiteSpace(portId) && TradeState != null)
                        TradeState.SelectedDestinationPort = portId.Trim();
                    OpenVisualTradeTerminal("SAILING PLAN & CORRIDOR ROUTE BUILDER", openSailingTab: true);
                };
                Hud.InventoryModal.OnTurnaroundCommandsRequested += cmds =>
                {
                    if (cmds == null || cmds.Count == 0) return;
                    // Review B-154: Pace Fuel + Stores turnaround buys sequentially on server commits.
                    _coordinatorBatchQueue.Enqueue(cmds, ExecutePlayerCommand, RequestPortTradeRefresh);
                };
                Hud.InventoryModal.OnTransferCommandRequested += cmd =>
                {
                    if (!string.IsNullOrWhiteSpace(cmd))
                    {
                        ExecutePlayerCommand(cmd);
                        // Review B-155: Only fire an immediate trade refresh for single transfers;
                        // multi-step locker batches refresh once via BatchQueue onComplete.
                        if (Hud.InventoryModal.BatchQueue.PendingCount == 0 && !Hud.InventoryModal.BatchQueue.IsInFlight)
                            RequestPortTradeRefresh();
                    }
                };
                Hud.InventoryModal.OnOpenShipSystemRequested += section =>
                {
                    if (string.Equals(section, "coop", StringComparison.OrdinalIgnoreCase))
                    {
                        ShowCoopEnrolPrompt();
                    }
                    else if (string.Equals(section, "industry", StringComparison.OrdinalIgnoreCase))
                    {
                        OpenVisualTradeTerminal("WORKS & SHIPYARD", openSailingTab: false);
                        Hud.SwitchTradeTerminalTab(TradeTerminalTab.Industry, autoQuery: true);
                    }
                    else if (string.Equals(section, "jobs", StringComparison.OrdinalIgnoreCase))
                    {
                        OpenVisualTradeTerminal("JOBS & CREW ROSTER", openSailingTab: false);
                        Hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs, autoQuery: true);
                    }
                };
            }

            if (Hud.TacticalBrackets != null)
            {
                Hud.TacticalBrackets.OnOrbitalBracketClicked += (id, isRock) =>
                {
                    if (SpaceStage != null && SpaceStage.IsDockingActive) return;
                    if (!MushProtocol.TryValidateSafeCommandToken(id, out string safeId)) return;
                    if (Audio != null) Audio.PlayRadarScanPing();
                    if (isRock)
                    {
                        TryOrderSpaceRockApproach(safeId);
                    }
                    else
                    {
                        ExecutePlayerCommand($"+tac/lock {safeId}");
                    }
                };
                Hud.TacticalBrackets.OnArenaBracketClicked += desig =>
                {
                    if (!MushProtocol.TryValidateSafeCommandToken(desig, out string safeDesig)) return;
                    HandleArenaCockpitVerb($"lock {safeDesig}");
                };
                Hud.TacticalBrackets.OnReplayBracketClicked += rosterIdx =>
                {
                    if (ArenaStage != null && ArenaStage.IsSpectatorTheaterActive)
                    {
                        ArenaStage.SelectReplayFocusUnit(rosterIdx);
                        BindCameraToArenaRig();
                        Hud?.ReplayHud?.RefreshView();
                    }
                };
            }

            if (Hud.TacticalOverview != null)
            {
                Hud.TacticalOverview.OnSpaceRowClicked += (id, isRock) =>
                {
                    if (SpaceStage != null && SpaceStage.IsDockingActive) return;
                    if (!MushProtocol.TryValidateSafeCommandToken(id, out string safeId)) return;
                    if (Audio != null) Audio.PlayRadarScanPing();
                    if (isRock)
                    {
                        TryOrderSpaceRockApproach(safeId);
                    }
                    else
                    {
                        ExecutePlayerCommand($"+tac/lock {safeId}");
                    }
                };
                Hud.TacticalOverview.OnSpaceRowSecondaryAct += (id, isRock) =>
                {
                    if (SpaceStage != null && SpaceStage.IsDockingActive) return;
                    if (!MushProtocol.TryValidateSafeCommandToken(id, out string safeId)) return;
                    if (isRock)
                        ExecutePlayerCommand($"+helm/match {safeId}");
                    else
                        ExecutePlayerCommand($"+tac/beam {safeId}");
                };
                Hud.TacticalOverview.OnSpaceDerelictTowClicked += id =>
                {
                    if (SpaceStage != null && SpaceStage.IsDockingActive) return;
                    if (!MushProtocol.TryValidateSafeCommandToken(id, out string safeId)) return;
                    ExecutePlayerCommand(TacSimSpaceCombatTactics.BuildSalvageTowCommand(safeId, release: false));
                };
                Hud.TacticalOverview.OnSpaceFriendlyHailClicked += id =>
                {
                    if (SpaceStage != null && SpaceStage.IsDockingActive) return;
                    if (!MushProtocol.TryValidateSafeCommandToken(id, out string safeId)) return;
                    ExecutePlayerCommand($"+tac/hail {safeId}");
                };
                Hud.TacticalOverview.OnSurfaceBeaconDriveClicked += (sx, sy) =>
                {
                    if (SurfaceStage != null && _ws != null && _ws.IsConnected)
                    {
                        Audio?.PlayUiClick();
                        Hud?.FloatingCallouts?.ShowCallout($"ROVER DRIVE -> ({sx},{sy})", new Color(0.32f, 0.96f, 1f, 1f), 1.5f);
                        _ws.SendLine($"+tv/{SurfaceStage.AddressedRigSlot} drive {sx},{sy} go");
                    }
                };
                Hud.TacticalOverview.OnArenaContactLockClicked += desig =>
                {
                    if (!MushProtocol.TryValidateSafeCommandToken(desig, out string safeDesig)) return;
                    HandleArenaCockpitVerb($"lock {safeDesig}");
                };
                Hud.TacticalOverview.OnArenaContactScanClicked += desig =>
                {
                    if (!MushProtocol.TryValidateSafeCommandToken(desig, out string safeDesig)) return;
                    HandleArenaCockpitVerb($"scan {safeDesig}");
                };
                Hud.TacticalOverview.OnArenaSpectatorUnitSelected += rosterIdx =>
                {
                    if (ArenaStage != null && ArenaStage.IsSpectatorTheaterActive)
                    {
                        ArenaStage.SelectReplayFocusUnit(rosterIdx);
                        Audio?.PlayUiClick();
                    }
                };
            }

            if (Wayfinder != null)
            {
                Wayfinder.OnArrivedAtDestination += destName =>
                {
                    if (Audio != null) Audio.PlayUiClick();
                    Hud?.AppendLogLine($"<color=#66FFAA>[WAYFINDER]</color> Arrived at <b>{MushProtocol.EscapeUnityRichText(destName)}</b>.");
                    Hud?.FloatingCallouts?.ShowCallout($"ARRIVED: {destName.ToUpperInvariant()}", new Color(0.35f, 1f, 0.68f, 1f));
                    Hud?.OpsDirectory?.SyncWayfinderBanner(ActiveStage);
                };
            }

            if (Hud.OpsDirectory != null)
            {
                Hud.OpsDirectory.OnPlotStationRoomRequested += (roomId, autoWalk) => PlotStationWayfinderRoute(roomId, autoWalk);
                Hud.OpsDirectory.OnPlotShipCompartmentRequested += (compId, autoWalk) => PlotShipWayfinderRoute(compId, autoWalk);
                Hud.OpsDirectory.OnStepWayfinderWalkRequested += StepActiveWayfinderWalk;
                Hud.OpsDirectory.OnClearWayfinderRequested += () =>
                {
                    Wayfinder?.ClearRoute();
                    Hud.OpsDirectory?.SyncWayfinderBanner(ActiveStage);
                };
                Hud.OpsDirectory.OnPresenceTargetRequested += (id, name, isPlayer) =>
                {
                    if (Hud?.UnitFrames == null || string.IsNullOrEmpty(name)) return;
                    Hud.UnitFrames.SetTarget(
                        isPlayer ? "PILOT" : "CAST",
                        isPlayer ? new Color(0.16f, 0.56f, 0.44f, 0.96f) : new Color(0.18f, 0.44f, 0.64f, 0.96f),
                        name,
                        isPlayer ? "Online Pilot (Room Presence)" : "Station / Ship Cast",
                        1f,
                        "IN ROOM",
                        new Color(0.24f, 0.78f, 0.58f, 0.95f),
                        "LOOK",
                        () => ExecutePlayerCommand($"look {name}"),
                        isPlayer ? "PAGE" : "SAY",
                        () =>
                        {
                            if (isPlayer)
                                Hud.PrefillChatInput($"page {name}=");
                            else
                                Hud.PrefillAddressToNpc(name);
                        });
                };
                Hud.OpsDirectory.OnPrefillChatRequested += prefix => Hud?.PrefillChatInput(prefix);
                Hud.OpsDirectory.OnCommandRequested += ExecutePlayerCommand;
                Hud.OpsDirectory.OnArenaActionRequested += HandleArenaCockpitVerb;
                Hud.OpsDirectory.OnOpenNpcQuestDialogRequested += npcId => Hud?.QuestJournal?.OpenNpcQuestDialog(npcId);
            }

            if (Hud.CommandPalette != null)
            {
                Hud.CommandPalette.OnCommandRequested += ExecutePlayerCommand;
                Hud.CommandPalette.OnPrefillCommandRequested += prefix => Hud?.PrefillChatInput(prefix);
                Hud.CommandPalette.OnPlotStationRoomRequested += roomId => PlotStationWayfinderRoute(roomId, autoWalk: true);
                Hud.CommandPalette.OnPlotShipCompartmentRequested += compId => PlotShipWayfinderRoute(compId, autoWalk: true);
                Hud.CommandPalette.OnInspectSolarPortRequested += portSlug => Hud.SolarMap?.FocusPort(portSlug);
                Hud.CommandPalette.OnArenaActionRequested += HandleArenaCockpitVerb;
                Hud.CommandPalette.OnReplayFollowUnitRequested += idx =>
                {
                    if (ArenaStage != null && ArenaStage.IsSpectatorTheaterActive)
                    {
                        ArenaStage.SelectReplayFocusUnit(idx);
                        BindCameraToArenaRig();
                        Hud?.ReplayHud?.RefreshView();
                    }
                };
                Hud.CommandPalette.OnUiActionRequested += act =>
                {
                    if (Audio != null) Audio.PlayUiClick();
                    switch (act)
                    {
                        case "ui:sheet": Hud.CharacterSheet?.SetOpen(true); break;
                        case "ui:inventory":
                        case "ui:cargo": Hud.InventoryModal?.SetOpen(true); break;
                        case "ui:solar_map": Hud.SolarMap?.SetOpen(true); break;
                        case "ui:ground_chart": Hud.GroundChart?.SetOpen(true); break;
                        case "ui:ops_dir": Hud.OpsDirectory?.SetOpen(true); break;
                        case "ui:social": Hud.SocialModal?.SetOpen(true); break;
                        case "ui:journal": Hud.QuestJournal?.SetOpen(true); break;
                        case "ui:scene_intel": Hud.SceneIntelModal?.SetOpen(true); break;
                        case "ui:keybinds": Hud.KeybindHelp?.SetOpen(true); break;
                        case "ui:options": Hud.DisplayOptions?.SetOpen(true); break;
                        case "ui:toggle_cinematic_hud": Hud.DisplayOptions?.ToggleCinematicHudMode(); break;
                        case "ui:cycle_cam": HandleCycleOrbitalCamera(); break;
                        case "ui:cycle_optics": CycleArenaOpticsZoom(); break;
                        case "ui:cycle_holo": CycleBridgeHoloTableMode(); break;
                        case "ui:toggle_overview": Hud.TacticalOverview?.ToggleVisible(); break;
                        case "ui:clear_wayfinder":
                            Wayfinder?.ClearRoute();
                            Hud.OpsDirectory?.SyncWayfinderBanner(ActiveStage);
                            break;
                    }
                };
            }

            if (Hud.KeybindHelp != null)
            {
                Hud.KeybindHelp.OnMacroTriggered += (lbl, cmd) => DispatchQuickMacroForTests(lbl, cmd);
            }

            if (Hud.SocialModal != null)
            {
                Hud.SocialModal.OnCommandRequested += ExecutePlayerCommand;
                Hud.SocialModal.OnPrefillChatRequested += prefix => Hud?.PrefillChatInput(prefix);
                Hud.SocialModal.OnRefreshWhoRequested += () =>
                {
                    if (_ws != null && _ws.IsConnected) _ws.SendWhoQuery();
                };
                Hud.SocialModal.OnRefreshMailRequested += folder =>
                {
                    if (_ws != null && _ws.IsConnected &&
                        (_ws.HasAdvertisedPanel("mail") || _ws.HasAdvertisedPanel("mail.list")))
                        _ws.SendMailListQuery(folder);
                };
                Hud.SocialModal.OnRefreshComsysRequested += () =>
                {
                    if (_ws != null && _ws.IsConnected &&
                        (_ws.HasAdvertisedPanel("comsys") || _ws.HasAdvertisedPanel("comsys.state")))
                        _ws.SendPanelSubscribe("comsys");
                };
                Hud.SocialModal.OnChannelBacklogRequested += channel =>
                {
                    if (_ws != null && _ws.IsConnected && !string.IsNullOrWhiteSpace(channel))
                        _ws.SendChannelBacklogQuery(channel, limit: 40);
                };
            }

            if (Hud.QuestJournal != null)
            {
                Hud.QuestJournal.OnCommandRequested += ExecutePlayerCommand;
                Hud.QuestJournal.OnPrefillCommandRequested += cmd => Hud?.PrefillChatInput(cmd);
                Hud.QuestJournal.OnWayfinderRoomRequested += targetRoom =>
                {
                    string resolvedRoom = targetRoom;
                    if (StationWorld != null)
                    {
                        bool needsOrigin = Hud.QuestJournal.NeedsOriginPortProcurement(TradeState);
                        bool needsExp = Hud.QuestJournal.NeedsSurfaceExpeditionBoarding();
                        if (StationWorld.TryResolveLocalQuestRoom(targetRoom, needsOrigin, needsExp, out string localRoom, out _))
                            resolvedRoom = localRoom;
                    }
                    if (!string.IsNullOrEmpty(resolvedRoom))
                        PlotStationWayfinderRoute(resolvedRoom, autoWalk: false, isQuestObjective: true);
                };
                Hud.QuestJournal.OnQuestsPanelUpdated += () =>
                {
                    StationWorld?.RefreshQuestMarkersForRecoveryState(IsStep6RigRecoveryRequired());
                    SyncMinimapQuestObjective();
                    SyncQuestDestinationToBridgeHolo();
                    if (Player != null)
                    {
                        if (Player.FocusedInteractable != null)
                            Hud?.SetFocusedInteractable(Player.FocusedInteractable);
                        if (Player.EffectiveTarget != null)
                            SyncTargetFrameForInteractable(Player.EffectiveTarget);
                    }
                };
                Hud.QuestJournal.OnQuestMilestoneReached += HandleQuestMilestoneReached;
            }

            if (Hud.SceneIntelModal != null)
            {
                Hud.SceneIntelModal.BindArena(ArenaStage);
                Hud.SceneIntelModal.OnCommandRequested += ExecutePlayerCommand;
                Hud.SceneIntelModal.OnRefreshScenesRequested += () =>
                {
                    if (_ws != null && _ws.IsConnected && _ws.HasAdvertisedPanel("scenes"))
                        _ws.SendPanelSubscribe("scenes");
                };
                Hud.SceneIntelModal.OnRefreshContactsRequested += () =>
                {
                    if (_ws != null && _ws.IsConnected && _ws.HasAdvertisedPanel("tactics.contacts"))
                        _ws.SendPanelSubscribe("tactics.contacts");
                };
                Hud.SceneIntelModal.OnLocalPlayerTurnStarted += title =>
                {
                    Audio?.PlayMarketChime();
                    Hud?.FloatingCallouts?.ShowCallout($"YOUR TURN: {title.ToUpperInvariant()} [L]", new Color(0.35f, 1f, 0.68f, 1f), 2.4f);
                };
            }

            _contentSync.OnSyncLog += msg =>
            {
                if (Hud != null)
                    Hud.AppendLogLine($"<color=#77CCFF>[PACK SYNC]</color> {MushProtocol.EscapeUnityRichText(msg)}");
            };
            _contentSync.OnPacksUpdated += _ => RefreshLoadedContentAfterSync();

            _ws.OnHelloReceived += () =>
            {
                _contentSync.RequestManifestOverWebSocket(_ws, Time.realtimeSinceStartup);
                // Note: `MushWsClient.SubscribeStandardPanels()` already subscribes to `sky.chart` on `hello`.
                _ws.SendWhoQuery();
                _ws.SendCommandsQuery();
                _ws.SendNarrativeBacklogQuery(null, 30);
                if (_ws.HasAdvertisedPanel("mail") || _ws.HasAdvertisedPanel("mail.list"))
                    _ws.SendMailListQuery(Hud?.SocialModal?.ActiveMailFolder);
                if (_ws.HasAdvertisedPanel("comsys") || _ws.HasAdvertisedPanel("comsys.state"))
                    _ws.SendPanelSubscribe("comsys");
                if (_ws.HasAdvertisedPanel("tacsim.quests"))
                    _ws.SendPanelSubscribe("tacsim.quests");
                if (_ws.HasAdvertisedPanel("tacsim.marks"))
                    _ws.SendPanelSubscribe("tacsim.marks");
                if (_ws.HasAdvertisedPanel("tacsim.avatar"))
                    _ws.SendPanelSubscribe("tacsim.avatar");
                if (_ws.HasAdvertisedPanel("port.trade"))
                    RequestPortTradeRefresh();
                Hud?.CharacterSheet?.ResetVitalsWatermarks();
                // Review B-38: Clear stale remote avatars and reset local avatar state on character switch/hello.
                StationWorld?.ClearRemoteAvatars();
                ShipInterior?.ClearRemoteAvatars();
                _pendingSysQueries.Clear();
                _mailReadState = MailReadFenceState.Idle;
                _inRecapStream = false;
                RequestLiveSheetHydration();
                RequestLiveVitalsAndUnitHydration();
            };
            _ws.OnWhoReceived += list => Hud?.SocialModal?.ApplyWhoEntries(list);
            _ws.OnMailNoticeReceived += unread =>
            {
                Hud?.SocialModal?.ApplyMailNotice(unread);
                if (unread > 0)
                    Hud?.FloatingCallouts?.ShowCallout($"IC MAIL: {unread} UNREAD [O]", new Color(1f, 0.86f, 0.36f, 1f), 2.2f);
            };
            _ws.OnRoomReceived += HandleServerRoomView;
            _ws.OnNarrativeReceived += HandleServerNarrative;
            _ws.OnChannelReceived += HandleServerChannel;
            _ws.OnComposingReceived += HandleServerComposing;
            _ws.OnSystemLineWithMarkupReceived += HandleServerSystemLine;
            _ws.OnPanelUpdated += HandleServerPanelUpdated;
            _ws.OnServerRequestReceived += req => { if (Hud != null) Hud.ShowServerRequestModal(req); };
            _ws.OnConnectionStatusChanged += status =>
            {
                if (Hud != null)
                    Hud.AppendLogLine($"<color=#88CCFF>[NET]</color> {MushProtocol.EscapeUnityRichText(MushAuthClient.RedactSensitiveTokens(status))}");
            };
            _ws.OnFatalSessionEnded += HandleFatalSessionEnded;
            _ws.OnLineSent += line => Hud?.ChatOfferSent(line);
            _ws.OnCommandRejected += reason =>
            {
                // Review B-150: Transport/command rejection aborts any in-flight batch queue.
                NotifyBatchQueues(reason ?? "Command rejected.", isError: true);
                if (Hud != null && !string.IsNullOrEmpty(reason))
                    Hud.AppendLogLine($"<color=#FF8866>[INPUT]</color> {MushProtocol.EscapeUnityRichText(reason)}");
            };
        }

        private string ActiveAvatarCharacterKey =>
            !string.IsNullOrEmpty(_ws?.ActiveCharacter?.Id)
                ? _ws.ActiveCharacter.Id
                : _pendingAvatarCharacterKey;
        private string _pendingAvatarCharacterKey = string.Empty;

        /// <summary>One save of the picked look for each session, when the server holds none.</summary>
        private bool _ownAvatarSent;

        /// <summary>Takes the server's look for this character, or the default after a reset (null).</summary>
        private void AdoptOwnAvatar(TacSimAvatarProfile look, string characterId)
        {
            string storedWire = look != null ? look.ToWireSpec() : string.Empty;
            if (look != null)
                look.SaveLocal(characterId);
            else
            {
                TacSimAvatarProfile.ClearLocal(characterId);
                look = TacSimAvatarProfile.CreateDefault();
                Hud?.SelectAvatar(look.Archetype);
            }
            if (Hud?.CharacterSheet != null && !Hud.CharacterSheet.AdoptServerAvatar(look, storedWire)) return;
            _activeAvatarProfile = look;
            _activeAvatarPreset = look.Archetype;
            Player?.VisualSpawner?.BuildAvatarVisual(AssetCatalog, look);
        }

        /// <summary>
        /// The server holds no look for this character. One picked at login stays, and goes to the server once. One
        /// that the server held before was reset, perhaps on another device, and goes here as well.
        /// </summary>
        private void AnswerNoStoredAvatar(string characterId)
        {
            if (_ownAvatarSent) return;
            if (Hud?.CharacterSheet != null && !Hud.CharacterSheet.HasUnsentAvatar)
            {
                AdoptOwnAvatar(null, characterId);
                return;
            }
            string wire = (Hud?.CharacterSheet?.CommittedAvatarProfile ?? _activeAvatarProfile).ToWireSpec();
            if (wire == TacSimAvatarProfile.CreateDefault().ToWireSpec()) return;
            if (Hud?.SceneIntelModal != null && Hud.SceneIntelModal.HoldsVoidOffer) return;
            _ownAvatarSent = true;
            string line = $"+avatar/set {wire}";
            OnCommandDispatched?.Invoke(line);
            if (_ws != null && _ws.IsConnected) _ws.SendLine(line);
        }

        private static bool IsLikelySilentTradeModalReplyLine(string trimmed)
        {
            if (string.IsNullOrEmpty(trimmed)) return false;
            return trimmed.StartsWith("The works here:", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("The yard here:", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Order ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Quote ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Contract ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Haul ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Escort ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("No ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Nothing ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Open ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Recent ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Showing ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Bay ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Core ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Debt", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("You owe", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("You hold no", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Shipyard:", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Works:", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Slots:", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Listing ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Account ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Approval ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Request ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Hold ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Obligation ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("(store [ECONOMY FROZEN])", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("... and ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("asset #", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("vault #", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Unit permission ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("More: @unitgrant/", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("(more — @asset/", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Facility #", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("(no facilities)", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("(no work orders)", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("(more: @facility/", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("(more: @wo/", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("(more: @deposit/", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("(nothing here)", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("deposit#", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("claim#", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("grade band ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Extraction license ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("No extraction license ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("This server issues no extraction", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Wreck #", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("(nothing to recover)", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("Reservations at ", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("vault#", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("wo#", StringComparison.OrdinalIgnoreCase) ||
                   trimmed.StartsWith("{\"id\":", StringComparison.Ordinal) ||
                   trimmed.StartsWith("#", StringComparison.Ordinal);
        }

        private enum MailReadFenceState { Idle = 0, Header = 1, Body = 2 }

        private struct PendingSysQueryWindow
        {
            public float ExpiresAtUnscaled;
            public bool Silent;
        }

        internal const float PendingSysQueryWindowSeconds = 6.0f;
        // Review B-150 / B-154: Coordinator-level commit-paced batch queue for turnaround buys.
        private readonly TacSimBatchCommandQueue _coordinatorBatchQueue = new TacSimBatchCommandQueue();
        public TacSimBatchCommandQueue CoordinatorBatchQueueForTests => _coordinatorBatchQueue;
        // The highest listing id that a further market page was asked after; 0 when none was. Every such page
        // lies below it, one that is answered twice included.
        private ulong _tradePageAskedAfter;
        private float _lastVisibleCommandUnscaled = -100f;
        private readonly Dictionary<string, PendingSysQueryWindow> _pendingSysQueries =
            new Dictionary<string, PendingSysQueryWindow>(StringComparer.Ordinal);
        private MailReadFenceState _mailReadState = MailReadFenceState.Idle;
        private bool _inRecapStream;

        private static readonly System.Text.RegularExpressions.Regex RxMailHeaderStart =
            new System.Text.RegularExpressions.Regex(@"^MAIL:\s+Message\s+\d+\s+in\s+", System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        private static readonly System.Text.RegularExpressions.Regex RxMailHeaderField =
            new System.Text.RegularExpressions.Regex(@"^(?:From|To|Date|Subject|In-Reply-To|Transit):", System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        private static readonly System.Text.RegularExpressions.Regex RxRecapHeader =
            new System.Text.RegularExpressions.Regex(@"^Recap of .+ \(scene #\d+\)", System.Text.RegularExpressions.RegexOptions.Compiled | System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        internal void RecordOutboundPendingParsers(string cmd, bool isSilent)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return;
            string trimmed = cmd.Trim();
            Hud?.EconomyPanels?.HistoryReply.Ask(trimmed, TradeState?.ActiveVenue);
            int sp = trimmed.IndexOf(' ');
            string head = (sp > 0 ? trimmed.Substring(0, sp) : trimmed).ToLowerInvariant();
            float expires = Time.unscaledTime + PendingSysQueryWindowSeconds;

            void Arm(string fam)
            {
                bool keepSilent = isSilent;
                if (_pendingSysQueries.TryGetValue(fam, out var prev) && Time.unscaledTime <= prev.ExpiresAtUnscaled && !prev.Silent)
                    keepSilent = false;
                _pendingSysQueries[fam] = new PendingSysQueryWindow { ExpiresAtUnscaled = expires, Silent = keepSilent };
            }

            // Review B-161 & B-163: Complete command-head mapping for all scoped Sys parser families.
            if (head == "+party" || head.StartsWith("+party/") || head == "+law" || head.StartsWith("+law/") || head == "+hull/box" || head == "+notes" || head == "+note" || head.StartsWith("+note/"))
                Arm("squadAndLog");
            else if (head == "+home" || head.StartsWith("+home/") || head == "+guest" || head.StartsWith("+guest/") || head == "+stations" || head == "+focus" || head.StartsWith("+focus/") || head == "+relay" || head.StartsWith("+relay/"))
                Arm("quartersAndRelay");
            else if (head == "+travel" || head.StartsWith("+travel/") || head == "+stakeout" || head.StartsWith("+stakeout/") || head == "+intercept" || head.StartsWith("+intercept/") || head == "+seat" || head.StartsWith("+seat/") || head == "+orders" || head.StartsWith("+orders/") || head == "+order" || head == "+crewcall" || head.StartsWith("+crewcall/"))
                Arm("travelSeatsOrders");
            else if (head == "+relaypair" || head.StartsWith("+relaypair/") || head == "+relayfleet" || head.StartsWith("+relayfleet/") || head == "+muster" || head.StartsWith("+muster/"))
                Arm("relayFoundryMuster");
            else if (head == "+factions" || head == "+faction" || head.StartsWith("+faction/") || head == "+standing" || head.StartsWith("+standing/") || head == "+clocks" || head == "+territory" || head == "+operation" || head.StartsWith("+operation/") || head == "+chronicle" || head.StartsWith("+chronicle/"))
                Arm("worldAffairs");
            else if (head == "+record" || head.StartsWith("+record/") || head == "+enduser" || head.StartsWith("+enduser/") || head == "+jobs" || head == "+job" || head.StartsWith("+job/") || head == "+request")
                Arm("compliance");
            else if (head == "+scene" || head.StartsWith("+scene/") || head == "+recap" || head.StartsWith("+recap/") || head == "+intel" || head.StartsWith("+intel/") || head == "+npc" || head.StartsWith("+npc/") || head == "+timestop" || head.StartsWith("+timestop/"))
                Arm("sceneNpcIntel");
            else if (head == "+field" || head.StartsWith("+field/") || head == "+tv" || head.StartsWith("+tv/"))
            {
                Arm("fieldRigs");
                Hud?.SceneIntelModal?.NoteRigsAsked(trimmed);
            }
            else if (head == "+build" || head.StartsWith("+build/"))
                Arm("siteBuilder");
            else if (head == "sim" && trimmed.Length > 3 && trimmed.Substring(3).TrimStart().StartsWith("history", StringComparison.OrdinalIgnoreCase))
                Arm("simHistory");
            else if (head == "+quest" || head.StartsWith("+quest/"))
                Arm("quests");
            else if (head == "+market" || head.StartsWith("+market/") || head == "+works" || head.StartsWith("+works/") || head == "+yard" || head.StartsWith("+yard/") || head == "+debts" || head.StartsWith("+debts/") || head == "+bay" || head.StartsWith("+bay/") || head == "+core" || head.StartsWith("+core/") || head == "+haul" || head.StartsWith("+haul/") || head == "+escort" || head.StartsWith("+escort/") || head == "+survey" || head.StartsWith("+survey/") || head == "+passage" || head.StartsWith("+passage/") || head == "+sortie" || head.StartsWith("+sortie/") || head == "+locker" || head.StartsWith("+locker/") || head == "@account" || head.StartsWith("@account/") || head == "@econ" || head.StartsWith("@econ/") || head == "@hold" || head.StartsWith("@hold/") || head == "@obligation" || head.StartsWith("@obligation/") || head == "@contract" || head.StartsWith("@contract/") || head == "@asset" || head.StartsWith("@asset/") || head == "@vault" || head.StartsWith("@vault/") || head == "@unitgrant" || head.StartsWith("@unitgrant/") || head == "@facility" || head.StartsWith("@facility/") || head == "@wo" || head.StartsWith("@wo/") || head == "@deposit" || head.StartsWith("@deposit/") || head == "@survey" || head == "@claim" || head.StartsWith("@claim/") || head == "@extract" || head.StartsWith("@extract/") || head == "@license" || head.StartsWith("@license/") || head == "@licence" || head.StartsWith("@licence/") || head == "@salvage" || head.StartsWith("@salvage/") || head == "@inv" || head.StartsWith("@inv/") || head == "@station" || head.StartsWith("@station/") || head == "@corridor" || head.StartsWith("@corridor/") || head == "@tacsim/time" || head.StartsWith("@tacsim/pack") || head == "+minds" || head.StartsWith("+minds/") || head == "@journey" || head.StartsWith("@journey/") || head == "@mind" || head.StartsWith("@mind/") || head == "@recovery" || head.StartsWith("@recovery/") || head == "+contacts" || head == "+contact" || head == "+order/report" || head == "@prop/envelopes" || head == "@formation" || head.StartsWith("@formation/") || head == "@force" || head.StartsWith("@force/") || head == "@op" || head.StartsWith("@op/"))
                Arm("tradeMarket");
            else if (head == "+ship" || head.StartsWith("+ship/"))
                Arm("sailingOrders");
            else if (head == "+coop" || head.StartsWith("+coop/") || head == "+credit" || head.StartsWith("+credit/") || head == "+license" || head.StartsWith("+license/"))
                Arm("coopCredit");
            else if (head == "+mine" || head.StartsWith("+mine/") || head == "+claim" || head.StartsWith("+claim/") || head == "+registry" || head.StartsWith("+registry/"))
                Arm("miningClaims");
            else if (head == "+helm" || head.StartsWith("+helm/") || head == "+tac" || head.StartsWith("+tac/") || head == "+salvage" || head.StartsWith("+salvage/"))
                Arm("spaceHelm");
        }

        private bool TryGetPendingParser(string fam, out bool isSilent)
        {
            isSilent = false;
            if (!_pendingSysQueries.TryGetValue(fam, out var w))
                return false;
            if (Time.unscaledTime > w.ExpiresAtUnscaled)
            {
                _pendingSysQueries.Remove(fam);
                return false;
            }
            isSilent = w.Silent;
            return true;
        }

        private void Update()
        {
            if (_ws != null)
            {
                _ws.PumpMainThread();
                _contentSync?.PumpPackQueue(_ws, Time.realtimeSinceStartup);
                if (Hud != null && _ws.State != _lastBadgeState)
                {
                    _lastBadgeState = _ws.State;
                    Hud.SetConnectionBadge(_ws.State);
                    if (!_ws.IsConnected)
                        ClearAllBatchQueues();
                }
            }
            TickBatchQueueWatchdogs(Time.unscaledTime);
            TacSimSecondPress.Tick();

            bool textFocused = Hud != null && Hud.IsTextInputFocused;
            _stageDirector?.SyncFrame(_isAboardShip, textFocused);

            if (!textFocused && Audio != null &&
                (Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl)) &&
                Input.GetKeyDown(KeyCode.M))
            {
                bool muted = Audio.ToggleMuted();
                if (Hud != null)
                    Hud.AppendLogLine(muted
                        ? "<color=#88CCFF>[AUDIO]</color> Master audio muted (Ctrl+M to unmute)."
                        : "<color=#88CCFF>[AUDIO]</color> Master audio unmuted.");
            }

            if (_stageDirector != null &&
                (_stageDirector.CurrentStage == TacSimActiveStage.StationWalk ||
                 _stageDirector.CurrentStage == TacSimActiveStage.ShipInteriorWalk))
            {
                Sync3DPositionWithServer();
            }

            if (_pendingPostTradeRefreshAt > 0f && Time.unscaledTime >= _pendingPostTradeRefreshAt)
            {
                _pendingPostTradeRefreshAt = -1f;
                if (_ws != null && _ws.IsConnected && _ws.HasAdvertisedPanel("port.trade"))
                {
                    _ws.SendPanelSubscribe("port.trade");
                }
            }

            if (Hud != null && SpaceStage != null)
            {
                SyncMmorpgHudFramesAndMinimap();
                bool pilotDocking = Player != null && Player.IsSeatedAtHelm && SpaceStage.IsDockingActive;
                Hud.UpdateDockingHud(pilotDocking ? SpaceStage.ActiveDockingSession : null, SpaceStage.GuidanceAssistEnabled);
            }
        }

        private void OnDestroy()
        {
            _ws?.Dispose();
        }

        private float _nextUnitFrameSyncAt;
        private PlayerAvatarPreset _activeAvatarPreset = PlayerAvatarPreset.StellarTrooperFemale;
        private TacSimAvatarProfile _activeAvatarProfile = TacSimAvatarProfile.CreateDefault();
        internal TacSimAvatarProfile ActiveAvatarProfileForTests => _activeAvatarProfile;

        private void PlotStationWayfinderRoute(string targetRoomEntry, bool autoWalk, bool isQuestObjective = false)
        {
            if (StationWorld == null || string.IsNullOrEmpty(targetRoomEntry)) return;
            if (string.Equals(targetRoomEntry, StationWorld.ActiveRoomEntryId, StringComparison.OrdinalIgnoreCase)) return;

            Vector3 pPos = Player != null ? Player.transform.position : StationWorld.GetRoomSpawnPosition(StationWorld.ActiveRoomEntryId);
            bool plotted = Wayfinder != null && Wayfinder.PlotStationRoute(StationWorld, StationWorld.ActiveRoomEntryId, targetRoomEntry, pPos, isQuestObjective);
            if (!plotted) return;

            if (Audio != null) Audio.PlayUiClick();
            Hud?.Minimap?.SnapToActiveStationFloor();
            Hud?.OpsDirectory?.SyncWayfinderBanner(ActiveStage);
            string tag = isQuestObjective
                ? "<color=#FFDD44>[QUEST WAYFINDER]</color>"
                : "<color=#66EEFF>[WAYFINDER]</color>";
            Hud?.AppendLogLine($"{tag} 3D trail active to <b>{MushProtocol.EscapeUnityRichText(Wayfinder.TargetDisplayName)}</b> ({Wayfinder.RemainingHops} hop{(Wayfinder.RemainingHops == 1 ? "" : "s")}).");

            if (autoWalk)
                StepActiveWayfinderWalk();
        }

        private void PlotShipWayfinderRoute(string targetComp, bool autoWalk)
        {
            if (ShipInterior == null || string.IsNullOrEmpty(targetComp)) return;
            if (string.Equals(targetComp, ShipInterior.ActiveCompartmentId, StringComparison.OrdinalIgnoreCase)) return;

            Vector3 pPos = Player != null ? Player.transform.position : ShipInterior.GetCompartmentSpawnWorldPos(ShipInterior.ActiveCompartmentId);
            bool plotted = Wayfinder != null && Wayfinder.PlotShipRoute(ShipInterior, ShipInterior.ActiveCompartmentId, targetComp, pPos);
            if (!plotted) return;

            if (Audio != null) Audio.PlayUiClick();
            Hud?.Minimap?.SnapToActiveStationFloor();
            Hud?.OpsDirectory?.SyncWayfinderBanner(ActiveStage);
            Hud?.AppendLogLine($"<color=#66EEFF>[WAYFINDER]</color> Ship deck trail active to <b>{MushProtocol.EscapeUnityRichText(Wayfinder.TargetDisplayName)}</b> ({Wayfinder.RemainingHops} hop{(Wayfinder.RemainingHops == 1 ? "" : "s")}).");

            if (autoWalk)
                StepActiveWayfinderWalk();
        }

        private void StepActiveWayfinderWalk()
        {
            if (Wayfinder == null || !Wayfinder.HasActiveRoute) return;
            if (Wayfinder.Scope == WayfinderScope.Station && StationWorld != null)
            {
                Hud?.Minimap?.SnapToActiveStationFloor();
                var path = StationWorld.FindExitPath(StationWorld.ActiveRoomEntryId, Wayfinder.TargetId);
                if (path != null && path.Count > 0)
                {
                    var first = _navWalker.PlanAndDispatchOne(NavWalkerScope.Station, _serverStationRoomEntry, path, Time.time);
                    if (first.HasValue)
                        DispatchNavHop(first.Value, 0.35f);
                }
            }
            else if (Wayfinder.Scope == WayfinderScope.Ship && ShipInterior != null)
            {
                var path = ShipInterior.FindExitPath(ShipInterior.ActiveCompartmentId, Wayfinder.TargetId);
                if (path != null && path.Count > 0)
                {
                    var first = _navWalker.PlanAndDispatchOne(NavWalkerScope.Ship, _serverShipCompartment, path, Time.time);
                    if (first.HasValue)
                        DispatchNavHop(first.Value, 0.35f);
                }
            }
        }

        private void SyncTargetFrameForInteractable(WorldInteractable wi)
        {
            if (Hud?.UnitFrames == null) return;
            if (ActiveStage != TacSimActiveStage.StationWalk && ActiveStage != TacSimActiveStage.ShipInteriorWalk)
            {
                TargetRing?.ClearTarget();
                return;
            }
            if (wi == null || !wi.isActiveAndEnabled)
            {
                TargetRing?.ClearTarget();
                Hud.UnitFrames.ClearTarget();
                return;
            }

            TargetRing?.SetTarget(wi);

            float distM = Player != null
                ? Vector3.Distance(Player.transform.position, wi.transform.position)
                : 0f;
            bool inRange = distM <= wi.maxInteractDistance;
            float rangeFrac = Mathf.Clamp01(1f - (distM / 28f));

            if (wi.kind == InteractableKind.NpcActor)
            {
                string rawName = !string.IsNullOrEmpty(wi.commandOrKey)
                    ? wi.commandOrKey
                    : (wi.promptTitle ?? "Actor").Replace("Talk to ", string.Empty);
                string safeName = MushProtocol.TryValidateSafeKeywordOrName(rawName, out string validName) ? validName : string.Empty;
                string lookCmd = !string.IsNullOrEmpty(safeName) ? $"look {safeName}" : "look";

                if (wi.isRemotePlayer)
                {
                    Hud.UnitFrames.SetTarget(
                        "PILOT",
                        new Color(0.14f, 0.56f, 0.72f, 0.96f),
                        rawName,
                        !string.IsNullOrEmpty(wi.promptSubtitle) ? wi.promptSubtitle : "Online Pilot",
                        inRange ? 1f : rangeFrac,
                        inRange ? $"{distM:0.0}m — IN RANGE" : $"{distM:0.0}m — PILOT",
                        new Color(0.24f, 0.78f, 0.94f, 0.95f),
                        "PAGE",
                        () => Hud.PrefillChatInput(!string.IsNullOrEmpty(safeName) ? $"page {safeName}=" : "page "),
                        "LOOK",
                        () => ExecutePlayerCommand(lookCmd),
                        "MAIL",
                        () => Hud.SocialModal?.OpenComposeMailTo(safeName));
                    return;
                }

                MushNpcQuestMarker qm = null;
                int extraQuestCount = 0;
                if (Hud.QuestJournal != null)
                    Hud.QuestJournal.TryGetNpcRoomQuestMarker(wi.actorId, rawName, out qm, out extraQuestCount);

                if (qm != null)
                {
                    string openNpcId = !string.IsNullOrEmpty(qm.NpcId) ? qm.NpcId : wi.actorId;
                    int stepNo = TacSimQuestJournal.GuidedStepNumber(qm.QuestKey);
                    string stepSuffix = stepNo > 0 ? $" [Step {stepNo}/7]" : string.Empty;
                    string moreSuffix = extraQuestCount > 0 ? $" (+{extraQuestCount} more)" : string.Empty;
                    bool isTurnIn = string.Equals(qm.Marker, "turn_in", StringComparison.OrdinalIgnoreCase);
                    bool isAvailable = string.Equals(qm.Marker, "available", StringComparison.OrdinalIgnoreCase);
                    string qTitle = !string.IsNullOrEmpty(qm.QuestTitle) ? qm.QuestTitle : "Quest";
                    bool isRecoverRig = isTurnIn &&
                                        IsStep6RigRecoveryRequired() &&
                                        (string.IsNullOrEmpty(qm.QuestKey) ||
                                         qm.QuestKey.IndexOf("surface_mining", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                         stepNo == 6);

                    if (isRecoverRig)
                    {
                        Hud.UnitFrames.SetTarget(
                            "[!]",
                            new Color(0.68f, 0.22f, 0.20f, 0.98f),
                            rawName,
                            $"Recover Rig First: {qTitle}{stepSuffix}{moreSuffix}",
                            inRange ? 1f : rangeFrac,
                            "RECOVER RIG (+tv/1 recover go)",
                            new Color(1.0f, 0.47f, 0.40f, 0.96f),
                            "RECOVER RIG",
                            () => ExecutePlayerCommand("+tv/1 recover go"),
                            "TALK",
                            () => OpenNpcConversationModal(wi),
                            "LOOK",
                            () => ExecutePlayerCommand(lookCmd));
                        return;
                    }
                    if (isTurnIn)
                    {
                        Hud.UnitFrames.SetTarget(
                            "[?]",
                            new Color(0.14f, 0.58f, 0.34f, 0.98f),
                            rawName,
                            $"Turn In: {qTitle}{stepSuffix}{moreSuffix}",
                            inRange ? 1f : rangeFrac,
                            inRange ? $"{distM:0.0}m — [E] TURN IN" : $"{distM:0.0}m — WALK CLOSER",
                            new Color(0.22f, 0.84f, 0.48f, 0.95f),
                            "TURN IN",
                            () =>
                            {
                                if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(openNpcId))
                                    HandleWorldInteractable(wi);
                            },
                            "TALK",
                            () => OpenNpcConversationModal(wi),
                            "LOOK",
                            () => ExecutePlayerCommand(lookCmd));
                        return;
                    }
                    if (isAvailable)
                    {
                        Hud.UnitFrames.SetTarget(
                            "[!]",
                            new Color(0.72f, 0.50f, 0.12f, 0.98f),
                            rawName,
                            $"Offer: {qTitle}{stepSuffix}{moreSuffix}",
                            inRange ? 1f : rangeFrac,
                            inRange ? $"{distM:0.0}m — [E] QUEST" : $"{distM:0.0}m — WALK CLOSER",
                            new Color(0.94f, 0.74f, 0.22f, 0.95f),
                            "QUEST",
                            () =>
                            {
                                if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(openNpcId))
                                    HandleWorldInteractable(wi);
                            },
                            "TALK",
                            () => OpenNpcConversationModal(wi),
                            "LOOK",
                            () => ExecutePlayerCommand(lookCmd));
                        return;
                    }
                    var activeForNpc = Hud.QuestJournal.FindActiveQuestForNpc(openNpcId, rawName);
                    QuestTradeNeed npcRestockNeed = default;
                    bool hasNpcRestock = activeForNpc != null &&
                                         !activeForNpc.CanFinishNow &&
                                         !activeForNpc.ReadyToFinish &&
                                         Hud.QuestJournal.TryGetQuestPreflightReadinessSummary(activeForNpc, out _, out bool npcPfStocked) &&
                                         !npcPfStocked &&
                                         Hud.QuestJournal.TryGetOriginPortRestockNeed(activeForNpc, out npcRestockNeed);
                    if (hasNpcRestock)
                    {
                        Hud.UnitFrames.SetTarget(
                            "[!]",
                            new Color(0.68f, 0.46f, 0.10f, 0.98f),
                            rawName,
                            $"Active: {qTitle}{stepSuffix}{moreSuffix}",
                            inRange ? 1f : rangeFrac,
                            $"RESTOCK {npcRestockNeed.CommoditySlug.ToUpperInvariant()} — {npcRestockNeed.RoomName}",
                            new Color(0.96f, 0.78f, 0.28f, 0.96f),
                            "TALK",
                            () => OpenNpcConversationModal(wi),
                            "EXCHANGE",
                            () => ExecutePlayerCommand("ui:open_exchange"),
                            "QUEST",
                            () =>
                            {
                                if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(openNpcId))
                                    Hud?.QuestJournal?.ToggleOpen();
                            });
                        return;
                    }
                    string npcRefitCmd = string.Empty;
                    bool npcRefitReady = false;
                    bool hasNpcRefit = activeForNpc != null &&
                                       !activeForNpc.CanFinishNow &&
                                       !activeForNpc.ReadyToFinish &&
                                       Hud.QuestJournal.TryGetSuggestedCommand(activeForNpc, out _, out npcRefitCmd) &&
                                       npcRefitCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase) &&
                                       Hud.QuestJournal.TryGetQuestHoldReadinessSummary(activeForNpc, out _, out npcRefitReady);
                    if (hasNpcRefit)
                    {
                        if (!npcRefitReady)
                        {
                            Hud.UnitFrames.SetTarget(
                                "[!]",
                                new Color(0.68f, 0.46f, 0.10f, 0.98f),
                                rawName,
                                $"Active: {qTitle}{stepSuffix}{moreSuffix}",
                                inRange ? 1f : rangeFrac,
                                "CLEAR HOLD — SELL CARGO & STORES",
                                new Color(0.96f, 0.78f, 0.28f, 0.96f),
                                "TALK",
                                () => OpenNpcConversationModal(wi),
                                "EXCHANGE",
                                () => ExecutePlayerCommand("ui:open_exchange"),
                                "QUEST",
                                () =>
                                {
                                    if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(openNpcId))
                                        Hud?.QuestJournal?.ToggleOpen();
                                });
                        }
                        else
                        {
                            string refitCmdCapture = npcRefitCmd;
                            Hud.UnitFrames.SetTarget(
                                "[Q]",
                                new Color(0.14f, 0.58f, 0.34f, 0.98f),
                                rawName,
                                $"Active: {qTitle}{stepSuffix}{moreSuffix}",
                                inRange ? 1f : rangeFrac,
                                $"READY TO REFIT ({refitCmdCapture})",
                                new Color(0.22f, 0.84f, 0.48f, 0.96f),
                                "TALK",
                                () => OpenNpcConversationModal(wi),
                                "REFIT",
                                () => ExecutePlayerCommand(refitCmdCapture),
                                "QUEST",
                                () =>
                                {
                                    if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(openNpcId))
                                        Hud?.QuestJournal?.ToggleOpen();
                                });
                        }
                        return;
                    }
                    TacSimQuestJournal.NpcQuestQuickActionKind npcQuickKind = TacSimQuestJournal.NpcQuestQuickActionKind.None;
                    string npcSailPortId = string.Empty;
                    string npcSailPortLabel = string.Empty;
                    if (activeForNpc != null &&
                        !activeForNpc.CanFinishNow &&
                        !activeForNpc.ReadyToFinish &&
                        Hud.QuestJournal.TryGetNpcQuestQuickAction(activeForNpc, out npcQuickKind, out npcSailPortId, out npcSailPortLabel))
                    {
                        if (npcQuickKind == TacSimQuestJournal.NpcQuestQuickActionKind.CoopEnroll)
                        {
                            Hud.UnitFrames.SetTarget(
                                "[Q]",
                                new Color(0.14f, 0.58f, 0.34f, 0.98f),
                                rawName,
                                $"Active: {qTitle}{stepSuffix}{moreSuffix}",
                                inRange ? 1f : rangeFrac,
                                "ENROLL CO-OP (+coop)",
                                new Color(0.22f, 0.84f, 0.48f, 0.96f),
                                "TALK",
                                () => OpenNpcConversationModal(wi),
                                "CO-OP",
                                () => ExecutePlayerCommand("ui:open_coop_enrol"),
                                "QUEST",
                                () =>
                                {
                                    if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(openNpcId))
                                        Hud?.QuestJournal?.ToggleOpen();
                                });
                            return;
                        }
                        if (npcQuickKind == TacSimQuestJournal.NpcQuestQuickActionKind.ExchangeBuy)
                        {
                            Hud.UnitFrames.SetTarget(
                                "[!]",
                                new Color(0.68f, 0.46f, 0.10f, 0.98f),
                                rawName,
                                $"Active: {qTitle}{stepSuffix}{moreSuffix}",
                                inRange ? 1f : rangeFrac,
                                "BUY CARGO / SUPPLIES — EXCHANGE",
                                new Color(0.96f, 0.78f, 0.28f, 0.96f),
                                "TALK",
                                () => OpenNpcConversationModal(wi),
                                "EXCHANGE",
                                () => ExecutePlayerCommand("ui:open_exchange"),
                                "QUEST",
                                () =>
                                {
                                    if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(openNpcId))
                                        Hud?.QuestJournal?.ToggleOpen();
                                });
                            return;
                        }
                        if (npcQuickKind == TacSimQuestJournal.NpcQuestQuickActionKind.DestSell)
                        {
                            Hud.UnitFrames.SetTarget(
                                "[Q]",
                                new Color(0.14f, 0.58f, 0.34f, 0.98f),
                                rawName,
                                $"Active: {qTitle}{stepSuffix}{moreSuffix}",
                                inRange ? 1f : rangeFrac,
                                "SELL CARGO AT EXCHANGE",
                                new Color(0.22f, 0.84f, 0.48f, 0.96f),
                                "TALK",
                                () => OpenNpcConversationModal(wi),
                                "SELL",
                                () => ExecutePlayerCommand("ui:open_exchange"),
                                "QUEST",
                                () =>
                                {
                                    if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(openNpcId))
                                        Hud?.QuestJournal?.ToggleOpen();
                                });
                            return;
                        }
                        if (npcQuickKind == TacSimQuestJournal.NpcQuestQuickActionKind.SailPlan)
                        {
                            string sailIdCapture = npcSailPortId;
                            Hud.UnitFrames.SetTarget(
                                "[Q]",
                                new Color(0.14f, 0.58f, 0.34f, 0.98f),
                                rawName,
                                $"Active: {qTitle}{stepSuffix}{moreSuffix}",
                                inRange ? 1f : rangeFrac,
                                $"SAIL TO {npcSailPortLabel.ToUpperInvariant()} (+ship/plan {sailIdCapture})",
                                new Color(0.22f, 0.84f, 0.48f, 0.96f),
                                "TALK",
                                () => OpenNpcConversationModal(wi),
                                "SAIL",
                                () =>
                                {
                                    if (TradeState != null) TradeState.SelectedDestinationPort = sailIdCapture;
                                    ExecutePlayerCommand("ui:open_sailing");
                                },
                                "QUEST",
                                () =>
                                {
                                    if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(openNpcId))
                                        Hud?.QuestJournal?.ToggleOpen();
                                });
                            return;
                        }
                    }
                    Hud.UnitFrames.SetTarget(
                        "[?]",
                        new Color(0.28f, 0.38f, 0.50f, 0.96f),
                        rawName,
                        $"Active: {qTitle}{stepSuffix}{moreSuffix}",
                        inRange ? 1f : rangeFrac,
                        inRange ? $"{distM:0.0}m — [E] TALK" : $"{distM:0.0}m — WALK CLOSER",
                        new Color(0.46f, 0.68f, 0.86f, 0.95f),
                        "TALK",
                        () => OpenNpcConversationModal(wi),
                        "QUEST",
                        () =>
                        {
                            if (Hud?.QuestJournal == null || !Hud.QuestJournal.OpenNpcQuestDialog(openNpcId))
                                Hud?.QuestJournal?.ToggleOpen();
                        },
                        "LOOK",
                        () => ExecutePlayerCommand(lookCmd));
                    return;
                }

                Hud.UnitFrames.SetTarget(
                    "NPC",
                    new Color(0.18f, 0.54f, 0.36f, 0.96f),
                    rawName,
                    !string.IsNullOrEmpty(wi.promptSubtitle) ? wi.promptSubtitle : "Station Cast",
                    inRange ? 1f : rangeFrac,
                    inRange ? $"{distM:0.0}m — [E] TALK" : $"{distM:0.0}m — WALK CLOSER",
                    new Color(0.24f, 0.78f, 0.52f, 0.95f),
                    "TALK",
                    () => HandleWorldInteractable(wi),
                    "LOOK",
                    () => ExecutePlayerCommand(lookCmd),
                    "SAY",
                    () =>
                    {
                        if (!string.IsNullOrEmpty(safeName))
                            Hud.PrefillAddressToNpc(safeName);
                        else
                            Hud.PrefillChatInput("say ");
                    });
                return;
            }

            string crest = wi.kind == InteractableKind.AirlockBoard || wi.kind == InteractableKind.AirlockDisembark
                ? "AIRLK"
                : (wi.kind == InteractableKind.BridgeHelmSeat ? "HELM" : "TERM");
            Color crestCol = new Color(0.22f, 0.44f, 0.62f, 0.96f);
            string blockedReason = ResolveWorldInteractableBlockReason(wi);
            bool useBlocked = !string.IsNullOrEmpty(blockedReason);
            Hud.UnitFrames.SetTarget(
                crest,
                useBlocked ? new Color(0.66f, 0.16f, 0.14f, 0.96f) : crestCol,
                wi.promptTitle ?? "Target",
                wi.promptSubtitle ?? string.Empty,
                useBlocked ? 0f : (inRange ? 1.0f : rangeFrac),
                useBlocked ? blockedReason : (inRange ? $"{distM:0.0}m — PRESS [E]" : $"{distM:0.0}m — WALK CLOSER"),
                useBlocked ? new Color(0.84f, 0.24f, 0.22f, 0.95f) : new Color(0.86f, 0.68f, 0.24f, 0.95f),
                "[E] USE",
                () => HandleWorldInteractable(wi),
                "LOOK",
                () => ExecutePlayerCommand("look"),
                action1Interactable: !useBlocked,
                action2Interactable: true);
        }

        private string ResolveWorldInteractableBlockReason(WorldInteractable wi)
        {
            if (wi == null) return string.Empty;
            bool hullWrecked = SpaceStage != null && SpaceStage.IsHullWrecked;
            bool dockingActive = SpaceStage != null && SpaceStage.IsDockingActive;
            bool voyageActive = TradeState != null && TradeState.HasActiveVoyage;
            if (wi.kind == InteractableKind.AirlockDisembark)
            {
                if (hullWrecked) return "HULL WRECKED — AIRLOCK LOCKED";
                if (dockingActive) return "6-DOF DOCKING — AIRLOCK LOCKED";
                if (voyageActive) return "UNDER WAY — AIRLOCK SEALED";
            }
            if (ActiveStage == TacSimActiveStage.ShipInteriorWalk &&
                (wi.kind == InteractableKind.SimulatorPodBoard ||
                 string.Equals(wi.commandOrKey, "ui:open_sim", StringComparison.OrdinalIgnoreCase)))
            {
                if (hullWrecked) return "HULL WRECKED — SIM BAY OFFLINE";
                if (dockingActive) return "6-DOF DOCKING — SIM BAY LOCKED";
            }
            return string.Empty;
        }

        private void HandleCycleOrbitalCamera()
        {
            if (ActiveStage != TacSimActiveStage.ShipHelmSeated || CameraRig == null || (SpaceStage != null && SpaceStage.IsDockingActive))
                return;
            CameraRigMode next = CameraRig.Mode == CameraRigMode.ShipBridgeHolo
                ? CameraRigMode.OrbitalExterior
                : (CameraRig.Mode == CameraRigMode.OrbitalExterior
                    ? CameraRigMode.OrbitalTacticalHigh
                    : CameraRigMode.ShipBridgeHolo);
            SetCameraMode(next);
            string lbl = next == CameraRigMode.OrbitalTacticalHigh
                ? "CAMERA: TACTICAL HIGH-ORBIT"
                : (next == CameraRigMode.OrbitalExterior ? "CAMERA: ORBITAL CHASE" : "CAMERA: BRIDGE HOLO-TANK");
            Hud?.FloatingCallouts?.ShowCallout(lbl, new Color(0.38f, 0.92f, 1f, 1f), 1.6f);
        }

        private void HandleCycleBridgeHoloZoom()
        {
            if (CameraRig == null || CameraRig.Mode != CameraRigMode.ShipBridgeHolo)
                return;
            Audio?.PlayUiClick();
            float mag = CameraRig.CycleBridgeHoloZoomPreset();
            RefreshBridgeHoloControlsStrip();
            Hud?.FloatingCallouts?.ShowCallout($"BRIDGE HOLO ZOOM: {mag:F1}x [Z]", new Color(0.45f, 0.94f, 1f, 1f), 1.4f);
        }

        public float CycleBridgeHoloZoomForTest()
        {
            HandleCycleBridgeHoloZoom();
            return CameraRig != null ? CameraRig.BridgeHoloZoomFactor : 1f;
        }

        private void CycleBridgeHoloTableMode()
        {
            if (ShipInterior == null) return;
            if (Audio != null) Audio.PlayUiClick();
            var mode = ShipInterior.CycleHoloDisplayMode();
            string shortLbl = mode == BridgeHoloMode.SolarSystem
                ? "HOLO: SOLAR"
                : (mode == BridgeHoloMode.LocalBubble ? "HOLO: LOCAL" : "HOLO: AUTO");
            Hud?.UpdateBridgeHoloModeLabel(shortLbl);
            Hud?.FloatingCallouts?.ShowCallout($"BRIDGE HOLO-TABLE: {shortLbl}", new Color(0.38f, 0.92f, 1f, 1f), 1.5f);
        }

        public void SyncStageDirectorForTests(bool isAboardShip = false) => _stageDirector?.SyncFrame(isAboardShip, isTextInputFocused: false);
        public void TriggerSpaceQuickFireForTests() => HandleSpaceQuickFire();
        public void TriggerSpaceCombatHotkeyForTests(string actionKey, bool shiftHeld = false) => HandleSpaceCombatHotkey(actionKey, shiftHeld);
        public void DispatchCommandForTests(string cmd) => ExecutePlayerCommand(cmd);
        public void SimulateServerSystemLineForTests(string plainLine, string richMarkup = null, IReadOnlyList<string> serverOffers = null, PlayerText playerText = PlayerText.None, bool isError = false) => HandleServerSystemLine(plainLine, richMarkup ?? plainLine, serverOffers, playerText, isError);
        public void SimulateServerNarrativeForTests(MushNarrativeEvent nar) => HandleServerNarrative(nar);
        public void SimulateServerRoomViewForTests(MushRoomView rv) => HandleServerRoomView(rv);

        private void HandleSpaceQuickFire()
        {
            if (ActiveStage != TacSimActiveStage.ShipHelmSeated || SpaceStage == null || SpaceStage.IsDockingActive)
                return;
            if (SpaceStage.IsHullWrecked)
            {
                Hud?.FloatingCallouts?.ShowCallout("HULL WRECKED — SYSTEMS OFFLINE", new Color(1f, 0.34f, 0.28f, 1f), 1.4f);
                return;
            }
            if (SpaceStage.ActiveLock != null && !string.IsNullOrEmpty(SpaceStage.ActiveLock.ShipId))
            {
                if (SpaceStage.IsLockedContactDerelictOrFriendly(out bool lockedIsDerelict))
                {
                    string reason = lockedIsDerelict
                        ? "SALVAGE HULK — FIRE BLOCKED"
                        : (SpaceStage.IsLockedContactNeutral() ? "NEUTRAL CONTACT — FIRE BLOCKED" : "FRIENDLY TARGET — FIRE BLOCKED");
                    Hud?.FloatingCallouts?.ShowCallout(
                        reason,
                        new Color(0.42f, 0.90f, 0.78f, 1f),
                        1.2f);
                    return;
                }
                if (TacSimSpaceCombatTactics.SummarizeBeamReadiness(SpaceStage.FireMounts).IsBlocked)
                {
                    Hud?.FloatingCallouts?.ShowCallout("BEAMS BLOCKED", new Color(1f, 0.72f, 0.24f, 1f), 1.2f);
                    return;
                }
                ExecutePlayerCommand("+tac/beam");
                Hud?.FloatingCallouts?.ShowCallout("WEAPONS FREE — FIRING", new Color(1f, 0.44f, 0.28f, 1f));
            }
        }

        private void HandleSpaceCombatHotkey(string actionKey, bool shiftHeld)
        {
            if (ActiveStage != TacSimActiveStage.ShipHelmSeated || SpaceStage == null || SpaceStage.IsDockingActive)
                return;
            if (SpaceStage.IsHullWrecked)
            {
                Hud?.FloatingCallouts?.ShowCallout("HULL WRECKED — SYSTEMS OFFLINE", new Color(1f, 0.34f, 0.28f, 1f), 1.4f);
                return;
            }
            if ((actionKey == "beam" || actionKey == "torp" || actionKey == "railgun") &&
                SpaceStage.IsLockedContactDerelictOrFriendly(out bool lockedIsDerelict))
            {
                string reason = lockedIsDerelict
                    ? "SALVAGE HULK — FIRE BLOCKED"
                    : (SpaceStage.IsLockedContactNeutral() ? "NEUTRAL CONTACT — FIRE BLOCKED" : "FRIENDLY TARGET — FIRE BLOCKED");
                Hud?.FloatingCallouts?.ShowCallout(
                    reason,
                    new Color(0.42f, 0.90f, 0.78f, 1f),
                    1.2f);
                return;
            }
            if (actionKey == "beam")
            {
                var beamInv = TacSimSpaceCombatTactics.SummarizeBeamReadiness(SpaceStage.FireMounts);
                if (beamInv.IsBlocked)
                {
                    string reason = !string.IsNullOrEmpty(beamInv.BadgeLabel) ? $"BEAMS {beamInv.BadgeLabel}" : "BEAMS BLOCKED";
                    Hud?.FloatingCallouts?.ShowCallout(reason, new Color(1f, 0.72f, 0.24f, 1f), 1.2f);
                    return;
                }
            }
            if (actionKey == "torp")
            {
                var torpInv = TacSimSpaceCombatTactics.SummarizeTorpedoInventory(SpaceStage.FireMounts);
                if (torpInv.IsBlocked)
                {
                    string reason = torpInv.IsDry
                        ? "TORPEDOES DRY"
                        : (!string.IsNullOrEmpty(torpInv.StatusSuffix) ? $"TORPEDOES {torpInv.StatusSuffix}" : "TORPEDOES BLOCKED");
                    Hud?.FloatingCallouts?.ShowCallout(reason, new Color(1f, 0.48f, 0.28f, 1f), 1.2f);
                    return;
                }
            }
            if (actionKey == "railgun")
            {
                var spinalInv = TacSimSpaceCombatTactics.SummarizeSpinalInventory(SpaceStage.FireMounts);
                if (spinalInv.IsBlocked)
                {
                    string reason = spinalInv.IsDry
                        ? "RAILGUN DRY"
                        : (!string.IsNullOrEmpty(spinalInv.StatusSuffix) ? $"RAILGUN {spinalInv.StatusSuffix}" : "RAILGUN BLOCKED");
                    Hud?.FloatingCallouts?.ShowCallout(reason, new Color(1f, 0.48f, 0.28f, 1f), 1.2f);
                    return;
                }
            }
            int salvo = Hud?.Overlays != null ? Hud.Overlays.SpaceTorpedoSalvoCount : 1;
            string lockId = SpaceStage.ActiveLock != null ? SpaceStage.ActiveLock.ShipId : SpaceStage.LockedContactId;
            string cmd = TacSimSpaceCombatTactics.ResolveSpaceCombatHotkeyCommand(
                actionKey, lockId, salvo, shiftHeld, SpaceStage.PdcModeLabel);
            if (string.IsNullOrEmpty(cmd)) return;

            ExecutePlayerCommand(cmd);
            string callout = actionKey == "beam"
                ? "BEAM LASER FIRED [F1]"
                : (actionKey == "torp"
                    ? $"TORPEDO SALVO x{salvo} LAUNCHED [F2]"
                    : (actionKey == "railgun"
                        ? "SPINAL RAILGUN FIRED [F3]"
                        : (actionKey == "pdc"
                            ? (string.Equals(cmd, "+tac/pdc auto", StringComparison.OrdinalIgnoreCase)
                                ? (shiftHeld ? "PDC AUTO ENGAGED [SHIFT+P]" : "PDC AUTO ENGAGED [P]")
                                : "PDC MANUAL [P]")
                            : "TACTICAL SCAN PING [R]")));
            Color col = actionKey == "pdc"
                ? new Color(0.35f, 0.92f, 1f, 1f)
                : (actionKey == "scan" ? new Color(0.55f, 0.95f, 0.78f, 1f) : new Color(1f, 0.56f, 0.30f, 1f));
            Hud?.FloatingCallouts?.ShowCallout(callout, col, 1.4f);
        }

        public bool CycleWalkTargetForTest(int direction = 1)
        {
            return TryCycleWalkStageTarget(direction);
        }

        public void CycleTargetForTest(int direction = 1)
        {
            HandleCycleTargetDirection(direction);
        }

        private bool TryCycleWalkStageTarget(int direction = 1)
        {
            if (Player == null) return false;
            List<WorldInteractable> candidates = ActiveStage == TacSimActiveStage.ShipInteriorWalk
                ? ShipInterior?.GetActiveCompartmentTargetables()
                : StationWorld?.GetActiveRoomTargetables();
            if (candidates == null || candidates.Count == 0)
                return false;

            int curIdx = -1;
            var current = Player.EffectiveTarget;
            if (current != null)
            {
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (ReferenceEquals(candidates[i], current))
                    {
                        curIdx = i;
                        break;
                    }
                }
            }
            int dir = direction < 0 ? -1 : 1;
            int nextIdx = curIdx < 0
                ? (dir < 0 ? candidates.Count - 1 : 0)
                : (curIdx + dir + candidates.Count) % candidates.Count;
            Player.SelectTarget(candidates[nextIdx]);
            return true;
        }

        private void HandleCycleTarget() => HandleCycleTargetDirection(1);

        /// <summary>The server charges 12 m/s for an approach and drops the match, even for the rock that is
        /// matched already, so a click on that rock only says so (B-321).</summary>
        private bool RefusedAsMatchedAlready(string rockId)
        {
            if (SpaceStage == null || !SpaceStage.IsVelocityMatchedToRock(rockId)) return false;
            Hud?.FloatingCallouts?.ShowCallout($"ALREADY MATCHED TO ROCK {rockId.ToUpperInvariant()}", new Color(1f, 0.80f, 0.32f, 1f), 1.4f);
            return true;
        }

        private bool TryOrderSpaceRockApproach(string safeId)
        {
            if (RefusedAsMatchedAlready(safeId)) return false;
            if (SpaceStage != null && SpaceStage.IsHullWrecked)
            {
                Hud?.FloatingCallouts?.ShowCallout("HULL WRECKED — SYSTEMS OFFLINE", new Color(1f, 0.34f, 0.28f, 1f), 1.4f);
                return false;
            }
            if (SpaceStage != null && SpaceStage.HasDeltaV && SpaceStage.DeltaVMps <= 0)
            {
                Hud?.FloatingCallouts?.ShowCallout("OUT OF PROPELLANT (0 m/s dV)", new Color(1f, 0.48f, 0.28f, 1f), 1.4f);
                return false;
            }
            SpaceStage?.NotifyApproachOrdered(safeId);
            ExecutePlayerCommand($"+helm/approach {safeId}");
            return true;
        }

        private void HandleCycleTargetDirection(int direction)
        {
            int dir = direction < 0 ? -1 : 1;
            if (ActiveStage == TacSimActiveStage.ShipHelmSeated && SpaceStage != null)
            {
                if (SpaceStage.IsDockingActive || SpaceStage.IsHullWrecked)
                    return;
                if (SpaceStage.TryCycleNextRadarContact(out string id, dir) &&
                    MushProtocol.TryValidateSafeCommandToken(id, out string safeId))
                {
                    ExecutePlayerCommand($"+tac/lock {safeId}");
                }
            }
            else if (ActiveStage == TacSimActiveStage.PlanetarySurface && SurfaceStage != null)
            {
                string nextFam = SurfaceStage.CycleOreFamily(dir);
                Hud?.Overlays?.RefreshSurfaceHud();
                Hud?.RefreshUnifiedFocusAndStanceFeedback($"Scan Family: {nextFam.ToUpperInvariant()} [Tab]");
            }
            else if (ActiveStage == TacSimActiveStage.SimulatorArena && ArenaStage != null && ArenaStage.IsSpectatorTheaterActive)
            {
                ArenaStage.CycleReplayFocusUnit(dir);
                BindCameraToArenaRig();
                Hud?.ReplayHud?.RefreshView();
            }
            else if (ActiveStage == TacSimActiveStage.SimulatorArena && ArenaStage?.State != null)
            {
                if (ArenaStage.State.IsWreck) return;
                if (ArenaStage.TryCycleHostileDesignator(dir, out string nextDes, out int idx, out int total) &&
                    MushProtocol.TryValidateSafeCommandToken(nextDes, out string safeDes))
                {
                    HandleArenaCockpitVerb($"lock {safeDes}");
                    Hud?.RefreshUnifiedFocusAndStanceFeedback($"Lock: {safeDes} ({idx}/{total})");
                }
            }
            else if (ActiveStage == TacSimActiveStage.StationWalk || ActiveStage == TacSimActiveStage.ShipInteriorWalk)
            {
                if (!TryCycleWalkStageTarget(dir))
                    ExecutePlayerCommand("look");
            }
            else
            {
                ExecutePlayerCommand("look");
            }
        }

        private void HandleQuestMilestoneReached(string kind, string title)
        {
            string label = string.IsNullOrWhiteSpace(title) ? "QUEST" : title.Trim().ToUpperInvariant();
            int guidedStep = Hud?.QuestJournal?.LastMilestoneStep ?? 0;
            switch (kind)
            {
                case "completed":
                {
                    Audio?.PlayMarketChime();
                    int tourDone = 0;
                    int tourTotal = 7;
                    bool tourAllDone = false;
                    if (Hud?.QuestJournal != null)
                        Hud.QuestJournal.TryGetGuidedTourProgress(out tourDone, out tourTotal, out _, out tourAllDone);
                    string nextStepHint = tourAllDone ? null : Hud?.QuestJournal?.LastCompletedNextStepHint;
                    string banner = TacSimFloatingCallouts.FormatQuestCompletionBanner(
                        label, tourDone, tourTotal, tourAllDone, nextStepHint, includeJobsHint: true, guidedStep: guidedStep);
                    Color bannerCol = tourAllDone
                        ? new Color(0.35f, 1f, 0.68f, 1f)
                        : new Color(1f, 0.84f, 0.28f, 1f);
                    Hud?.FloatingCallouts?.ShowMilestoneBanner(banner, bannerCol, tourAllDone ? 4.2f : 3.4f);
                    break;
                }
                case "recover_rig":
                    Audio?.PlayUiClick();
                    Hud?.FloatingCallouts?.ShowCallout(
                        TacSimFloatingCallouts.FormatQuestMilestoneCallout(kind, label, guidedStep),
                        new Color(1f, 0.47f, 0.40f, 1f), 2.9f);
                    break;
                case "ready":
                    Audio?.PlayMarketChime();
                    Hud?.FloatingCallouts?.ShowCallout(
                        TacSimFloatingCallouts.FormatQuestMilestoneCallout(kind, label, guidedStep),
                        new Color(1f, 0.84f, 0.28f, 1f), 2.8f);
                    break;
                case "checkpoint":
                    Audio?.PlayUiClick();
                    Hud?.FloatingCallouts?.ShowCallout(
                        TacSimFloatingCallouts.FormatQuestMilestoneCallout(kind, label, guidedStep),
                        new Color(0.38f, 0.96f, 0.66f, 1f), 2.5f);
                    break;
                case "accepted":
                    Audio?.PlayUiClick();
                    Hud?.FloatingCallouts?.ShowCallout(
                        TacSimFloatingCallouts.FormatQuestMilestoneCallout(kind, label, guidedStep),
                        new Color(1f, 0.88f, 0.42f, 1f), 2.4f);
                    break;
                case "abandoned":
                    Audio?.PlayUiClick();
                    Hud?.FloatingCallouts?.ShowCallout(
                        TacSimFloatingCallouts.FormatQuestMilestoneCallout(kind, label, guidedStep),
                        new Color(0.86f, 0.72f, 0.44f, 1f), 2.6f);
                    break;
            }
        }

        private void SyncMinimapQuestObjective()
        {
            if (Hud?.Minimap == null) return;
            string stepTag = ResolveCompactQuestStepTag();
            if (Hud.QuestJournal != null &&
                Hud.QuestJournal.TryGetMinimapObjective(out string roomEntry, out bool isTurnIn, out bool hasOffer))
            {
                string minimapRoom = roomEntry;
                bool recoverRigFirst = !isTurnIn && Hud.QuestJournal.HasActiveStep6RigRecovery(out _);
                bool minimapTurnIn = isTurnIn;
                if (!_isAboardShip && StationWorld != null)
                {
                    bool needsOrigin = Hud.QuestJournal.NeedsOriginPortProcurement(TradeState);
                    bool needsExp = Hud.QuestJournal.NeedsSurfaceExpeditionBoarding();
                    if (StationWorld.TryResolveLocalQuestRoom(roomEntry, needsOrigin, needsExp, out string localRoom, out _))
                    {
                        if (!string.Equals(localRoom, roomEntry, StringComparison.OrdinalIgnoreCase))
                            minimapTurnIn = false;
                        minimapRoom = localRoom;
                    }
                }
                Hud.Minimap.SetQuestObjectiveRoom(minimapRoom, minimapTurnIn, hasOffer, stepTag, recoverRigFirst: recoverRigFirst);
                SyncStationQuestBreadcrumb(roomEntry);
            }
            else
            {
                Hud.Minimap.SetQuestObjectiveRoom(string.Empty, isTurnIn: false, currentRoomHasOffer: false, stepTag: stepTag, recoverRigFirst: false);
                SyncStationQuestBreadcrumb(string.Empty);
            }
        }

        private string ResolveCompactQuestStepTag()
        {
            if (Hud?.QuestJournal == null) return string.Empty;
            var tracked = Hud.QuestJournal.GetTrackedActiveQuest();
            int step = tracked != null ? TacSimQuestJournal.GuidedStepNumber(tracked.Key) : 0;
            if (step <= 0 && Hud.QuestJournal.TryGetNextGuidedOffer(out var nextOffer))
                step = nextOffer.Step;
            return step > 0 ? $"{step}/7" : string.Empty;
        }

        private void SyncStationQuestBreadcrumb(string targetRoomEntry)
        {
            if (Hud == null) return;
            string stepTag = ResolveCompactQuestStepTag();
            bool recoverRigFirst = false;
            bool oreHoldReady = false;
            var trackedForMinimap = Hud.QuestJournal?.GetTrackedActiveQuest();
            if (trackedForMinimap != null &&
                Hud.QuestJournal.TryGetQuestHoldReadinessSummary(trackedForMinimap, out string holdSummary, out _))
            {
                recoverRigFirst = holdSummary.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal);
                oreHoldReady = holdSummary.StartsWith("[ORE HOLD READY]", StringComparison.Ordinal);
            }
            if (_isAboardShip)
            {
                bool dockingActive = SpaceStage != null && SpaceStage.IsDockingActive;
                bool hullWrecked = SpaceStage != null && SpaceStage.IsHullWrecked;
                bool underWay = TradeState != null && TradeState.IsVoyageUnderWay;
                bool settledPad = _lastRoomView?.TacSim?.SettledPad == true;
                string dockedPortSlug = (_hullIsDocked && !settledPad && !dockingActive && !hullWrecked && !underWay)
                    ? (NormalizeCorridorPortSlug(_lastRoomView?.TacSim?.Port)
                       ?? NormalizeCorridorPortSlug(_lastRoomView?.TacSim?.PortEntry)
                       ?? NormalizeCorridorPortSlug(TradeState?.AboardDockedPortHint))
                    : null;
                if (dockingActive || hullWrecked ||
                    (Player != null && Player.IsSeatedAtHelm) ||
                    ShipInterior == null ||
                    Hud.QuestJournal == null ||
                    !Hud.QuestJournal.TryGetActiveShipTargetCompartment(dockedPortSlug, out string shipTarget, settledPad: settledPad))
                {
                    Hud.Minimap?.SetQuestShipCompartment(string.Empty, stepTag, recoverRigFirst, oreHoldReady);
                    Hud.SetQuestExitBreadcrumb(string.Empty, string.Empty, 0);
                    Hud.QuestJournal?.SetTrackerRouteBreadcrumb(string.Empty, string.Empty, 0);
                    return;
                }
                Hud.Minimap?.SetQuestShipCompartment(shipTarget, stepTag, recoverRigFirst, oreHoldReady);
                string currentComp = !string.IsNullOrEmpty(ShipInterior.ActiveCompartmentId)
                    ? ShipInterior.ActiveCompartmentId
                    : _serverShipCompartment;
                if (ShipInterior.TryGetNextQuestCompartmentBreadcrumb(
                        currentComp,
                        shipTarget,
                        out _,
                        out string nextCompName,
                        out string nextShipCmd,
                        out int shipHops))
                {
                    Hud.SetQuestExitBreadcrumb(nextCompName, nextShipCmd, shipHops);
                    Hud.QuestJournal.SetTrackerRouteBreadcrumb(nextCompName, nextShipCmd, shipHops);
                }
                else
                {
                    Hud.SetQuestExitBreadcrumb(string.Empty, string.Empty, 0);
                    Hud.QuestJournal.SetTrackerRouteBreadcrumb(string.Empty, string.Empty, 0);
                }
                return;
            }
            Hud.Minimap?.SetQuestShipCompartment(string.Empty, stepTag, recoverRigFirst, oreHoldReady);
            bool needsShipExpedition = Hud.QuestJournal != null && Hud.QuestJournal.NeedsSurfaceExpeditionBoarding();
            if (StationWorld == null || (string.IsNullOrEmpty(targetRoomEntry) && !needsShipExpedition))
            {
                Hud.SetQuestExitBreadcrumb(string.Empty, string.Empty, 0);
                Hud.QuestJournal?.SetTrackerRouteBreadcrumb(string.Empty, string.Empty, 0);
                return;
            }
            string currentRoom = !string.IsNullOrEmpty(StationWorld.ActiveRoomEntryId)
                ? StationWorld.ActiveRoomEntryId
                : _serverStationRoomEntry;
            bool needsOriginExchange = Hud.QuestJournal != null && Hud.QuestJournal.NeedsOriginPortProcurement(TradeState);
            if (StationWorld.TryGetNextQuestExitBreadcrumb(
                    currentRoom,
                    targetRoomEntry,
                    out _,
                    out string nextRoomName,
                    out string nextCmd,
                    out int hops,
                    needsOriginExchangeFirst: needsOriginExchange,
                    needsShipExpedition: needsShipExpedition))
            {
                Hud.SetQuestExitBreadcrumb(nextRoomName, nextCmd, hops);
                Hud.QuestJournal?.SetTrackerRouteBreadcrumb(nextRoomName, nextCmd, hops);
            }
            else
            {
                Hud.SetQuestExitBreadcrumb(string.Empty, string.Empty, 0);
                Hud.QuestJournal?.SetTrackerRouteBreadcrumb(string.Empty, string.Empty, 0);
            }
        }

        private void SyncQuestDestinationToBridgeHolo()
        {
            QuestDestinationHint destHint = default;
            bool hasDest = false;
            if (Hud?.QuestJournal != null)
            {
                hasDest = Hud.QuestJournal.TryGetActiveDestinationPort(out destHint);
                if (!hasDest)
                {
                    string curPort = TradeState?.AboardDockedPortHint;
                    if (string.IsNullOrEmpty(curPort)) curPort = TradeState?.ActiveVenue;
                    hasDest = Hud.QuestJournal.TryGetNextGuidedOfferDestination(curPort, out destHint);
                }
            }
            if (ShipInterior != null)
            {
                ShipInterior.SetQuestDestinationPort(hasDest ? destHint.PortId : string.Empty);
            }
            if (Hud?.TacticalBrackets != null)
            {
                if (hasDest)
                    Hud.TacticalBrackets.SetSpaceQuestDestination(destHint.PortId, destHint.PortLabel);
                else
                    Hud.TacticalBrackets.SetSpaceQuestDestination(string.Empty, string.Empty);
            }
            if (SurfaceStage != null)
            {
                if (Hud?.QuestJournal != null &&
                    Hud.QuestJournal.TryGetActiveSurfaceMiningStatus(out var miningStatus))
                {
                    SurfaceStage.SetQuestMiningTarget(miningStatus.TargetOreSlug, miningStatus.RecommendedFamily);
                }
                else
                {
                    SurfaceStage.SetQuestMiningTarget(string.Empty, string.Empty);
                }
            }
        }

        public void SyncMmorpgHudFramesForTests(TacSimActiveStage? overrideStage = null) => SyncMmorpgHudFramesAndMinimap(overrideStage);
        public void SyncTargetFrameForInteractableForTests(WorldInteractable wi) => SyncTargetFrameForInteractable(wi);
        public void TriggerWorldInteractableForTests(WorldInteractable wi) => HandleWorldInteractable(wi);

        private void SyncMmorpgHudFramesAndMinimap(TacSimActiveStage? overrideStage = null)
        {
            if (Hud == null) return;
            TacSimActiveStage stage = overrideStage ?? ActiveStage;

            // Update corner tactical minimap (self-throttled inside SyncMinimap)
            if (Hud.Minimap != null)
            {
                Vector3 pos = Player != null ? Player.transform.position : Vector3.zero;
                float yaw = Player != null ? Player.transform.eulerAngles.y : 0f;
                if (stage == TacSimActiveStage.ShipHelmSeated && SpaceStage != null)
                    yaw = SpaceStage.ShipYawDeg;
                else if (stage == TacSimActiveStage.PlanetarySurface && SurfaceStage?.RoverTransform != null)
                    yaw = SurfaceStage.RoverTransform.eulerAngles.y;

                bool cinematicHud = TacSimDisplayOptions.CurrentHudDensity == TacSimHudDensityPreset.Cinematic;
                bool compactHud = TacSimDisplayOptions.CurrentHudDensity == TacSimHudDensityPreset.Compact;
                bool rightCornerBusy =
                    cinematicHud ||
                    Hud.IsDockingHudVisible ||
                    (Hud.Overlays != null && Hud.Overlays.IsSpaceFireCardVisible) ||
                    stage == TacSimActiveStage.PlanetarySurface ||
                    stage == TacSimActiveStage.SimulatorArena;

                SyncMinimapQuestObjective();
                Hud.Minimap.SyncMinimap(stage, pos, yaw, rightCornerBusy);
                Hud.TacticalOverview?.SetAvoidMidLeftMinimap(rightCornerBusy && !Hud.Minimap.IsCollapsed);
                Hud.QuestJournal?.SyncTrackerVisibility(stage, rightCornerBusy || compactHud);
                Hud.SceneIntelModal?.SetActiveStage(stage);
                Hud.SceneIntelModal?.SetBannerSuppressed(cinematicHud || stage == TacSimActiveStage.SimulatorArena || Hud.IsLoginOverlayVisible);
            }

            // Update 3D Holographic Wayfinder ribbon & compass banner every frame
            if (Wayfinder != null)
            {
                Vector3 wpPos = Player != null ? Player.transform.position : Vector3.zero;
                Wayfinder.SyncProgress(stage, StationWorld, ShipInterior, wpPos, Time.deltaTime);
                Hud.OpsDirectory?.SyncWayfinderBanner(stage);
            }

            // Update 3D screen-space tactical brackets & directional armor/compass widgets every frame
            if (Hud.TacticalBrackets != null)
            {
                Camera activeCam = CameraRig != null && CameraRig.ControlledCamera != null ? CameraRig.ControlledCamera : Camera.main;
                bool hideBrackets = Hud.IsLoginOverlayVisible || Hud.IsModalOpen ||
                    TacSimDisplayOptions.CurrentHudDensity == TacSimHudDensityPreset.Cinematic ||
                    (Hud.SolarMap != null && Hud.SolarMap.IsOpen) ||
                    (Hud.DisplayOptions != null && Hud.DisplayOptions.IsOpen);
                int opticsLevel = CameraRig != null ? CameraRig.ArenaOpticsZoomLevel : 0;
                bool cupolaView = CameraRig != null && CameraRig.Mode == CameraRigMode.GroundVehicleCupola;
                Hud.TacticalBrackets.SyncBrackets(stage, activeCam, hideBrackets, opticsLevel, cupolaView);
                Hud.TacticalOverview?.SyncOverview(stage, hideBrackets || TacSimDisplayOptions.CurrentHudDensity == TacSimHudDensityPreset.Compact);
            }

            if (Audio != null)
            {
                if (stage == TacSimActiveStage.SimulatorArena && ArenaStage?.State != null)
                {
                    float maxKph = ArenaStage.State.MaxSpeedKph > 1f ? ArenaStage.State.MaxSpeedKph : 54f;
                    float speedFrac = Mathf.Clamp01(Mathf.Abs(ArenaStage.State.SpeedKph) / maxKph);
                    Audio.SetArenaEngineThrottle(speedFrac);
                }
                else if (Mathf.Abs(Audio.CurrentAmbientPitch - 1.0f) > 0.001f)
                {
                    Audio.ResetAmbientPitch();
                }
            }

            if (Hud.UnitFrames == null) return;
            if (Application.isPlaying && Time.unscaledTime < _nextUnitFrameSyncAt) return;
            _nextUnitFrameSyncAt = Time.unscaledTime + 0.15f;

            Hud.OpsDirectory?.UpdateLiveRoom(_lastRoomView, stage);
            Hud.CommandPalette?.SetActiveStage(stage);

            if (Hud.CharacterSheet != null)
            {
                string pilotName = _ws != null && _ws.ActiveCharacter != null && !string.IsNullOrEmpty(_ws.ActiveCharacter.Name)
                    ? _ws.ActiveCharacter.Name
                    : "Pilot";
                string locName = _lastRoomView != null && !string.IsNullOrEmpty(_lastRoomView.Name)
                    ? _lastRoomView.Name
                    : (StationWorld?.Pack?.Name ?? "Ceres Freeport");
                Hud.CharacterSheet.SetPilotContext(pilotName, locName, _currentHullBadge, stage, _activeAvatarPreset);
            }

            if (stage != TacSimActiveStage.StationWalk && stage != TacSimActiveStage.ShipInteriorWalk)
                TargetRing?.ClearTarget();

            string creditsStr = TradeState != null ? TradeState.CreditsText : "—";

            switch (stage)
            {
                case TacSimActiveStage.StationWalk:
                case TacSimActiveStage.ShipInteriorWalk:
                {
                    bool aboard = stage == TacSimActiveStage.ShipInteriorWalk;
                    bool shipWrecked = aboard && SpaceStage != null && SpaceStage.IsHullWrecked;
                    bool shipDocking = aboard && !shipWrecked && SpaceStage != null && SpaceStage.IsDockingActive;
                    int holdMass = TradeState != null ? TradeState.HoldMassTonnes : 0;
                    int holdCap = TradeState != null ? Mathf.Max(1, TradeState.HoldMassLimitTonnes) : 100;
                    int tank = TradeState != null ? TradeState.TankTonnes : 0;
                    int tankCap = TradeState != null ? Mathf.Max(1, TradeState.TankLimitTonnes) : 80;
                    bool showVoyage = aboard && TradeState != null && TradeState.HasActiveVoyage;
                    string baseTitle = !string.IsNullOrEmpty(_currentHullBadge)
                        ? TacSimHudController.NormalizeHullBadgeForVoyage(_currentHullBadge, showVoyage)
                        : (aboard ? "ABOARD HULL" : "PILOT");
                    string title = shipWrecked ? $"{baseTitle} [WRECK]" : baseTitle;
                    if (aboard)
                    {
                        ShipInterior?.ApplyVoyageTransitToHolotank(
                            showVoyage,
                            TradeState?.VoyageOrigin,
                            TradeState?.VoyageDestination,
                            showVoyage ? TradeState.GetVoyageProgress01() : 0f);
                    }
                    string sub = shipWrecked
                        ? "HULL WRECKED | SYSTEMS OFFLINE"
                        : (shipDocking
                            ? "6-DOF DOCKING | DECK LOCKED"
                            : (showVoyage
                                ? TradeState.FormatCompactVoyageSubtitle()
                                : (aboard
                                    ? $"Deck: {(ShipInterior?.ActiveCompartmentId ?? "airlock").ToUpperInvariant()}"
                                    : (StationWorld?.Pack?.Name ?? "Ceres Freeport"))));
                    string footer = showVoyage
                        ? TradeState.FormatCompactVoyageEta(Time.unscaledTime)
                        : $"CREDITS: {creditsStr}";
                    string crestTag = aboard ? (shipWrecked ? "WRECK" : (shipDocking ? "DOCK" : "SHIP")) : "STN";
                    Color crestColor = aboard
                        ? (shipWrecked
                            ? new Color(0.66f, 0.14f, 0.12f, 0.96f)
                            : new Color(0.16f, 0.44f, 0.62f, 0.96f))
                        : new Color(0.14f, 0.46f, 0.44f, 0.96f);
                    Hud.UnitFrames.UpdatePlayerFrame(
                        crestTag,
                        crestColor,
                        title,
                        sub,
                        holdMass / (float)holdCap,
                        $"HOLD {holdMass}/{holdCap} t",
                        new Color(0.20f, 0.68f, 0.92f, 0.95f),
                        tank / (float)tankCap,
                        $"FUEL {tank}/{tankCap} t",
                        new Color(0.90f, 0.56f, 0.18f, 0.95f),
                        footer);
                    break;
                }
                case TacSimActiveStage.ShipHelmSeated:
                {
                    bool ownSpaceWrecked = SpaceStage != null && SpaceStage.IsHullWrecked;
                    bool ownSpaceDocking = !ownSpaceWrecked && SpaceStage != null && SpaceStage.IsDockingActive;
                    float throttleFrac = (!ownSpaceWrecked && !ownSpaceDocking && SpaceStage != null) ? Mathf.Clamp01(SpaceStage.ThrottlePermille / 1000f) : 0f;
                    int tank = TradeState != null ? TradeState.TankTonnes : 0;
                    int tankCap = TradeState != null ? Mathf.Max(1, TradeState.TankLimitTonnes) : 80;
                    string emcon = SpaceStage != null ? SpaceStage.EmconPosture.ToUpperInvariant() : "STD";
                    bool hasVoyage = TradeState != null && TradeState.HasActiveVoyage;
                    string vitalsTag = (!hasVoyage && SpaceStage != null && SpaceStage.HasHullVitals)
                        ? $" | HULL {SpaceStage.HullIntegrityPct}%{(SpaceStage.HasDeltaV ? $" · dV {SpaceStage.DeltaVMps}" : string.Empty)}"
                        : string.Empty;
                    string orbSub = ownSpaceWrecked
                        ? "HULL WRECKED | SYSTEMS OFFLINE"
                        : (ownSpaceDocking
                            ? $"6-DOF DOCKING{vitalsTag}"
                            : (hasVoyage
                                ? TradeState.FormatCompactVoyageSubtitle()
                                : $"EMCON {emcon}{vitalsTag}"));
                    int contactsCount = SpaceStage?.RadarBlips?.Count ?? 0;
                    string liveEta = hasVoyage ? TradeState.FormatCompactVoyageEta(Time.unscaledTime) : string.Empty;
                    string orbFooter = ownSpaceWrecked
                        ? "HULL WRECKED | SENSORS OFFLINE"
                        : (hasVoyage
                            ? (contactsCount > 0
                                ? $"{liveEta} | TGT:{contactsCount}"
                                : liveEta)
                            : $"CONTACTS: {contactsCount} | [M] CHART");
                    bool isOrbitalCam = CameraRig != null &&
                        (CameraRig.Mode == CameraRigMode.OrbitalExterior || CameraRig.Mode == CameraRigMode.OrbitalTacticalHigh);
                    Hud.UpdateVoyageTransitBar(TradeState, isOrbitalCam, Time.unscaledTime, SpaceStage);
                    Hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                    ShipInterior?.ApplyVoyageTransitToHolotank(
                        hasVoyage,
                        TradeState?.VoyageOrigin,
                        TradeState?.VoyageDestination,
                        hasVoyage ? TradeState.GetVoyageProgress01() : 0f);
                    if (hasVoyage && SpaceStage != null)
                        SpaceStage.SetOrbitalTransitCruise(true, TradeState.VoyageDestination, TradeState.GetVoyageProgress01());
                    string orbBaseTitle = !string.IsNullOrEmpty(_currentHullBadge)
                        ? TacSimHudController.NormalizeHullBadgeForVoyage(_currentHullBadge, hasVoyage)
                        : "HELM ACTIVE";
                    float displayDriveFrac = throttleFrac;
                    string displayDriveLabel = $"TORCH {Mathf.RoundToInt(throttleFrac * 100f)}%";
                    if (hasVoyage && !ownSpaceWrecked && !ownSpaceDocking && throttleFrac <= 0.001f)
                    {
                        SpaceFlightController.ComputeFlipBurnTelemetry(
                            TradeState.IsVoyageDeparting,
                            TradeState.GetVoyageProgress01(),
                            out var hudBurnPhase,
                            out _,
                            out float hudPlumeMul);
                        displayDriveFrac = Mathf.Clamp01(hudPlumeMul);
                        displayDriveLabel = SpaceFlightController.FormatOrbitalBurnPhaseTag(hudBurnPhase);
                    }
                    Hud.UnitFrames.UpdatePlayerFrame(
                        ownSpaceWrecked ? "WRECK" : (ownSpaceDocking ? "DOCK" : "ORB"),
                        ownSpaceWrecked ? new Color(0.66f, 0.14f, 0.12f, 0.96f) : new Color(0.18f, 0.34f, 0.64f, 0.96f),
                        ownSpaceWrecked ? $"{orbBaseTitle} [WRECK]" : orbBaseTitle,
                        orbSub,
                        ownSpaceWrecked ? 0f : displayDriveFrac,
                        ownSpaceWrecked ? "DRIVE OFFLINE" : (ownSpaceDocking ? "RCS DOCKING" : displayDriveLabel),
                        ownSpaceWrecked ? new Color(0.76f, 0.18f, 0.16f, 0.95f) : new Color(0.92f, 0.48f, 0.16f, 0.95f),
                        tank / (float)tankCap,
                        $"REACTION {tank}/{tankCap} t",
                        new Color(0.24f, 0.72f, 0.94f, 0.95f),
                        orbFooter);

                    if (SpaceStage != null && SpaceStage.IsDockingActive && SpaceStage.ActiveDockingSession != null)
                    {
                        var dock = SpaceStage.ActiveDockingSession;
                        var gates = dock.EvaluateGates();
                        bool closureDanger = dock.VzMmps > DockingClientSession.GateClosureMaxMmps;
                        string dockTitle = !string.IsNullOrEmpty(dock.TargetLabel) ? dock.TargetLabel : "DOCKING PORT";
                        string dockSub = ownSpaceWrecked
                            ? $"Z {dock.DzMm}mm · RCS OFFLINE"
                            : $"Z {dock.DzMm}mm · Clos {dock.VzMmps}mm/s{(closureDanger ? " · OVER-SPEED!" : string.Empty)}";
                        string dockBar = ownSpaceWrecked
                            ? "HULL WRECKED · RCS OFFLINE"
                            : (gates.AllGreen ? "5/5 CAPTURE READY" : $"{gates.GreenCount}/5 GATES");
                        Color dockBadgeCol = (ownSpaceWrecked || closureDanger)
                            ? new Color(0.76f, 0.20f, 0.18f, 0.96f)
                            : (gates.AllGreen ? new Color(0.14f, 0.56f, 0.36f, 0.96f) : new Color(0.16f, 0.44f, 0.64f, 0.96f));
                        Color dockBarCol = (ownSpaceWrecked || closureDanger)
                            ? new Color(0.92f, 0.28f, 0.24f, 0.95f)
                            : (gates.AllGreen ? new Color(0.22f, 0.88f, 0.52f, 0.95f) : new Color(0.28f, 0.78f, 0.96f, 0.95f));
                        Hud.UnitFrames.SetTarget(
                            "DOCK",
                            dockBadgeCol,
                            dockTitle,
                            dockSub,
                            ownSpaceWrecked ? 0f : gates.GreenCount / 5f,
                            dockBar,
                            dockBarCol,
                            "BRAKE",
                            () => SpaceStage.TriggerDockingBrakePulse(),
                            ownSpaceWrecked ? "RCS OFF" : (dock.DampenersOn ? "DAMP ON" : "DAMP OFF"),
                            () => SpaceStage.TriggerDockingDampenerToggle(),
                            "ABORT",
                            () => SpaceStage.TriggerDockingAbort(),
                            action1Interactable: !ownSpaceWrecked && dock.VzMmps > 0,
                            action2Interactable: !ownSpaceWrecked,
                            action3Interactable: !SpaceStage.IsDockingTapeWithServer);
                    }
                    else if (SpaceStage?.ActiveLock != null && !string.IsNullOrEmpty(SpaceStage.ActiveLock.ShipId))
                    {
                        var lk = SpaceStage.ActiveLock;
                        double rangeKm = lk.RangeM / 1000.0;
                        bool spaceWrecked = ownSpaceWrecked;
                        bool lockedNonThreat = SpaceStage.IsLockedContactDerelictOrFriendly(out bool lockedIsDerelict);
                        bool lockedIsNeutral = lockedNonThreat && !lockedIsDerelict && SpaceStage.IsLockedContactNeutral();
                        bool lockedIsFriendly = lockedNonThreat && !lockedIsDerelict && !lockedIsNeutral;
                        bool inPdc = !spaceWrecked && !lockedNonThreat && SpaceStage.PdcRangeKm > 0.0 && lk.RangeM <= SpaceStage.PdcRangeKm * 1000.0;
                        string pdcPart = inPdc ? " · [IN PDC]" : string.Empty;
                        string closePart = SpaceStage.TryGetLockedContactClosingSpeedMps(out int closeMps) && closeMps != 0
                            ? (closeMps > 0 ? $" · +{closeMps}m/s" : $" · {closeMps}m/s")
                            : string.Empty;
                        bool safeMatchToken = MushProtocol.TryValidateSafeCommandToken(lk.ShipId, out string safeMatchId, maxLen: 48);
                        bool spaceBeamsBlocked = TacSimSpaceCombatTactics.SummarizeBeamReadiness(SpaceStage.FireMounts).IsBlocked;
                        bool spaceDryDv = SpaceStage.HasDeltaV && SpaceStage.DeltaVMps <= 0;
                        string activeTowId = Hud.Overlays != null ? Hud.Overlays.ActiveSpaceTowTargetSnapshot : string.Empty;
                        bool lockedIsTowed = lockedIsDerelict &&
                            !string.IsNullOrEmpty(activeTowId) &&
                            string.Equals(
                                TacSimSpaceCombatTactics.NormalizeSpaceHullToken(activeTowId),
                                TacSimSpaceCombatTactics.NormalizeSpaceHullToken(lk.ShipId),
                                StringComparison.OrdinalIgnoreCase);
                        string tgtCrest = lockedIsDerelict ? "HULK" : (lockedIsFriendly ? "ALLY" : (lockedIsNeutral ? "NEUT" : "LOCK"));
                        Color tgtCrestCol = lockedIsDerelict
                            ? new Color(0.14f, 0.56f, 0.42f, 0.96f)
                            : (lockedIsFriendly
                                ? new Color(0.16f, 0.48f, 0.72f, 0.96f)
                                : (lockedIsNeutral
                                    ? new Color(0.32f, 0.48f, 0.58f, 0.96f)
                                    : new Color(0.72f, 0.22f, 0.18f, 0.96f)));
                        string tgtSubRole = spaceWrecked
                            ? "OFFLINE"
                            : (lockedIsDerelict ? "SALVAGE" : (lockedIsFriendly ? "FRIENDLY" : (lockedIsNeutral ? "NEUTRAL" : lk.Facet.ToUpperInvariant())));
                        string tgtBarTxt = spaceWrecked
                            ? "HULL WRECKED"
                            : (lockedIsDerelict
                                ? (lockedIsTowed ? "TOWING HULK" : "SALVAGE HULK")
                                : (lockedIsFriendly ? "FRIENDLY SHIP" : (lockedIsNeutral ? "NEUTRAL SHIP" : $"LOCKED ({lk.Facet.ToUpperInvariant()})")));
                        Color tgtBarCol = spaceWrecked
                            ? new Color(0.76f, 0.18f, 0.16f, 0.95f)
                            : (lockedIsDerelict
                                ? new Color(0.22f, 0.86f, 0.62f, 0.95f)
                                : (lockedIsFriendly
                                    ? new Color(0.24f, 0.72f, 0.94f, 0.95f)
                                    : (lockedIsNeutral
                                        ? new Color(0.56f, 0.72f, 0.84f, 0.95f)
                                        : new Color(0.88f, 0.32f, 0.24f, 0.95f))));
                        string act1Label = lockedIsDerelict
                            ? (lockedIsTowed ? "RELEASE" : "TOW")
                            : ((lockedIsFriendly || lockedIsNeutral) ? "HAIL" : "BEAM");
                        Action act1Cb = lockedIsDerelict
                            ? (lockedIsTowed
                                ? (Action)(() => ExecutePlayerCommand("+helm/tow release"))
                                : (Action)(() => ExecutePlayerCommand(safeMatchToken ? $"+helm/tow {safeMatchId}" : "+helm/tow")))
                            : ((lockedIsFriendly || lockedIsNeutral)
                                ? (Action)(() => ExecutePlayerCommand(safeMatchToken ? $"+tac/hail {safeMatchId}" : "+tac/hail"))
                                : (Action)(() => ExecutePlayerCommand(safeMatchToken ? $"+tac/beam {safeMatchId}" : "+tac/beam")));
                        bool spaceAct1Ok = !spaceWrecked && (lockedIsDerelict
                            ? (lockedIsTowed || string.IsNullOrEmpty(activeTowId))
                            : ((lockedIsFriendly || lockedIsNeutral) || !spaceBeamsBlocked));
                        Hud.UnitFrames.SetTarget(
                            tgtCrest,
                            tgtCrestCol,
                            string.IsNullOrEmpty(lk.Label) ? lk.ShipId : lk.Label,
                            $"{rangeKm:0.0} km | {tgtSubRole}{pdcPart}{closePart}",
                            spaceWrecked ? 0f : 1.0f,
                            tgtBarTxt,
                            tgtBarCol,
                            act1Label,
                            act1Cb,
                            "SCAN",
                            () => ExecutePlayerCommand("+tac/scan"),
                            lockedIsDerelict ? "APPROACH" : "HAIL",
                            lockedIsDerelict
                                ? (Action)(() => ExecutePlayerCommand(safeMatchToken ? $"+helm/approach {safeMatchId}" : "+helm/approach"))
                                : (Action)(() => ExecutePlayerCommand(safeMatchToken ? $"+tac/hail {safeMatchId}" : "+tac/hail")),
                            action1Interactable: spaceAct1Ok,
                            action2Interactable: !spaceWrecked,
                            action3Interactable: !spaceWrecked && (!lockedIsDerelict || !spaceDryDv));
                    }
                    else if (!string.IsNullOrEmpty(SpaceStage?.SelectedRockId))
                    {
                        string rk = SpaceStage.SelectedRockId;
                        bool spaceWrecked = ownSpaceWrecked;
                        bool spaceDryDv = SpaceStage.HasDeltaV && SpaceStage.DeltaVMps <= 0;
                        Hud.UnitFrames.SetTarget(
                            "ROCK",
                            new Color(0.56f, 0.42f, 0.14f, 0.96f),
                            $"ASTEROID {rk}",
                            "Zero-G Ore Pocket",
                            spaceWrecked ? 0f : 1f,
                            spaceWrecked ? "HULL WRECKED" : "MINING TARGET",
                            spaceWrecked ? new Color(0.76f, 0.18f, 0.16f, 0.95f) : new Color(0.86f, 0.66f, 0.22f, 0.95f),
                            "MATCH VEL",
                            () => ExecutePlayerCommand($"+helm/match {rk}"),
                            "LASER",
                            () => ExecutePlayerCommand("space:mine_laser"),
                            action1Interactable: !spaceWrecked && !spaceDryDv,
                            action2Interactable: !spaceWrecked);
                    }
                    else
                    {
                        Hud.UnitFrames.ClearTarget();
                    }
                    break;
                }
                case TacSimActiveStage.PlanetarySurface:
                {
                    int batt = SurfaceStage != null ? SurfaceStage.BatteryPct : 100;
                    int hop = SurfaceStage != null ? SurfaceStage.HopperLoadedTonnes : 0;
                    int hopCap = SurfaceStage != null ? Mathf.Max(1, SurfaceStage.HopperCapacityTonnes) : 6;
                    Hud.UnitFrames.UpdatePlayerFrame(
                        "SURF",
                        new Color(0.48f, 0.34f, 0.14f, 0.96f),
                        $"ROVER RIG {SurfaceStage?.AddressedRigSlot ?? 1}",
                        SurfaceStage?.ActiveSiteTitle ?? "Planetary Surface",
                        batt / 100f,
                        $"BATTERY {batt}%",
                        batt > 30 ? new Color(0.24f, 0.78f, 0.44f, 0.95f) : new Color(0.92f, 0.32f, 0.22f, 0.95f),
                        hop / (float)hopCap,
                        $"HOPPER {hop}/{hopCap} t",
                        new Color(0.24f, 0.74f, 0.92f, 0.95f),
                        $"CELL ({SurfaceStage?.AuthoritativeSiteCellX ?? 0}, {SurfaceStage?.AuthoritativeSiteCellY ?? 0})");
                    Hud.UnitFrames.ClearTarget();
                    break;
                }
                case TacSimActiveStage.SimulatorArena:
                {
                    if (ArenaStage != null && ArenaStage.IsSpectatorTheaterActive)
                    {
                        var doc = ArenaStage.ActiveReplayDoc;
                        var frame = ArenaStage.LatestReplayFrame;
                        int fIdx = ArenaStage.ReplayFocusUnitIndex;
                        string focusCs = (doc != null && fIdx >= 0 && fIdx < doc.Roster.Count) ? doc.Roster[fIdx].Callsign : "ARENA";
                        bool isBlue = doc != null && fIdx >= 0 && fIdx < doc.Roster.Count && doc.Roster[fIdx].IsBlue;
                        bool isLive = ArenaStage.IsLiveObserverActive;
                        float prog = (doc != null && doc.EndMs > 0) ? Mathf.Clamp01(ArenaStage.ReplayCursorMs / doc.EndMs) : 1f;
                        int redAlive = frame != null ? frame.RedAliveCount : 0;
                        int blueAlive = frame != null ? frame.BlueAliveCount : 0;
                        Hud.UnitFrames.UpdatePlayerFrame(
                            isLive ? "LIVE" : "TAPE",
                            isBlue ? new Color(0.18f, 0.38f, 0.72f, 0.96f) : new Color(0.68f, 0.24f, 0.20f, 0.96f),
                            $"CAM: {focusCs} (MATCH #{ArenaStage.ActiveSpectatorMatchId})",
                            isLive ? "Staff Live Observer (1 Hz)" : $"Replay {ArenaStage.ReplayPlaybackSpeed:0.#}x | SPACE: Play/Pause",
                            prog,
                            isLive ? "LIVE FEED" : $"TAPE {TacSimArenaReplayModel.FormatClockText((long)ArenaStage.ReplayCursorMs)}",
                            new Color(0.24f, 0.78f, 0.96f, 0.95f),
                            (redAlive + blueAlive) > 0 ? redAlive / (float)(redAlive + blueAlive) : 0.5f,
                            $"RED {redAlive} vs BLUE {blueAlive}",
                            new Color(0.86f, 0.34f, 0.28f, 0.95f),
                            "TAB: Next Unit | V: Cupola | ESC: Close");
                        if (doc != null && fIdx >= 0 && fIdx < doc.Roster.Count)
                        {
                            bool focusWrecked = frame != null && fIdx < frame.IsWrecked.Length && frame.IsWrecked[fIdx];
                            string focusSub = focusWrecked ? "HULL WRECKED" : (isLive ? "ACTIVE COMBATANT (LIVE)" : "ACTIVE COMBATANT");
                            string focusBar = focusWrecked ? "WRECKED" : "OPERATIONAL";
                            var liveObs = isLive ? ArenaStage.ActiveObserverPicture : null;
                            if (liveObs != null && fIdx < liveObs.Units.Count)
                            {
                                var ou = liveObs.Units[fIdx];
                                focusWrecked = ou.IsWreck;
                                bool isPowerOnline = !string.IsNullOrEmpty(ou.Flags) && ou.Flags.IndexOf('p') >= 0;
                                focusBar = ou.IsWreck
                                    ? "WRECKED"
                                    : (ou.IsStarting ? "STARTING" : (ou.IsHeld ? "HELD" : (isPowerOnline ? "ONLINE" : "COLD")));
                                focusSub = $"#{ou.ObjectId} {(ou.IsMachine ? "AI" : "PILOT")} · {focusBar}";
                            }
                            else if (!isLive)
                            {
                                int fShots = 0, fHits = 0, fKills = 0;
                                float curMs = ArenaStage.ReplayCursorMs;
                                for (int si = 0; si < doc.Shots.Count; si++)
                                {
                                    var sh = doc.Shots[si];
                                    if (sh.TimeMs > curMs) continue;
                                    if (sh.ShooterIndex == fIdx)
                                    {
                                        fShots++;
                                        if (string.Equals(sh.Outcome, "hit", StringComparison.OrdinalIgnoreCase)) fHits++;
                                    }
                                }
                                for (int wi = 0; wi < doc.Destroyed.Count; wi++)
                                {
                                    var wk = doc.Destroyed[wi];
                                    if (wk.TimeMs > curMs) continue;
                                    int killer = -1;
                                    long bestHitMs = -1;
                                    for (int si = 0; si < doc.Shots.Count; si++)
                                    {
                                        var sh = doc.Shots[si];
                                        if (sh.TimeMs > wk.TimeMs) continue;
                                        if (sh.TargetIndex == wk.RosterIndex &&
                                            string.Equals(sh.Outcome, "hit", StringComparison.OrdinalIgnoreCase) &&
                                            sh.TimeMs >= bestHitMs)
                                        {
                                            bestHitMs = sh.TimeMs;
                                            killer = sh.ShooterIndex;
                                        }
                                    }
                                    if (killer == fIdx) fKills++;
                                }
                                if (fShots > 0 || fKills > 0)
                                    focusSub = $"{(focusWrecked ? "WRECK" : "ACTIVE")} · {fHits}H/{fShots}S{(fKills > 0 ? $" · {fKills}K" : string.Empty)}";
                            }
                            bool canCycleRoster = doc.Roster.Count > 1;
                            Hud.UnitFrames.SetTarget(
                                isBlue ? "BLUE" : "RED",
                                focusWrecked
                                    ? new Color(0.36f, 0.34f, 0.38f, 0.96f)
                                    : (isBlue ? new Color(0.18f, 0.42f, 0.78f, 0.96f) : new Color(0.72f, 0.22f, 0.20f, 0.96f)),
                                focusCs,
                                focusSub,
                                focusWrecked ? 0f : 1f,
                                focusBar,
                                focusWrecked
                                    ? new Color(0.45f, 0.42f, 0.46f, 0.95f)
                                    : (isBlue ? new Color(0.28f, 0.68f, 0.96f, 0.95f) : new Color(0.92f, 0.34f, 0.28f, 0.95f)),
                                "PREV",
                                () => ArenaStage?.CycleReplayFocusUnit(-1),
                                "NEXT",
                                () => ArenaStage?.CycleReplayFocusUnit(1),
                                "CLOSE",
                                CloseActiveReplayOrObserver,
                                action1Interactable: canCycleRoster,
                                action2Interactable: canCycleRoster,
                                action3Interactable: true);
                        }
                        else
                        {
                            Hud.UnitFrames.ClearTarget();
                        }
                        break;
                    }
                    var st = ArenaStage?.State;
                    if (st != null)
                    {
                        float avgArmor = st.IsWreck
                            ? 0f
                            : (st.ArmorFrontPct + st.ArmorLeftPct + st.ArmorRightPct + st.ArmorRearPct) * 0.25f;
                        float heatFrac = (!st.IsWreck && st.HeatMax > 0) ? Mathf.Clamp01(st.Heat / (float)st.HeatMax) : 0f;
                        bool isRed = string.Equals(st.Party, "R", StringComparison.OrdinalIgnoreCase);
                        string coverTag = (!st.IsWreck && !string.IsNullOrEmpty(ArenaStage.CurrentTerrainIntel.CoverLabel))
                            ? $" | {ArenaStage.CurrentTerrainIntel.CoverLabel}"
                            : string.Empty;
                        string clockTag = st.ArenaClockMs > 0 ? $"{TacSimArenaReplayModel.FormatClockText(st.ArenaClockMs)} | " : string.Empty;
                        bool arenaPowerOff = string.Equals(st.Power, "off", StringComparison.OrdinalIgnoreCase) ||
                            string.Equals(st.Power, "offline", StringComparison.OrdinalIgnoreCase);
                        bool arenaPowerStarting = string.Equals(st.Power, "starting", StringComparison.OrdinalIgnoreCase);
                        bool arenaPowerNotOnline = arenaPowerOff || arenaPowerStarting;
                        string ecmTag = (!st.IsWreck && !arenaPowerNotOnline && st.HasEcm) ? (st.EmconSilent ? " | SIL" : " | ECM") : string.Empty;
                        string jamTag = (!st.IsWreck && st.ReceiverReachPercent > 0 && st.ReceiverReachPercent < 100) ? $" | JAM {st.ReceiverReachPercent}%" : string.Empty;
                        bool arenaUnarmed = !st.IsWreck && ArenaStage.IsUnarmedHull;
                        bool arenaAllDry = !st.IsWreck && !arenaUnarmed && ArenaStage.AreAllArenaWeaponsDry();
                        string holdTag = (!st.IsWreck && !arenaPowerNotOnline && !arenaUnarmed && !arenaAllDry && !st.WeaponsFree) ? " | HOLD" : string.Empty;
                        string killsTag = st.MatchKills > 0 ? $" | {st.MatchKills}K" : string.Empty;
                        string wreckTitleTag = st.IsWreck
                            ? " [WRECK]"
                            : (arenaPowerOff
                                ? " [COLD]"
                                : (arenaPowerStarting
                                    ? " [BOOT]"
                                    : (st.Immobile
                                        ? " [IMMOB]"
                                        : (arenaUnarmed
                                            ? " [UNARM]"
                                            : (arenaAllDry ? " [DRY]" : string.Empty)))));
                        Hud.UnitFrames.UpdatePlayerFrame(
                            isRed ? "RED" : "BLUE",
                            isRed ? new Color(0.68f, 0.20f, 0.20f, 0.96f) : new Color(0.18f, 0.38f, 0.72f, 0.96f),
                            $"{st.Callsign} [{st.Mode.ToUpperInvariant()}]{wreckTitleTag}",
                            st.IsWreck ? "0 kph | SYSTEMS OFFLINE" : $"{st.SpeedKph:0} kph | HDG {st.HeadingDeg:000}°{coverTag}",
                            avgArmor / 100f,
                            st.IsWreck ? "ARMOR 0% [WRECK]" : $"ARMOR {Mathf.RoundToInt(avgArmor)}% (F{st.ArmorFrontPct})",
                            avgArmor > 45f ? new Color(0.22f, 0.76f, 0.44f, 0.95f) : new Color(0.90f, 0.30f, 0.22f, 0.95f),
                            heatFrac,
                            st.IsWreck ? "HULL DESTROYED" : (st.Overheated ? "OVERHEATED!" : $"HEAT {Mathf.RoundToInt(heatFrac * 100f)}%"),
                            (st.IsWreck || st.Overheated) ? new Color(0.96f, 0.22f, 0.18f, 0.95f) : new Color(0.92f, 0.56f, 0.16f, 0.95f),
                            $"{clockTag}R{st.RedAliveCount}vB{st.BlueAliveCount}{ecmTag}{jamTag}{holdTag}{killsTag}");

                        if (!string.IsNullOrEmpty(st.LockedDesignator))
                        {
                            string des = st.LockedDesignator;
                            bool validScanDes = MushProtocol.TryValidateSafeCommandToken(des, out string safeDes);
                            string aspectInfo = string.Empty;
                            string healthBadge = string.Empty;
                            string bandMoveInfo = string.Empty;
                            string staleInfo = string.Empty;
                            bool targetWrecked = false;
                            bool targetFriendly = false;
                            bool targetNeutral = false;
                            if (ArenaStage.TryGetLockedContact(out var lockedCt) && lockedCt != null)
                            {
                                targetWrecked = lockedCt.IsWreck;
                                targetFriendly = !targetWrecked && TacSimGroundCombatTactics.IsFriendlyContact(lockedCt);
                                targetNeutral = !targetWrecked && !targetFriendly && TacSimGroundCombatTactics.IsNeutralContact(lockedCt);
                                string asp = !string.IsNullOrEmpty(lockedCt.Aspect) ? lockedCt.Aspect.ToUpperInvariant() : "FRONT";
                                aspectInfo = $" · {asp}";
                                string hw = (lockedCt.HealthWord ?? string.Empty).Trim().ToLowerInvariant();
                                if (lockedCt.IsWreck) healthBadge = " [WRECK]";
                                else if (targetFriendly) healthBadge = " [ALLY]";
                                else if (targetNeutral) healthBadge = " [NEUT]";
                                else if (hw == "crippled" || hw == "critical") healthBadge = " [CRIT]";
                                else if (hw == "scarred" || hw == "damaged") healthBadge = " [SCAR]";
                                else if (!string.IsNullOrEmpty(lockedCt.ConditionBands))
                                {
                                    string lowBands = lockedCt.ConditionBands.ToLowerInvariant();
                                    if (lowBands.IndexOf('r') >= 0 || lowBands.IndexOf('d') >= 0) healthBadge = " [CRIT]";
                                    else if (lowBands.IndexOf('y') >= 0) healthBadge = " [SCAR]";
                                }
                                if (!string.IsNullOrEmpty(lockedCt.Band))
                                    bandMoveInfo += $" · {lockedCt.Band.ToUpperInvariant()}";
                                if (lockedCt.Moving)
                                    bandMoveInfo += " · MOV";
                                if (!lockedCt.IsWreck && !targetFriendly && !targetNeutral && lockedCt.AgeMs >= 10000)
                                    staleInfo = $" · STALE {lockedCt.AgeMs / 1000}s";
                            }
                            bool canActOnTarget = !st.IsWreck && !targetWrecked;
                            bool canShowFireActions = canActOnTarget && !targetFriendly && !arenaUnarmed;
                            int totalArenaWeapons = st.Weapons != null ? st.Weapons.Count : 0;
                            int readyArenaWeapons = 0;
                            int bestLoadedHitPct = -1;
                            bool allArenaWeaponsDry = totalArenaWeapons > 0;
                            if (st.Weapons != null)
                            {
                                for (int wi = 0; wi < st.Weapons.Count; wi++)
                                {
                                    var wp = st.Weapons[wi];
                                    if (wp == null) continue;
                                    bool wpDry = wp.RoundsMax > 0 && wp.Rounds <= 0;
                                    if (!wpDry)
                                    {
                                        allArenaWeaponsDry = false;
                                        if (wp.HitPercent > bestLoadedHitPct) bestLoadedHitPct = wp.HitPercent;
                                        if (wp.Ready) readyArenaWeapons++;
                                    }
                                }
                            }
                            int displayHitPct = bestLoadedHitPct > 0 ? bestLoadedHitPct : st.LockHitPercent;
                            bool canFireTarget = !targetFriendly && !arenaPowerNotOnline && !arenaUnarmed && (totalArenaWeapons == 0 || readyArenaWeapons > 0);
                            string targetCrest = targetWrecked ? "WRECK" : (targetFriendly ? "ALLY" : (targetNeutral ? "NEUT" : "LOCK"));
                            Color targetCrestCol = targetWrecked
                                ? new Color(0.36f, 0.34f, 0.38f, 0.96f)
                                : (targetFriendly
                                    ? new Color(0.18f, 0.50f, 0.74f, 0.96f)
                                    : (targetNeutral
                                        ? new Color(0.32f, 0.48f, 0.58f, 0.96f)
                                        : new Color(0.76f, 0.20f, 0.18f, 0.96f)));
                            float targetBarFill = (st.IsWreck || targetWrecked || targetFriendly || targetNeutral || arenaPowerNotOnline || arenaUnarmed || allArenaWeaponsDry) ? 0f : displayHitPct / 100f;
                            string targetBarTxt = st.IsWreck
                                ? "HULL WRECKED"
                                : (targetWrecked
                                    ? "TARGET WRECKED"
                                    : (targetFriendly
                                        ? "FRIENDLY CONTACT"
                                        : (targetNeutral
                                            ? "NEUTRAL CONTACT"
                                            : (arenaPowerOff
                                                ? "REACTOR COLD"
                                                : (arenaPowerStarting
                                                    ? "REACTOR STARTING"
                                                    : (arenaUnarmed
                                                        ? "UNARMED HULL"
                                                        : (allArenaWeaponsDry ? "NO AMMO" : $"SOLUTION {displayHitPct}%")))))));
                            Color targetBarCol = (st.IsWreck || targetWrecked)
                                ? new Color(0.45f, 0.42f, 0.46f, 0.95f)
                                : (targetFriendly
                                    ? new Color(0.28f, 0.72f, 0.96f, 0.95f)
                                    : (targetNeutral
                                        ? new Color(0.56f, 0.72f, 0.84f, 0.95f)
                                        : (arenaPowerNotOnline
                                            ? new Color(0.86f, 0.58f, 0.16f, 0.95f)
                                            : (arenaUnarmed
                                                ? new Color(0.42f, 0.56f, 0.68f, 0.95f)
                                                : (allArenaWeaponsDry ? new Color(0.76f, 0.20f, 0.18f, 0.95f) : new Color(0.92f, 0.42f, 0.24f, 0.95f))))));
                            Hud.UnitFrames.SetTarget(
                                targetCrest,
                                targetCrestCol,
                                $"CONTACT {des}{healthBadge}",
                                $"{st.LockRangeM:0}m{aspectInfo}{bandMoveInfo}{staleInfo}",
                                targetBarFill,
                                targetBarTxt,
                                targetBarCol,
                                canShowFireActions ? "FIRE" : null,
                                canShowFireActions ? (Action)(() => { if (ArenaStage.MayFireAtLock()) HandleArenaCockpitVerb("fire"); }) : null,
                                canActOnTarget ? "SCAN" : null,
                                canActOnTarget ? (Action)(() => HandleArenaCockpitVerb(validScanDes ? $"scan {safeDes}" : "scan")) : null,
                                canShowFireActions ? "VOLLEY" : null,
                                canShowFireActions ? (Action)(() => { if (ArenaStage.MayFireAtLock()) HandleArenaCockpitVerb("fire all"); }) : null,
                                action1Interactable: canFireTarget,
                                action2Interactable: true,
                                action3Interactable: canFireTarget);
                        }
                        else
                        {
                            Hud.UnitFrames.ClearTarget();
                        }
                    }
                    break;
                }
            }
        }

        private void RefreshOrbitalReadout()
        {
            if (Hud?.Overlays == null || SpaceStage == null) return;
            string rockForSpeed = !string.IsNullOrEmpty(SpaceStage.SelectedRockId)
                ? SpaceStage.SelectedRockId
                : (SpaceStage.HasClusterMiningTelemetry ? SpaceStage.AuthoritativeApproachingRockId : string.Empty);
            double rockRelSpeed = SpaceStage.TryGetRockRelSpeedMps(rockForSpeed, out double rSpd) ? rSpd : -1.0;
            Hud.Overlays.UpdateOrbitalTargetReadout(
                SpaceStage.SelectedRockId,
                SpaceStage.LockedContactId,
                SpaceStage.HasClusterMiningTelemetry ? SpaceStage.AuthoritativeMatchedRockId : null,
                SpaceStage.HasClusterMiningTelemetry ? SpaceStage.AuthoritativeApproachingRockId : null,
                SpaceStage.ActiveLock?.Facet,
                rockRelSpeedMps: rockRelSpeed);
        }

        /// <summary>
        /// Wave MU: Resolves surface rig UI actions (<c>surface:scan</c>, <c>surface:mine_stop</c>,
        /// <c>surface:plan:&lt;targets&gt;[:&lt;family&gt;]</c>, <c>surface:plan_clear</c>, etc.)
        /// into canonical <c>mushd</c> <c>+tv/&lt;slot&gt;</c> commands.
        /// </summary>
        public static string ResolveSurfaceCommand(string cmd, int slot)
        {
            int safeSlot = Mathf.Max(1, slot);
            if (string.IsNullOrWhiteSpace(cmd)) return null;
            if (cmd == "surface:scan") return $"+tv/{safeSlot} scan go";
            if (cmd == "surface:sound") return $"+tv/{safeSlot} sound go";
            if (cmd == "surface:sound_quiet") return TacSimEconomyParsers.FormatSurfaceQuietSoundCommand(safeSlot, confirm: true);
            if (cmd == "surface:quiet_on") return TacSimEconomyParsers.FormatSurfaceQuietAlertsCommand(mute: true);
            if (cmd == "surface:quiet_off") return TacSimEconomyParsers.FormatSurfaceQuietAlertsCommand(mute: false);
            if (cmd == "surface:mine") return $"+tv/{safeSlot} mine go";
            if (cmd == "surface:mine_stop") return $"+tv/{safeSlot} mine stop";
            if (cmd == "surface:plan_show") return TacSimEconomyParsers.FormatSurfacePlanShowCommand(safeSlot);
            if (cmd == "surface:plan_clear") return $"+tv/{safeSlot} plan clear";
            if (cmd == "surface:permissions") return TacSimEconomyParsers.FormatSurfacePermissionsCommand(safeSlot, confirm: false);
            if (cmd == "surface:launch") return $"+tv/{safeSlot} launch go";
            if (cmd == "surface:dump") return $"+tv/{safeSlot} dump go";
            if (cmd == "surface:unload") return $"+tv/{safeSlot} unload go";
            if (cmd == "surface:recover") return $"+tv/{safeSlot} recover go";
            if (cmd == "surface:release") return TacSimEconomyParsers.FormatSurfaceFieldRecoveryCommand(safeSlot, "release", string.Empty, confirm: true);
            if (cmd == "surface:load") return TacSimEconomyParsers.FormatSurfaceFieldRecoveryCommand(safeSlot, "load", string.Empty, confirm: true);
            if (cmd == "surface:claim_stake") return $"+claim/stake {safeSlot} go";
            if (cmd.StartsWith("surface:posture:", StringComparison.OrdinalIgnoreCase))
            {
                string mode = cmd.Substring("surface:posture:".Length).Trim();
                return TacSimEconomyParsers.FormatSurfacePostureCommand(safeSlot, mode);
            }
            if (cmd.StartsWith("surface:tow", StringComparison.OrdinalIgnoreCase))
            {
                string target = cmd.Length > "surface:tow:".Length && cmd["surface:tow".Length] == ':'
                    ? cmd.Substring("surface:tow:".Length).Trim()
                    : string.Empty;
                return TacSimEconomyParsers.FormatSurfaceFieldRecoveryCommand(safeSlot, "tow", target, confirm: true);
            }
            if (cmd.StartsWith("surface:pickup", StringComparison.OrdinalIgnoreCase))
            {
                string target = cmd.Length > "surface:pickup:".Length && cmd["surface:pickup".Length] == ':'
                    ? cmd.Substring("surface:pickup:".Length).Trim()
                    : string.Empty;
                return TacSimEconomyParsers.FormatSurfaceFieldRecoveryCommand(safeSlot, "pickup", target, confirm: true);
            }
            if (cmd.StartsWith("surface:scrap", StringComparison.OrdinalIgnoreCase))
            {
                string target = cmd.Length > "surface:scrap:".Length && cmd["surface:scrap".Length] == ':'
                    ? cmd.Substring("surface:scrap:".Length).Trim()
                    : string.Empty;
                return TacSimEconomyParsers.FormatSurfaceFieldRecoveryCommand(safeSlot, "scrap", target, confirm: true);
            }
            if (cmd.StartsWith("surface:mine_targeted:", StringComparison.OrdinalIgnoreCase))
            {
                string[] segs = cmd.Substring("surface:mine_targeted:".Length).Split(':');
                string fam = segs.Length > 0 ? segs[0] : string.Empty;
                int? cyc = segs.Length > 1 && int.TryParse(segs[1], out int parsedCyc) && parsedCyc > 0 ? parsedCyc : (int?)null;
                return TacSimEconomyParsers.FormatSurfaceTargetedMineCommand(safeSlot, fam, cyc, confirm: true);
            }
            if (cmd.StartsWith("surface:launch_mind:", StringComparison.OrdinalIgnoreCase))
            {
                string payload = cmd.Substring("surface:launch_mind:".Length);
                int pipeIdx = payload.IndexOf('|');
                string mind = pipeIdx >= 0 ? payload.Substring(0, pipeIdx) : payload;
                string org = pipeIdx >= 0 ? payload.Substring(pipeIdx + 1) : string.Empty;
                return TacSimEconomyParsers.FormatSurfaceMindLaunchCommand(safeSlot, mind, org, confirm: true);
            }
            if (cmd.StartsWith("surface:plan:", StringComparison.OrdinalIgnoreCase))
            {
                string payload = cmd.Substring("surface:plan:".Length).Trim();
                if (string.IsNullOrEmpty(payload)) return null;
                int colonIdx = payload.IndexOf(':');
                string rawTargets = colonIdx >= 0 ? payload.Substring(0, colonIdx) : payload;
                string rawFam = colonIdx >= 0 ? payload.Substring(colonIdx + 1) : string.Empty;
                var cleanTargets = new List<string>(8);
                foreach (string part in rawTargets.Split(','))
                {
                    string tok = part.Trim().ToUpperInvariant();
                    if (tok.Length > 0 && tok.Length <= 8 && MushProtocol.TryValidateSafeCommandToken(tok, out string safeTok))
                        cleanTargets.Add(safeTok);
                }
                if (cleanTargets.Count == 0) return null;
                string targetList = string.Join(",", cleanTargets);
                string canonFam = TacSim.Surface.SurfaceMiningController.NormalizeCanonicalOreFamilyToken(rawFam);
                return string.IsNullOrEmpty(canonFam)
                    ? $"+tv/{safeSlot} plan {targetList} go"
                    : $"+tv/{safeSlot} plan {targetList} family={canonFam} go";
            }
            return null;
        }

        /// <summary>
        /// Resolves orbital mining UI actions (<c>space:helm_match</c>, <c>space:mine_laser</c>, <c>space:mine_drones</c>)
        /// into canonical <c>mushd</c> commands, gating extraction on authoritative RCS velocity match (<c>+helm/match &lt;rock&gt;</c>).
        /// </summary>
        public static string ResolveOrbitalMiningCommand(
            string uiAction,
            string selectedRockId,
            bool hasClusterTelemetry,
            string authoritativeMatchedRockId,
            out string refusalNotice)
        {
            refusalNotice = null;
            if (!MushProtocol.TryValidateSafeCommandToken(selectedRockId, out string validRock))
            {
                refusalNotice = "Select an orbital rock (`A`, `B`, or `C`) first.";
                return null;
            }
            string rock = validRock.ToUpperInvariant();
            string safeRock = MushProtocol.EscapeUnityRichText(rock);

            if (string.Equals(uiAction, "space:helm_match", StringComparison.OrdinalIgnoreCase))
                return $"+helm/match {rock}";

            // Both `+mine/laser` and `+mine/drones` unconditionally require `session.matched_rock == Some(rock)` on `mushd`.
            if (!string.Equals(authoritativeMatchedRockId, rock, StringComparison.OrdinalIgnoreCase))
            {
                refusalNotice = $"Lock RCS velocity match on Rock {safeRock} first (click <b>MATCH VEL</b> / `+helm/match {safeRock}` inside 2,000 m & ‹ 5 m/s).";
                return null;
            }

            if (string.Equals(uiAction, "space:mine_laser", StringComparison.OrdinalIgnoreCase))
                return $"+mine/laser {rock}";
            if (uiAction != null && uiAction.StartsWith("space:mine_laser:", StringComparison.OrdinalIgnoreCase))
            {
                string rawFam = uiAction.Substring("space:mine_laser:".Length).Trim().ToLowerInvariant();
                if (MushProtocol.TryValidateSafeCommandToken(rawFam, out string safeFam))
                    return $"+mine/laser {rock} {safeFam}";
                return $"+mine/laser {rock}";
            }
            if (string.Equals(uiAction, "space:mine_drones", StringComparison.OrdinalIgnoreCase))
                return $"+mine/drones {rock} 1";
            if (string.Equals(uiAction, "space:mine_drones_full", StringComparison.OrdinalIgnoreCase))
                return $"+mine/drones {rock} 4";
            if (uiAction != null && uiAction.StartsWith("space:mine_drones:", StringComparison.OrdinalIgnoreCase))
            {
                string tail = uiAction.Substring("space:mine_drones:".Length).Trim();
                string[] parts = tail.Split(':');
                int count = 1;
                if (parts.Length >= 1 && int.TryParse(parts[0], System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out int parsedCount))
                    count = Mathf.Clamp(parsedCount, 1, 4);
                if (parts.Length >= 2 && MushProtocol.TryValidateSafeCommandToken(parts[1].Trim().ToLowerInvariant(), out string safeFam))
                    return $"+mine/drones {rock} {count} {safeFam}";
                return $"+mine/drones {rock} {count}";
            }

            refusalNotice = $"Unknown orbital mining action `{MushProtocol.EscapeUnityRichText(uiAction)}`.";
            return null;
        }

        private void RefreshLoadedContentAfterSync()
        {
            var cats = _contentSync?.LastUpdatedCategories;
            bool rebuildAll = cats == null || cats.Count == 0;
            bool dirtyMarket = rebuildAll;
            bool dirtyStation = rebuildAll;
            bool dirtyUnit = rebuildAll;
            bool dirtyRegion = rebuildAll;
            bool dirtyArena = rebuildAll;
            if (!rebuildAll)
            {
                foreach (string c in cats)
                {
                    if (string.Equals(c, "all", StringComparison.OrdinalIgnoreCase))
                    {
                        dirtyMarket = dirtyStation = dirtyUnit = dirtyRegion = dirtyArena = true;
                        break;
                    }
                    if (string.Equals(c, "market", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(c, "economy", StringComparison.OrdinalIgnoreCase)) dirtyMarket = true;
                    if (string.Equals(c, "neighborhood", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(c, "atlas", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(c, "cast", StringComparison.OrdinalIgnoreCase)) dirtyStation = true;
                    if (string.Equals(c, "unit", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(c, "weapon", StringComparison.OrdinalIgnoreCase)) dirtyUnit = true;
                    if (string.Equals(c, "region", StringComparison.OrdinalIgnoreCase)) dirtyRegion = true;
                    if (string.Equals(c, "arena", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(c, "arena_atlas", StringComparison.OrdinalIgnoreCase)) dirtyArena = true;
                }
            }

            if (dirtyMarket)
                TradeState?.ReloadGoodsCatalog();

            if (dirtyStation && StationWorld != null)
            {
                if (!_isAboardShip && _lastRoomView != null)
                {
                    string prevLoadedPack = StationWorld.LoadedPackId;
                    string desiredPack = _lastRoomView.Atlas != null && !string.IsNullOrEmpty(_lastRoomView.Atlas.Pack)
                        ? _lastRoomView.Atlas.Pack
                        : (_lastRoomView.Atlas != null ? _lastRoomView.Atlas.NeighborhoodPack : null);
                    string rebuildPackId = !string.IsNullOrEmpty(desiredPack) ? desiredPack : StationWorld.LoadedPackId;
                    bool rebuiltGeometry = !string.IsNullOrEmpty(rebuildPackId) &&
                                           StationWorld.RebuildStationIfContentChanged(AssetCatalog, rebuildPackId);

                    if (rebuiltGeometry)
                    {
                        _navWalker.Cancel();
                    }

                    if (rebuiltGeometry && StationWorld.TryMatchStationRoom(_lastRoomView, out string syncedEntry))
                    {
                        bool switchedPack = !string.Equals(prevLoadedPack, StationWorld.LoadedPackId, StringComparison.OrdinalIgnoreCase);
                        string physRoom = Player != null
                            ? StationWorld.TryFindContainingRoomWithHysteresis(Player.transform.position, StationWorld.ActiveRoomEntryId)
                            : null;
                        bool playerWalkedAhead = !switchedPack && !string.IsNullOrEmpty(physRoom) &&
                                                 StationWorld.AreRoomsConnectedWithinHops(syncedEntry, physRoom, maxHops: 3);

                        _serverStationRoomEntry = syncedEntry;
                        StationWorld.ApplyRoomView(
                            _lastRoomView,
                            _ws != null && _ws.ActiveCharacter != null ? _ws.ActiveCharacter.Id : null,
                            updateHighlight: !playerWalkedAhead || physRoom == syncedEntry);
                        if (playerWalkedAhead && physRoom != syncedEntry)
                            StationWorld.HighlightActiveRoom(physRoom);

                        if (Player != null && (switchedPack || !playerWalkedAhead))
                        {
                            Player.TeleportTo(StationWorld.GetRoomSpawnPosition(syncedEntry), 0f);
                        }
                        string activeUiRoom = playerWalkedAhead && !string.IsNullOrEmpty(physRoom) ? physRoom : syncedEntry;
                        string surface = _lastRoomView.Atlas != null && !string.IsNullOrEmpty(_lastRoomView.Atlas.Surface)
                            ? _lastRoomView.Atlas.Surface.ToUpperInvariant()
                            : "STATION";
                        Hud?.UpdateTopBar($"{_lastRoomView.Name.ToUpperInvariant()} [{surface}]", $"{_currentClockStr} | {_currentHullBadge}");
                        Hud?.RefreshContextualQuickActions(activeUiRoom, false);
                    }
                }
                else if (!string.IsNullOrEmpty(StationWorld.LoadedPackId))
                {
                    string prevRoom = StationWorld.ActiveRoomEntryId ?? _serverStationRoomEntry;
                    if (StationWorld.RebuildStationIfContentChanged(AssetCatalog, StationWorld.LoadedPackId))
                    {
                        _navWalker.Cancel();
                        if (!string.IsNullOrEmpty(prevRoom))
                            StationWorld.HighlightActiveRoom(prevRoom);
                    }
                }
            }
            if (dirtyUnit && ShipInterior != null && !string.IsNullOrEmpty(ShipInterior.LoadedUnitId))
            {
                _navWalker.Cancel();
                ShipInterior.BuildInterior(AssetCatalog, ShipInterior.LoadedUnitId);
                if (CameraRig != null)
                {
                    CameraRig.BridgeViewAnchor = ShipInterior.BridgeCameraAnchor;
                    CameraRig.BridgeHoloPivot = ShipInterior.BridgeHoloCenter;
                }
                if (_isAboardShip && _lastRoomView != null)
                    ShipInterior.ApplyRoomView(_lastRoomView, _ws != null && _ws.ActiveCharacter != null ? _ws.ActiveCharacter.Id : null);
            }
            if (dirtyRegion && SurfaceStage != null && !SurfaceStage.IsExcursionActive && !string.IsNullOrEmpty(SurfaceStage.ActiveSiteSlug))
            {
                SurfaceStage.BuildSurfaceStage(AssetCatalog, SurfaceStage.ActiveSiteSlug);
            }
            if (dirtyArena && ArenaStage != null && !ArenaStage.IsArenaActive)
            {
                ArenaStage.Catalog = AssetCatalog;
            }
        }

        /// <summary>
        /// Clears all session-scoped world, trade, space, surface, and arena runtime state so switching accounts
        /// or characters after disconnect never leaks prior state into the next login.
        /// </summary>
        public void ResetSessionState()
        {
            _isAboardShip = false;
            _hullIsDocked = true;
            _playerChoseBridgeInteriorForCurrentVoyage = false;
            _pendingLeaveShipAtAirlock = false;
            _awaitingInitialRoomSync = true;
            _limboAutoEnterAttempted = false;
            _lastCelebratedSimDebriefMatchId = 0UL;
            _lastRoomView = null;
            _serverStationRoomEntry = null;
            _serverShipCompartment = null;
            _navWalker.Cancel();
            _nextMoveStepAllowedAt = 0f;
            _currentHullBadge = "NO CHARTER";
            _tradePageAskedAfter = 0;
            _lastAutoTradeRefreshAt = -10f;
            ClearAllBatchQueues();

            TacSimContentLoader.ClearDynamicPacks();
            TradeState?.ResetSessionState();
            if (ArenaStage != null) ArenaStage.ResetSessionState();
            if (SurfaceStage != null) SurfaceStage.ResetSessionState();
            if (SpaceStage != null) SpaceStage.ResetSessionState();
            if (ShipInterior != null) ShipInterior.ResetSessionState();
            if (StationWorld != null) StationWorld.ResetSessionState();
            if (Wayfinder != null) Wayfinder.ClearRoute();
            if (TargetRing != null) TargetRing.ClearTarget();
            if (CameraRig != null) CameraRig.AmbientOrbitalDriftEnabled = false;
            if (Player != null)
            {
                Player.ClearSelectedTarget();
                Player.IsSeatedAtHelm = false;
                Player.SetStagePhysicsSuspended(false);
            }
            if (CameraRig != null)
                CameraRig.SetMode(CameraRigMode.ThirdPersonWalk);
            if (Hud != null)
                Hud.RefreshContextualQuickActions(string.Empty, false);
        }

        private async void HandleAuthSubmitted(string baseUrl, string account, string password, string charName, bool isRegister, PlayerAvatarPreset avatar)
        {
            if (_authInFlight || _connectInFlight)
            {
                if (Hud != null)
                    Hud.SetLoginStatus("Authentication already in progress...");
                return;
            }
            if (string.IsNullOrWhiteSpace(account) || string.IsNullOrEmpty(password))
            {
                Hud.SetLoginStatus("Please enter both Account Name and Password.");
                return;
            }
            if (isRegister && string.IsNullOrWhiteSpace(charName))
            {
                Hud.SetLoginStatus("Please enter a Character Name to create with your new account.");
                return;
            }

            _authInFlight = true;
            try
            {
                string safeAccount = MushProtocol.EscapeUnityRichText(account);
                string safeUrl = MushProtocol.EscapeUnityRichText(MushAuthClient.SanitizeUrlForDisplayOrStorage(baseUrl));
                Hud.SetLoginStatus(isRegister ? $"Registering '{safeAccount}' on {safeUrl}..." : $"Signing in to {safeUrl} as '{safeAccount}'...");
                MushAuthSession session = isRegister
                    ? await MushAuthClient.RegisterAsync(baseUrl, account, password, charName)
                    : await MushAuthClient.LoginAsync(baseUrl, account, password);

                if (session.Characters.Count == 0)
                {
                    Hud.SetLoginStatus("Login succeeded, but account has no characters.");
                    return;
                }

                MushCharacterSlot exactMatch = null;
                if (!string.IsNullOrWhiteSpace(charName))
                {
                    for (int i = 0; i < session.Characters.Count; i++)
                    {
                        if (string.Equals(session.Characters[i].Name, charName, StringComparison.OrdinalIgnoreCase))
                        {
                            exactMatch = session.Characters[i];
                            break;
                        }
                    }
                }

                _authInFlight = false;
                if (exactMatch != null)
                    HandleCharacterSelected(session, exactMatch, avatar);
                else if (session.Characters.Count == 1)
                    HandleCharacterSelected(session, session.Characters[0], avatar);
                else
                    Hud.ShowCharacterPicker(session);
            }
            catch (Exception ex)
            {
                string redacted = MushAuthClient.RedactSensitiveTokens(ex.ToString());
                Debug.LogWarning($"[TacSim Auth] {redacted}");
                string safeMsg = MushProtocol.EscapeUnityRichText(MushAuthClient.RedactSensitiveTokens(ex.Message));
                Hud.SetLoginStatus($"<color=#FF8877>{safeMsg}</color>");
            }
            finally
            {
                _authInFlight = false;
            }
        }

        private async void HandleCharacterSelected(MushAuthSession session, MushCharacterSlot chosen, PlayerAvatarPreset avatar)
        {
            if (_connectInFlight)
            {
                if (Hud != null)
                    Hud.SetLoginStatus("Connection already in progress...");
                return;
            }

            _connectInFlight = true;
            try
            {
                ResetSessionState();
                _lastAuthSession = session;

                string safeUrl = MushProtocol.EscapeUnityRichText(MushAuthClient.SanitizeUrlForDisplayOrStorage(session.BaseHttpUrl));
                string safeChar = MushProtocol.EscapeUnityRichText(chosen.Name);
                string safeAcct = MushProtocol.EscapeUnityRichText(session.Account);
                Hud.SetLoginStatus($"Loading server pack cache for <b>{safeUrl}</b>...");
                _contentSync.InitializeDiskCacheForServer(session.BaseHttpUrl);

                Hud.SetLoginStatus($"Attaching WebSocket to <b>{safeChar}</b>...");
                _pendingAvatarCharacterKey = chosen.Key ?? string.Empty;
                _ownAvatarSent = false;
                _activeAvatarPreset = avatar;
                _activeAvatarProfile = TacSimAvatarProfile.LoadLocalOrDefault(avatar, chosen.Key);
                bool pickedNow = _activeAvatarProfile.Archetype != avatar || !TacSimAvatarProfile.HasLocal(chosen.Key);
                if (_activeAvatarProfile.Archetype != avatar)
                    _activeAvatarProfile.SwitchArchetype(avatar);
                Player.VisualSpawner.BuildAvatarVisual(AssetCatalog, _activeAvatarProfile);
                Hud.CharacterSheet?.AdoptServerAvatar(_activeAvatarProfile, pickedNow ? string.Empty : _activeAvatarProfile.ToWireSpec());
                Hud.CharacterSheet?.SetPilotContext(chosen.Name, "Ceres Freeport", _currentHullBadge, ActiveStage, avatar);
                await _ws.ConnectAsync(session, chosen.Key, resetResume: true);
                Hud.SetConnectionBadge(_ws.State);
                Hud.ShowLoginOverlay(false);
                Hud.AppendLogLine($"<color=#66FFAA>[CONNECTED]</color> Attached as <b>{safeChar}</b> ({safeAcct}) on {safeUrl}.");
                if (Application.isPlaying)
                    TriggerClientUpdateCheck(session.BaseHttpUrl);
            }
            catch (Exception ex)
            {
                string redacted = MushAuthClient.RedactSensitiveTokens(ex.ToString());
                Debug.LogWarning($"[TacSim WS] {redacted}");
                string safeMsg = MushProtocol.EscapeUnityRichText(MushAuthClient.RedactSensitiveTokens(ex.Message));
                Hud.SetLoginStatus($"<color=#FF8877>WebSocket connect failed: {safeMsg}</color>");
            }
            finally
            {
                _connectInFlight = false;
            }
        }

        private BugReportContextSnapshot CaptureBugReportContext()
        {
            string pilotName = _ws != null && _ws.ActiveCharacter != null && !string.IsNullOrEmpty(_ws.ActiveCharacter.Name)
                ? _ws.ActiveCharacter.Name
                : (_lastAuthSession != null ? _lastAuthSession.Account : string.Empty);
            string roomName = _lastRoomView != null && !string.IsNullOrEmpty(_lastRoomView.Name)
                ? $"{_lastRoomView.Name} ({_lastRoomView.Id})"
                : (!string.IsNullOrEmpty(_serverStationRoomEntry) ? _serverStationRoomEntry : (_serverShipCompartment ?? string.Empty));
            return new BugReportContextSnapshot
            {
                Character = pilotName,
                Room = roomName,
                Stage = ActiveStage.ToString(),
                RecentLogs = Hud != null ? Hud.GetRecentCommsLogLines(25) : new List<string>()
            };
        }

        private async void HandleBugReportSubmitted(
            MushAuthClient.BugReportPayload payload,
            Action<bool, string> onDone)
        {
            var session = _lastAuthSession;
            if (session == null || string.IsNullOrEmpty(session.Token))
            {
                onDone?.Invoke(false, "Sign in to a server session before submitting a bug report.");
                return;
            }
            try
            {
                var res = await MushAuthClient.SubmitBugReportAsync(session.BaseHttpUrl, session.Token, payload);
                string safeId = MushProtocol.EscapeUnityRichText(res.Id);
                string shotPart = res.ScreenshotBytes > 0 ? $" (+{Mathf.Max(1, res.ScreenshotBytes / 1024)} KB screenshot)" : string.Empty;
                Hud?.AppendLogLine($"<color=#66FFAA>[BUG REPORT]</color> Queued as <b>{safeId}</b>{shotPart}. Thank you!");
                onDone?.Invoke(true, $"Submitted! Queued as {res.Id}{shotPart}.");
            }
            catch (Exception ex)
            {
                string redacted = MushAuthClient.RedactSensitiveTokens(ex.Message);
                onDone?.Invoke(false, redacted);
            }
        }

        private async void TriggerClientUpdateCheck(string serverUrl)
        {
            if (string.IsNullOrWhiteSpace(serverUrl)) return;
            string normalized = MushAuthClient.NormalizeBaseUrl(serverUrl);
            var result = await TacSimClientUpdater.CheckForUpdateAsync(normalized);
            if (result == null || !result.CheckedOk)
                return;
            _latestUpdateCheck = result;
            _latestUpdateServerUrl = normalized;
            if (result.HasUpdateAvailable && Hud != null)
            {
                Hud.ShowClientUpdateAvailable(result);
                if (!Hud.IsLoginOverlayVisible)
                {
                    Hud.AppendLogLine($"<color=#66FFBB>[UPDATER]</color> {MushProtocol.EscapeUnityRichText(result.FormatSummary())} — click <b>UPDATE!</b> in the top bar.");
                }
            }
        }

        private async void HandleClientUpdateInstallRequested()
        {
            if (_updateInstallInFlight || _latestUpdateCheck?.LatestEntry == null)
                return;
            _updateInstallInFlight = true;
            try
            {
                Hud?.SetClientUpdateProgress(0.02f, "Starting client update...", inProgress: true);
                var (startedSwap, msg) = await TacSimClientUpdater.DownloadAndApplyUpdateAsync(
                    _latestUpdateCheck.LatestEntry,
                    _latestUpdateServerUrl ?? Hud?.CurrentServerUrlText ?? string.Empty,
                    (p, status) => Hud?.SetClientUpdateProgress(p, status, inProgress: true));
                Hud?.SetClientUpdateProgress(startedSwap ? 1f : 0f, msg, inProgress: startedSwap);
                if (!startedSwap && Hud != null && !Hud.IsLoginOverlayVisible)
                    Hud.AppendLogLine($"<color=#FFCC66>[UPDATER]</color> {MushProtocol.EscapeUnityRichText(msg)}");
            }
            finally
            {
                _updateInstallInFlight = false;
            }
        }

        private void HandleFatalSessionEnded(string reason)
        {
            ResetSessionState();
            string safeReason = MushProtocol.EscapeUnityRichText(MushAuthClient.RedactSensitiveTokens(reason));
            string display = string.IsNullOrWhiteSpace(safeReason)
                ? "<color=#FF8877>Session ended by mushd — please sign in again.</color>"
                : $"<color=#FF8877>{safeReason}</color>";
            if (Hud != null)
                Hud.ShowLoginOverlay(true, display);
        }

        private void DispatchNavHop(QueuedNavHop hop, float cooldownSec)
        {
            _nextMoveStepAllowedAt = Time.time + cooldownSec;
            OnCommandDispatched?.Invoke(hop.Command);
            if (_ws != null && _ws.IsConnected)
                _ws.SendLine(hop.Command);
        }

        private void Sync3DPositionWithServer()
        {
            if (Player == null || Player.PhysicsSuspended || Player.IsSeatedAtHelm || SpaceStage.IsDockingActive)
                return;
            bool wsReady = (_ws != null && _ws.IsConnected) || _simulateConnectedForTests;
            if (_awaitingInitialRoomSync || !wsReady)
                return;

            // Strictly one outbound room-bound move step in flight at a time so multi-hop corridors
            // never blast ahead or overshoot past the player's physical room before `RoomView` confirms!
            _navWalker.ExpireIfStale(Time.time);
            bool moveInFlight = _navWalker.HasInFlight(Time.time);

            if (_isAboardShip)
            {
                if (string.IsNullOrEmpty(_serverShipCompartment)) return;
                string physComp = ShipInterior.TryFindContainingCompartment(Player.transform.position, ShipInterior.ActiveCompartmentId, hysteresisM: 0.55f);
                if (string.IsNullOrEmpty(physComp) || physComp == _serverShipCompartment)
                    return;

                if (moveInFlight || Time.time < _nextMoveStepAllowedAt)
                    return;

                var path = ShipInterior.FindExitPath(_serverShipCompartment, physComp);
                var first = _navWalker.PlanAndDispatchOne(NavWalkerScope.Ship, _serverShipCompartment, path, Time.time);
                if (first.HasValue)
                    DispatchNavHop(first.Value, 0.35f);
            }
            else
            {
                if (string.IsNullOrEmpty(_serverStationRoomEntry)) return;
                string physRoom = StationWorld.TryFindContainingRoomWithHysteresis(Player.transform.position, StationWorld.ActiveRoomEntryId);
                if (string.IsNullOrEmpty(physRoom)) return;

                if (physRoom != StationWorld.ActiveRoomEntryId)
                {
                    StationWorld.HighlightActiveRoom(physRoom);
                    Hud.RefreshContextualQuickActions(physRoom, false);
                }

                if (physRoom == _serverStationRoomEntry || moveInFlight || Time.time < _nextMoveStepAllowedAt)
                    return;

                var path = StationWorld.FindExitPath(_serverStationRoomEntry, physRoom);
                var first = _navWalker.PlanAndDispatchOne(NavWalkerScope.Station, _serverStationRoomEntry, path, Time.time);
                if (first.HasValue)
                    DispatchNavHop(first.Value, 0.35f);
            }
        }

        private void FlushPendingRoomMovesBeforeAction()
        {
            bool wsReady = (_ws != null && _ws.IsConnected) || _simulateConnectedForTests;
            if (!wsReady || _awaitingInitialRoomSync || Player == null)
                return;

            _navWalker.ExpireIfStale(Time.time);

            if (_isAboardShip)
            {
                if (string.IsNullOrEmpty(_serverShipCompartment))
                    return;
                string startHint = !string.IsNullOrEmpty(_navWalker.InFlightTarget) ? _navWalker.InFlightTarget : _serverShipCompartment;
                string physComp = ShipInterior.TryFindContainingCompartment(Player.transform.position, startHint, hysteresisM: 0.1f);
                if (string.IsNullOrEmpty(physComp))
                    return;

                if (_navWalker.HasInFlight(Time.time))
                {
                    string inFlightTarget = _navWalker.InFlightTarget;
                    if (!string.IsNullOrEmpty(inFlightTarget) && physComp != inFlightTarget)
                    {
                        var tail = ShipInterior.FindExitPath(inFlightTarget, physComp);
                        _navWalker.ReplaceQueuedTailWhileInFlight(NavWalkerScope.Ship, tail, Time.time);
                    }
                    return;
                }

                if (physComp != _serverShipCompartment)
                {
                    var hops = ShipInterior.FindExitPath(_serverShipCompartment, physComp);
                    var first = _navWalker.PlanAndDispatchOne(NavWalkerScope.Ship, _serverShipCompartment, hops, Time.time);
                    if (first.HasValue)
                        DispatchNavHop(first.Value, 0.6f);
                }
            }
            else
            {
                if (string.IsNullOrEmpty(_serverStationRoomEntry))
                    return;
                string startHint = !string.IsNullOrEmpty(_navWalker.InFlightTarget) ? _navWalker.InFlightTarget : _serverStationRoomEntry;
                string physRoom = StationWorld.TryFindContainingRoomWithHysteresis(Player.transform.position, startHint, hysteresisM: 0.1f);
                if (string.IsNullOrEmpty(physRoom))
                    return;

                if (_navWalker.HasInFlight(Time.time))
                {
                    string inFlightTarget = _navWalker.InFlightTarget;
                    if (!string.IsNullOrEmpty(inFlightTarget) && physRoom != inFlightTarget)
                    {
                        var tail = StationWorld.FindExitPath(inFlightTarget, physRoom);
                        _navWalker.ReplaceQueuedTailWhileInFlight(NavWalkerScope.Station, tail, Time.time);
                    }
                    return;
                }

                if (physRoom != _serverStationRoomEntry)
                {
                    var hops = StationWorld.FindExitPath(_serverStationRoomEntry, physRoom);
                    var first = _navWalker.PlanAndDispatchOne(NavWalkerScope.Station, _serverStationRoomEntry, hops, Time.time);
                    if (first.HasValue)
                        DispatchNavHop(first.Value, 0.6f);
                }
            }
        }

        private void HandleStationPortalCrossed(ExitPortalTrigger portal, string targetRoomEntry, string commandAlias) { }
        private void HandleShipPortalCrossed(ExitPortalTrigger portal, string targetCompartment, string commandAlias) { }

        private void HandleWorldInteractable(WorldInteractable wi)
        {
            if (wi == null) return;
            switch (wi.kind)
            {
                case InteractableKind.RoomDetailPlaque:
                    if (_ws != null && _ws.IsConnected &&
                        !string.IsNullOrEmpty(wi.commandOrKey) &&
                        wi.commandOrKey.StartsWith("look ", StringComparison.OrdinalIgnoreCase) &&
                        MushProtocol.TryValidateSafeKeywordOrName(wi.commandOrKey.Substring(5), out string safePlaqueKw))
                    {
                        FlushPendingRoomMovesBeforeAction();
                        _ws.SendLine($"look {safePlaqueKw}");
                    }
                    string safePlaqueTitle = MushProtocol.EscapeUnityRichText((wi.promptTitle ?? string.Empty).ToUpperInvariant());
                    string safePlaqueBody = string.IsNullOrEmpty(wi.detailBody)
                        ? "Inspecting..."
                        : MushProtocol.EscapeUnityRichText(wi.detailBody);
                    Hud.ShowDetailModal(safePlaqueTitle, safePlaqueBody);
                    break;

                case InteractableKind.NpcActor:
                {
                    var qMarker = !string.IsNullOrEmpty(wi.actorId)
                        ? StationWorld?.GetNpcQuestMarker(wi.actorId)
                        : null;
                    bool directQuestDialog = qMarker != null &&
                        (string.Equals(qMarker.Marker, "turn_in", StringComparison.OrdinalIgnoreCase) ||
                         string.Equals(qMarker.Marker, "available", StringComparison.OrdinalIgnoreCase)) &&
                        Hud?.QuestJournal != null &&
                        Hud.QuestJournal.HasQuestForNpc(wi.actorId);
                    if (directQuestDialog)
                    {
                        Audio?.PlayUiClick();
                        Hud.QuestJournal.OpenNpcQuestDialog(wi.actorId);
                    }
                    else
                    {
                        OpenNpcConversationModal(wi);
                    }
                    break;
                }

                case InteractableKind.StationServiceDesk:
                    OpenServiceDeskModal(wi.commandOrKey);
                    break;

                case InteractableKind.AirlockBoard:
                    ExecutePlayerCommand("+ship/board");
                    break;

                case InteractableKind.AirlockDisembark:
                    {
                        string blockReason = ResolveWorldInteractableBlockReason(wi);
                        if (!string.IsNullOrEmpty(blockReason))
                        {
                            Hud?.FloatingCallouts?.ShowCallout(blockReason, new Color(1f, 0.36f, 0.28f, 1f), 1.6f);
                            break;
                        }
                        ExecutePlayerCommand("+ship/leave");
                    }
                    break;

                case InteractableKind.BridgeHelmSeat:
                    SitAtBridgeHelm();
                    break;

                case InteractableKind.SimulatorPodBoard:
                    {
                        string simBlockReason = ResolveWorldInteractableBlockReason(wi);
                        if (!string.IsNullOrEmpty(simBlockReason))
                        {
                            Hud?.FloatingCallouts?.ShowCallout(simBlockReason, new Color(1f, 0.36f, 0.28f, 1f), 1.6f);
                            break;
                        }
                        ExecutePlayerCommand("board");
                    }
                    break;

                case InteractableKind.VehicleBayRig:
                    {
                        string bayQuestBanner = string.Empty;
                        var bayActions = new List<(string, Action)>();
                        QuestSurfaceMiningStatus bayMining = default;
                        bool hasBayQuest = Hud?.QuestJournal != null &&
                                           Hud.QuestJournal.TryGetActiveSurfaceMiningStatus(out bayMining);
                        if (hasBayQuest)
                        {
                            var trackedBay = Hud.QuestJournal.GetTrackedActiveQuest();
                            int stepNo = TacSimQuestJournal.GuidedStepNumber(trackedBay?.Key);
                            int holdOre = TradeState != null ? TradeState.GetHoldCommodityQuantity(bayMining.TargetOreSlug) : -1;
                            string retPortId = null;
                            string retPortLabel = null;
                            if (bayMining.MineDone)
                            {
                                if (Hud.QuestJournal.TryGetActiveDestinationPort(out var destPort))
                                {
                                    retPortId = destPort.PortId;
                                    retPortLabel = destPort.PortLabel;
                                }
                                else
                                {
                                    retPortId = TacSimQuestJournal.InferStationPortFromRoomEntry(trackedBay?.NextRoomEntry) ?? "ceres";
                                    retPortLabel = TacSimQuestJournal.FormatPortDisplayName(retPortId);
                                }
                            }
                            bayQuestBanner = FormatVehicleBayQuestBannerMarkup(bayMining, holdOre, retPortId, retPortLabel, stepNo) + "\n\n";
                            if (bayMining.MineDone)
                            {
                                bool oreStowed = holdOre > 0 || !bayMining.RecoverRig;
                                if (oreStowed)
                                {
                                    if (trackedBay != null && trackedBay.CanFinishNow && !string.IsNullOrEmpty(trackedBay.FinishCmd))
                                    {
                                        string finishCmd = trackedBay.FinishCmd;
                                        bayActions.Add(("Turn In Now (?)", () =>
                                        {
                                            Hud.CloseDetailModal(cancelServerRequest: false);
                                            ExecutePlayerCommand(finishCmd);
                                        }));
                                    }
                                    bool bayPlanBlocked = SpaceStage != null && (SpaceStage.IsHullWrecked || SpaceStage.IsDockingActive);
                                    if (!bayPlanBlocked && !string.IsNullOrEmpty(retPortId))
                                    {
                                        string capPortId = retPortId;
                                        bayActions.Add(($"Return to {retPortLabel} (+ship/plan {capPortId})", () => ExecutePlayerCommand($"+ship/plan {capPortId}")));
                                    }
                                    bool bayAshoreBlocked = bayPlanBlocked || (TradeState != null && TradeState.HasActiveVoyage);
                                    if (!bayAshoreBlocked && trackedBay != null && (trackedBay.CanFinishNow || trackedBay.ReadyToFinish))
                                    {
                                        bayActions.Add(("Step Ashore (+ship/leave)", () =>
                                        {
                                            Hud.CloseDetailModal(cancelServerRequest: false);
                                            ExecutePlayerCommand("+ship/leave");
                                        }));
                                    }
                                    if (bayMining.RecoverRig)
                                        bayActions.Add(("Recover Rig (+tv/1 recover go)", () => ExecutePlayerCommand("+tv/1 recover go")));
                                }
                                else
                                {
                                    bayActions.Add(("Recover Rig First (+tv/1 recover go)", () => ExecutePlayerCommand("+tv/1 recover go")));
                                    bool bayPlanBlocked = SpaceStage != null && (SpaceStage.IsHullWrecked || SpaceStage.IsDockingActive);
                                    if (!bayPlanBlocked && !string.IsNullOrEmpty(retPortId))
                                    {
                                        string capPortId = retPortId;
                                        bayActions.Add(($"Return to {retPortLabel} (+ship/plan {capPortId})", () => ExecutePlayerCommand($"+ship/plan {capPortId}")));
                                    }
                                }
                            }
                            else
                            {
                                if (TryGetNextSurfaceMiningAction(bayMining, out string nextSurfLabel, out string nextSurfCmd))
                                {
                                    string capSurfCmd = nextSurfCmd;
                                    bayActions.Add((nextSurfLabel, () => ExecutePlayerCommand(capSurfCmd)));
                                }
                                if (!bayMining.ScanDone)
                                {
                                    bayActions.Add(("Buy Mining License", () => Hud.QuoteThenGo("+license/buy")));
                                    bayActions.Add(("Ground Chart", () => ExecutePlayerCommand("+chart/ground")));
                                }
                            }
                        }
                        bayActions.Add(("Launch Down Stern Ramp", () => ExecutePlayerCommand("surface:launch")));
                        if (!hasBayQuest || bayMining.ScanDone)
                            bayActions.Add(("Buy Mining License", () => Hud.QuoteThenGo("+license/buy")));
                        bayActions.Add(("Lease Surface Rig", () => Hud.QuoteThenGo("+tv/lease")));
                        bayActions.Add(("Return to Hold", () => ExecutePlayerCommand("+tv/bay out")));
                        Hud.ShowDetailModal(
                            "DRAY-P VEHICLE BAY — PROSPECTOR RIG CRADLE",
                            $"{bayQuestBanner}Launch your tracked prospecting rig down the stern ramp onto a planetary surface site (`Occator Rim`, `Rheasilvia`, `Ahuna Flank`):",
                            bayActions);
                    }
                    break;

                default:
                    {
                        string defBlockReason = ResolveWorldInteractableBlockReason(wi);
                        if (!string.IsNullOrEmpty(defBlockReason))
                        {
                            Hud?.FloatingCallouts?.ShowCallout(defBlockReason, new Color(1f, 0.36f, 0.28f, 1f), 1.6f);
                            break;
                        }
                        if (!string.IsNullOrEmpty(wi.commandOrKey))
                            ExecutePlayerCommand(wi.commandOrKey);
                    }
                    break;
            }
        }

        private void OpenNpcConversationModal(WorldInteractable wi)
        {
            Player?.TriggerEmote(CharacterEmoteKind.Wave, 1.8f);
            if (StationWorld != null)
            {
                if (!string.IsNullOrEmpty(wi.actorId))
                    StationWorld.TriggerActorEmote(wi.actorId, CharacterEmoteKind.Talk, 2.4f);
                else if (!string.IsNullOrEmpty(wi.commandOrKey))
                    StationWorld.TriggerActorEmote(wi.commandOrKey, CharacterEmoteKind.Talk, 2.4f);
            }
            bool hasValidName = MushProtocol.TryValidateSafeKeywordOrName(wi.commandOrKey, out string name);
            string displayName = hasValidName ? name : (wi.commandOrKey ?? string.Empty);
            string safeName = MushProtocol.EscapeUnityRichText(displayName);
            string roleNote = !string.IsNullOrWhiteSpace(wi.detailBody)
                ? $"<color=#88CCEE>{MushProtocol.EscapeUnityRichText(wi.detailBody)}</color>\n"
                : string.Empty;

            var topics = new List<(string, Action)>();
            string questStatusNote = string.Empty;
            if (!string.IsNullOrEmpty(wi.actorId) && Hud?.QuestJournal != null && Hud.QuestJournal.HasQuestForNpc(wi.actorId))
            {
                var qMarker = StationWorld?.GetNpcQuestMarker(wi.actorId);
                string sym = qMarker != null && !string.IsNullOrEmpty(qMarker.Symbol) ? qMarker.Symbol : "!";
                string npcIdCapture = wi.actorId;
                topics.Add(($"[{sym}] Open Quest Dialog", () =>
                {
                    Hud.CloseDetailModal(cancelServerRequest: false);
                    Hud.QuestJournal.OpenNpcQuestDialog(npcIdCapture);
                }));

                var activeForNpc = Hud.QuestJournal.FindActiveQuestForNpc(wi.actorId, displayName);
                if (activeForNpc != null)
                {
                    if (Hud.QuestJournal.IsQuestRigRecoveryRequired(activeForNpc))
                    {
                        questStatusNote = "<color=#FF7766><b>[RECOVER RIG FIRST]</b> Stow mined ore (+tv/1 recover go) before turning in.</color>\n";
                        topics.Add(("[!] Recover Rig (+tv/1 recover go)", () =>
                        {
                            Hud.CloseDetailModal(cancelServerRequest: false);
                            ExecutePlayerCommand("+tv/1 recover go");
                        }));
                    }
                    else
                    {
                        var qsb = new System.Text.StringBuilder(160);
                        bool addedQuestActionTopic = false;
                        if (Hud.QuestJournal.TryGetQuestHoldReadinessSummary(activeForNpc, out string holdSum, out bool holdOk))
                        {
                            string holdCol = holdOk ? "#55EE99" : "#FFD166";
                            qsb.Append($"<color={holdCol}><b>{MushProtocol.EscapeUnityRichText(holdSum)}</b></color>\n");
                            if (!activeForNpc.CanFinishNow &&
                                !activeForNpc.ReadyToFinish &&
                                Hud.QuestJournal.TryGetSuggestedCommand(activeForNpc, out _, out string refitCmd) &&
                                refitCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase))
                            {
                                addedQuestActionTopic = true;
                                if (!holdOk)
                                {
                                    topics.Add(("[!] Clear Hold at Exchange (+market/list)", () =>
                                    {
                                        Hud.CloseDetailModal(cancelServerRequest: false);
                                        ExecutePlayerCommand("ui:open_exchange");
                                    }));
                                }
                                else
                                {
                                    string refitCmdCapture = refitCmd;
                                    topics.Add(($"[Q] Refit Dray-P ({refitCmdCapture})", () =>
                                    {
                                        Hud.CloseDetailModal(cancelServerRequest: false);
                                        ExecutePlayerCommand(refitCmdCapture);
                                    }));
                                }
                            }
                        }
                        if (!activeForNpc.CanFinishNow &&
                            !activeForNpc.ReadyToFinish &&
                            !Hud.QuestJournal.IsQuestAtDestinationPort(activeForNpc) &&
                            Hud.QuestJournal.TryGetQuestPreflightReadinessSummary(activeForNpc, out string pfSum, out bool pfStocked))
                        {
                            string pfCol = TacSimQuestJournal.PreflightColorHex(pfSum);
                            qsb.Append($"<color={pfCol}><b>{MushProtocol.EscapeUnityRichText(pfSum)}</b></color>\n");
                            if (!pfStocked && Hud.QuestJournal.TryGetOriginPortRestockNeed(activeForNpc, out var restockNeed))
                            {
                                addedQuestActionTopic = true;
                                topics.Add(($"[!] Open Exchange (Restock {restockNeed.CommoditySlug})", () =>
                                {
                                    Hud.CloseDetailModal(cancelServerRequest: false);
                                    ExecutePlayerCommand("ui:open_exchange");
                                }));
                            }
                        }
                        if (!addedQuestActionTopic &&
                            !activeForNpc.CanFinishNow &&
                            !activeForNpc.ReadyToFinish &&
                            Hud.QuestJournal.TryGetNpcQuestQuickAction(activeForNpc, out var modalActionKind, out string modalSailId, out string modalSailLabel))
                        {
                            if (modalActionKind == TacSimQuestJournal.NpcQuestQuickActionKind.CoopEnroll)
                            {
                                topics.Add(("[Q] Open Co-op Desk (+coop)", () =>
                                {
                                    Hud.CloseDetailModal(cancelServerRequest: false);
                                    ExecutePlayerCommand("ui:open_coop_enrol");
                                }));
                            }
                            else if (modalActionKind == TacSimQuestJournal.NpcQuestQuickActionKind.ExchangeBuy)
                            {
                                topics.Add(("[!] Open Exchange (+market/list)", () =>
                                {
                                    Hud.CloseDetailModal(cancelServerRequest: false);
                                    ExecutePlayerCommand("ui:open_exchange");
                                }));
                            }
                            else if (modalActionKind == TacSimQuestJournal.NpcQuestQuickActionKind.DestSell)
                            {
                                topics.Add(("[Q] Sell at Exchange (+market/list)", () =>
                                {
                                    Hud.CloseDetailModal(cancelServerRequest: false);
                                    ExecutePlayerCommand("ui:open_exchange");
                                }));
                            }
                            else if (modalActionKind == TacSimQuestJournal.NpcQuestQuickActionKind.SailPlan)
                            {
                                string sailPortCap = modalSailId;
                                topics.Add(($"[Q] Sailing Plan → {modalSailLabel} (+ship/plan {sailPortCap})", () =>
                                {
                                    Hud.CloseDetailModal(cancelServerRequest: false);
                                    if (TradeState != null) TradeState.SelectedDestinationPort = sailPortCap;
                                    ExecutePlayerCommand("ui:open_sailing");
                                }));
                            }
                        }
                        questStatusNote = qsb.ToString();
                    }
                }
            }
            if (hasValidName)
            {
                // Direct 1-click vendor shop integration: interacting with a merchant NPC offers
                // immediate 1-click buy buttons for their key/quest goods plus a direct shop shortcut
                // so players never have to hunt for a separate console or type +market/accept.
                if (TryResolveVendorShopInfo(displayName, out string vendorShopTitle, out string[] vendorGoods))
                {
                    if (_ws != null && _ws.IsConnected && _ws.HasAdvertisedPanel("port.trade") &&
                        (TradeState == null || TradeState.Listings.Count == 0))
                    {
                        _ws.SendPanelSubscribe("port.trade");
                    }

                    bool questWantsSellHere = false;
                    int suggestedShopQty = 0;
                    string questGoodSlug = string.Empty;
                    if (Hud?.QuestJournal != null && TradeState != null &&
                        Hud.QuestJournal.TryResolveContextualTradeNeed(TradeState, out var vqNeed, out _))
                    {
                        questGoodSlug = vqNeed.CommoditySlug ?? string.Empty;
                        questWantsSellHere = vqNeed.WantsSell && !vqNeed.WantsBuy;
                        if (vqNeed.WantsBuy && vqNeed.TargetQuantity > 0)
                        {
                            int held = TradeState.GetHoldCommodityQuantity(questGoodSlug);
                            suggestedShopQty = Mathf.Max(1, vqNeed.TargetQuantity - held);
                        }
                    }

                    // Surface up to 2 direct 1-click SELL buttons when the pilot holds cargo a local Bid buys
                    // (prioritizing active quest delivery cargo so turning up at Stickney/Ceres is 1-click!).
                    if (TradeState != null && TradeState.Listings.Count > 0)
                    {
                        int addedDirectSells = 0;
                        var shownSellGoods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        var sellCandidates = new List<string>(4);
                        if (!string.IsNullOrEmpty(questGoodSlug) && questWantsSellHere)
                            sellCandidates.Add(questGoodSlug);
                        if (TradeState.CargoLots != null)
                        {
                            for (int c = 0; c < TradeState.CargoLots.Count; c++)
                            {
                                var lot = TradeState.CargoLots[c];
                                if (lot == null || lot.Quantity <= 0 || string.IsNullOrEmpty(lot.GoodId)) continue;
                                string lotSlug = lot.GoodId.Trim().ToLowerInvariant();
                                if (lotSlug.Contains(":")) lotSlug = lotSlug.Substring(lotSlug.LastIndexOf(':') + 1);
                                if (!string.IsNullOrEmpty(lotSlug) && !sellCandidates.Contains(lotSlug))
                                    sellCandidates.Add(lotSlug);
                            }
                        }
                        for (int s = 0; s < sellCandidates.Count && addedDirectSells < 2; s++)
                        {
                            string slug = sellCandidates[s];
                            if (shownSellGoods.Contains(slug)) continue;
                            int heldQty = TradeState.GetHoldCommodityQuantity(slug);
                            if (heldQty <= 0) continue;
                            MarketListingRow bidRow = FindBestVendorBidListing(TradeState.Listings, slug);
                            if (bidRow == null || bidRow.Quantity <= 0) continue;
                            shownSellGoods.Add(slug);

                            int sellQty = Mathf.Min(heldQty, bidRow.Quantity);
                            if (sellQty <= 0) continue;
                            long unitMinor = bidRow.UnitPriceMinor > 0
                                ? bidRow.UnitPriceMinor
                                : (long)Math.Round(bidRow.UnitPriceMajor * 100m);
                            string totalRevTxt = unitMinor > 0
                                ? $"+{(unitMinor * (long)sellQty / 100.0):0.00}cr"
                                : bidRow.UnitPriceText;
                            string itemLbl = (bidRow.ItemName ?? slug).ToUpperInvariant();
                            bool isQuestSell = !string.IsNullOrEmpty(questGoodSlug) &&
                                               questWantsSellHere &&
                                               string.Equals(slug, questGoodSlug, StringComparison.OrdinalIgnoreCase);
                            string tag = isQuestSell ? "[QUEST SELL] " : "[SELL] ";
                            var capturedBid = bidRow;
                            int capturedSellQty = sellQty;
                            topics.Add(($"{tag}{capturedSellQty} {itemLbl} ({totalRevTxt})", () =>
                            {
                                HandleMarketSellRequested(capturedBid, capturedSellQty, sellAll: false);
                            }));
                            addedDirectSells++;
                        }
                    }

                    // Surface up to 2 direct 1-click BUY buttons right inside the vendor modal when live asks are known.
                    if (TradeState != null && TradeState.Listings.Count > 0 && !questWantsSellHere)
                    {
                        int addedDirectBuys = 0;
                        var shownGoods = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                        // Prioritize active quest commodity if sold by this vendor/room, then the vendor's featured goods.
                        var candidateGoods = new List<string>(4);
                        if (!string.IsNullOrEmpty(questGoodSlug))
                            candidateGoods.Add(questGoodSlug);
                        for (int g = 0; g < vendorGoods.Length; g++)
                        {
                            if (!candidateGoods.Contains(vendorGoods[g]))
                                candidateGoods.Add(vendorGoods[g]);
                        }
                        // Wave 175: Resolve live sky.chart route fuel/stores needs once so both quest fuel/stores
                        // top-ups AND fuel-safe commercial cargo buys protect the pilot's corridor burn!
                        int routeNeedFuelT = 0;
                        int routeNeedStoresD = 0;
                        if (Hud?.SolarMap?.CurrentFrame != null)
                        {
                            string targetPort = !string.IsNullOrEmpty(TradeState.SelectedDestinationPort)
                                ? TradeState.SelectedDestinationPort
                                : "stickney";
                            if (Hud.QuestJournal != null &&
                                Hud.QuestJournal.TryGetActiveDestinationPort(out var qDestForVendor) &&
                                !string.IsNullOrEmpty(qDestForVendor.PortId))
                            {
                                targetPort = qDestForVendor.PortId;
                            }
                            var rChart = Hud.SolarMap.CurrentFrame.FindRouteForBodyOrPort(targetPort);
                            var rPass = rChart?.Loaded ?? rChart?.Empty;
                            if (rPass != null)
                            {
                                if (rPass.BurnTonnes > 0)
                                    routeNeedFuelT = Mathf.CeilToInt((float)rPass.BurnTonnes);
                                if (rPass.CrewDays > 0)
                                    routeNeedStoresD = Mathf.CeilToInt((float)rPass.CrewDays);
                            }
                        }
                        long vendorFuelReserveMinor = TradeState.EstimateRouteSupplyReserveMinor(routeNeedFuelT, routeNeedStoresD);

                        for (int g = 0; g < candidateGoods.Count && addedDirectBuys < 2; g++)
                        {
                            string slug = candidateGoods[g];
                            if (shownGoods.Contains(slug)) continue;
                            MarketListingRow askRow = FindBestVendorAskListing(TradeState.Listings, slug, displayName);
                            if (askRow == null || askRow.Quantity <= 0) continue;
                            shownGoods.Add(slug);

                            bool isQuestGood = !string.IsNullOrEmpty(questGoodSlug) &&
                                               string.Equals(slug, questGoodSlug, StringComparison.OrdinalIgnoreCase);
                            bool isPropellant = string.Equals(slug, "propellant", StringComparison.OrdinalIgnoreCase);
                            bool isProvisions = string.Equals(slug, "provisions", StringComparison.OrdinalIgnoreCase);
                            int baseTarget = isQuestGood && suggestedShopQty > 0
                                ? suggestedShopQty
                                : DefaultQuickBuyQtyForGood(slug);
                            bool routeBoosted = false;
                            if (isPropellant && routeNeedFuelT > 0)
                            {
                                if (isQuestGood && suggestedShopQty > 0)
                                {
                                    int haveFuel = Mathf.Max(0, TradeState.TankTonnes);
                                    int targetTotal = Mathf.Max(suggestedShopQty, routeNeedFuelT);
                                    if (routeNeedFuelT > suggestedShopQty)
                                        routeBoosted = true;
                                    baseTarget = Mathf.Max(1, targetTotal - haveFuel);
                                }
                                else
                                {
                                    baseTarget = Mathf.Max(baseTarget, routeNeedFuelT);
                                }
                            }
                            else if (isProvisions && routeNeedStoresD > 0)
                            {
                                if (isQuestGood && suggestedShopQty > 0)
                                {
                                    int haveStores = Mathf.Max(0, TradeState.StoresCrewDays);
                                    int targetTotal = Mathf.Max(suggestedShopQty, routeNeedStoresD);
                                    if (routeNeedStoresD > suggestedShopQty)
                                        routeBoosted = true;
                                    baseTarget = Mathf.Max(1, targetTotal - haveStores);
                                }
                                else
                                {
                                    baseTarget = Mathf.Max(baseTarget, routeNeedStoresD);
                                }
                            }

                            int buyQty = TradeState.ComputeFuelSafeVendorQuickBuyQty(
                                askRow,
                                slug,
                                baseTarget,
                                isQuestGood && suggestedShopQty > 0,
                                vendorFuelReserveMinor,
                                out bool isTopUp,
                                out bool capacityFull,
                                out bool fuelReserveApplied);
                            if (buyQty <= 0 || capacityFull) continue;

                            long unitMinor = askRow.UnitPriceMinor > 0
                                ? askRow.UnitPriceMinor
                                : (long)Math.Round(askRow.UnitPriceMajor * 100m);
                            string totalCostTxt = unitMinor > 0
                                ? $"{(unitMinor * (long)buyQty / 100.0):0.00}cr"
                                : askRow.UnitPriceText;
                            string itemLbl = (askRow.ItemName ?? slug).ToUpperInvariant();
                            string tag = routeBoosted
                                ? "[QUEST + ROUTE] "
                                : (isQuestGood ? "[QUEST BUY] " : (isTopUp ? "[TOP UP] +" : "[BUY] "));
                            string reserveTag = fuelReserveApplied ? " · fuel reserved" : string.Empty;
                            var capturedAsk = askRow;
                            int capturedBuyQty = buyQty;
                            topics.Add(($"{tag}{capturedBuyQty} {itemLbl}{reserveTag} ({totalCostTxt})", () =>
                            {
                                HandleMarketBuyRequested(capturedAsk, capturedBuyQty, maxFit: false);
                            }));
                            addedDirectBuys++;
                        }
                    }

                    string capturedShopTitle = vendorShopTitle;
                    var defaultShopFilter = questWantsSellHere
                        ? TacSimHudController.ExchangeListingFilter.SellBids
                        : TacSimHudController.ExchangeListingFilter.BuyAsks;
                    int capturedSuggestedQty = suggestedShopQty;
                    topics.Add(($"[SHOP] Buy & Sell — {capturedShopTitle}", () =>
                    {
                        OpenVendorShop(capturedShopTitle, defaultShopFilter, capturedSuggestedQty);
                    }));
                }

                if (name.IndexOf("Ilse", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    bool hasShipHull = TradeState != null && !string.IsNullOrEmpty(TradeState.ShipHullId);
                    bool alreadyHasCoopAction = topics.Exists(t =>
                        !string.IsNullOrEmpty(t.Item1) &&
                        t.Item1.IndexOf("Co-op", StringComparison.OrdinalIgnoreCase) >= 0);
                    if (!hasShipHull && !alreadyHasCoopAction)
                    {
                        topics.Insert(0, ("[CHARTER DRAY SHIP] Enroll Co-op Dray", () =>
                        {
                            Hud.CloseDetailModal(cancelServerRequest: false);
                            ExecutePlayerCommand("ui:open_coop_enrol");
                        }));
                    }
                    topics.Add(("How do I enrol a Dray?", () => ExecutePlayerCommand($"say {name}, how do I enrol for a Co-op Dray?")));
                    topics.Add(("Explain the lay & buyout", () => ExecutePlayerCommand($"say {name}, how do the lay and buyout work?")));
                    topics.Add(("Check my statement", () => ExecutePlayerCommand($"say {name}, can you check where my Co-op statement stands?")));
                }
                else if (name.IndexOf("Qureshi", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    bool hasPreMineQuest = Hud?.QuestJournal != null &&
                        Hud.QuestJournal.TryGetActiveSurfaceMiningStatus(out var qMining) &&
                        !qMining.MineDone;
                    if (ShouldShowRosalindProspectorPrep(name, hasPreMineQuest, ShipInterior?.LoadedUnitId))
                    {
                        topics.Add(("[PROSPECTING] Buy Mining License", () => Hud.QuoteThenGo("+license/buy")));
                        topics.Add(("[PROSPECTING] Lease Surface Rig", () => Hud.QuoteThenGo("+tv/lease")));
                        topics.Add(("[PROSPECTING] Ground Chart", () => ExecutePlayerCommand("+chart/ground")));
                    }
                    topics.Add(("Ask about volatiles & fuel", () => ExecutePlayerCommand($"say {name}, what are Occator's volatiles and reaction mass lines looking like?")));
                    topics.Add(("Ask about survey work", () => ExecutePlayerCommand($"say {name}, what survey commissions is Occator running?")));
                }
                else if (name.IndexOf("Margit", StringComparison.OrdinalIgnoreCase) >= 0 || name.IndexOf("Søndergaard", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    topics.Add(("Ask about concentrate & alloy", () => ExecutePlayerCommand($"say {name}, how are the concentrate ask and Freeport Works alloy bid looking?")));
                    topics.Add(("Which claims consign here?", () => ExecutePlayerCommand($"say {name}, which Belt claims consigned the concentrate on the board?")));
                }
                else if (name.IndexOf("Dov", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    topics.Add(("Ask about provisions cases", () => ExecutePlayerCommand($"say {name}, how many cases of provisions do I need for Stickney?")));
                    topics.Add(("Ask about bunkering schedule", () => ExecutePlayerCommand($"say {name}, how do I put reaction mass on my loading schedule?")));
                }
                else if (name.IndexOf("Halvorsen", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    topics.Add(("Ask about Clearing & +credit", () => ExecutePlayerCommand($"say {name}, how does Ceres Clearing handle pilot accounts?")));
                    topics.Add(("What is dry money?", () => ExecutePlayerCommand($"say {name}, what do people mean by dry money versus wet money?")));
                }
                else if (name.IndexOf("Mbatha", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    topics.Add(("Ask about hull valuation", () => ExecutePlayerCommand($"say {name}, how does Tycho Mutual value a Dray on the board?")));
                    topics.Add(("Ask about Re-float Program", () => ExecutePlayerCommand($"say {name}, how does the Re-float Program work?")));
                }
                else if (name.IndexOf("Petrossian", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    topics.Add(("Ask about bunks & crew calls", () => ExecutePlayerCommand($"say {name}, any bunks open or runs on the job board tonight?")));
                    topics.Add(("Who's in port?", () => ExecutePlayerCommand($"say {name}, who got back to port last?")));
                }
                else
                {
                    topics.Add(("Ask about First Captain hulls", () => ExecutePlayerCommand($"say {name}, how do I charter a Co-op Dray?")));
                    topics.Add(("Ask about Stickney & Kirkwood lane", () => ExecutePlayerCommand($"say {name}, how is the lane to Stickney looking?")));
                }
            }

            Hud.ShowDetailModal(
                safeName.ToUpperInvariant(),
                $"{roleNote}{questStatusNote}Speak directly with <b>{safeName}</b>. Type a question below or choose a quick topic:",
                topics,
                npcName: hasValidName ? name : null);
        }

        private static int _hullNameRollCounter;

        private static string SuggestUniqueHullName()
        {
            string[] prefixes = { "Drift", "Quiet", "Cinder", "Pale", "Copper", "Vesta", "Tether", "Iron" };
            string[] nouns = { "Lantern", "Kestrel", "Barge", "Moth", "Spindle", "Compass", "Anchor", "Cairn" };
            int step = System.Threading.Interlocked.Increment(ref _hullNameRollCounter);
            int seed = ((Environment.TickCount & 0x7FFFF) + step * 137) & int.MaxValue;
            return $"{prefixes[seed % prefixes.Length]} {nouns[(seed / 13) % nouns.Length]} {(seed % 89) + 10}";
        }

        private bool IsStep6RigRecoveryRequired()
        {
            return Hud?.QuestJournal != null &&
                   TradeState != null &&
                   !string.IsNullOrEmpty(TradeState.ShipHullId) &&
                   Hud.QuestJournal.TryGetActiveSurfaceMiningStatus(out var mining) &&
                   mining.RecoverRig &&
                   TradeState.GetHoldCommodityQuantity(mining.TargetOreSlug) == 0;
        }

        public static bool ShouldShowRosalindProspectorPrep(
            string npcName,
            bool hasActivePreMineQuest,
            string loadedShipUnitId)
        {
            if (string.IsNullOrEmpty(npcName)) return false;
            bool isRosalind = npcName.IndexOf("Qureshi", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              npcName.IndexOf("Rosalind", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!isRosalind) return false;
            if (hasActivePreMineQuest) return true;
            return !string.IsNullOrEmpty(loadedShipUnitId) &&
                   loadedShipUnitId.IndexOf("dray_p", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        public static bool TryGetNextSurfaceMiningAction(
            QuestSurfaceMiningStatus mining,
            out string label,
            out string command)
        {
            if (!mining.ScanDone)
            {
                label = "[Q] Scan Site (+tv/1 scan go)";
                command = "+tv/1 scan go";
                return true;
            }
            if (!mining.SoundDone)
            {
                label = "[Q] Sound Pocket (+tv/1 sound go)";
                command = "+tv/1 sound go";
                return true;
            }
            if (!mining.MineDone)
            {
                string oreName = string.IsNullOrWhiteSpace(mining.TargetOreSlug)
                    ? "Ore"
                    : mining.TargetOreSlug.Replace('_', ' ');
                label = $"[Q] Mine {oreName} (+tv/1 mine go)";
                command = "+tv/1 mine go";
                return true;
            }
            label = "[Q] Recover Rig (+tv/1 recover go)";
            command = "+tv/1 recover go";
            return true;
        }

        public static string FormatVehicleBayQuestBannerMarkup(
            QuestSurfaceMiningStatus mining,
            int holdOreQty = -1,
            string returnPortId = null,
            string returnPortLabel = null,
            int guidedStep = 0)
        {
            string scanMark = mining.ScanDone ? "<color=#55EE99>[✓]</color>" : "<color=#99BBCC>[ ]</color>";
            string soundMark = mining.SoundDone ? "<color=#55EE99>[✓]</color>" : "<color=#99BBCC>[ ]</color>";
            string mineMark = mining.MineDone ? "<color=#55EE99>[✓]</color>" : "<color=#99BBCC>[ ]</color>";
            string stepTag = guidedStep > 0 ? $" [Step {guidedStep}/7]" : string.Empty;
            bool needsRigRecovery = mining.RecoverRig && holdOreQty == 0;
            bool oreHoldReady = mining.MineDone && holdOreQty > 0;
            string headerTag;
            if (oreHoldReady)
                headerTag = $"<color=#55EE99><b>[ORE HOLD READY]{stepTag} {MushProtocol.EscapeUnityRichText(mining.QuestTitle)}</b></color>";
            else if (needsRigRecovery)
                headerTag = $"<color=#FF7766><b>[RECOVER RIG FIRST]{stepTag} {MushProtocol.EscapeUnityRichText(mining.QuestTitle)}</b></color>";
            else
                headerTag = $"<color=#FFDD44><b>[QUEST]{stepTag} {MushProtocol.EscapeUnityRichText(mining.QuestTitle)}</b></color>";

            string oreName = (mining.TargetOreSlug ?? string.Empty).Replace('_', ' ');
            string holdColor = needsRigRecovery ? "#FF9988" : (oreHoldReady ? "#66FFAA" : "#FFEE88");
            string holdLine = holdOreQty >= 0
                ? $"\n<color={holdColor}>Hold: {holdOreQty}t {MushProtocol.EscapeUnityRichText(oreName)}</color>"
                : string.Empty;
            string returnLine = mining.MineDone && holdOreQty != 0 && !string.IsNullOrEmpty(returnPortId)
                ? $"\n<color=#66FFAA><b>Return:</b> {MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(returnPortLabel) ? returnPortId : returnPortLabel)} (+ship/plan {MushProtocol.EscapeUnityRichText(returnPortId)})</color>"
                : string.Empty;
            return $"{headerTag}\n" +
                   $"{scanMark} Scan Site   {soundMark} Sound Pocket   {mineMark} Mine {MushProtocol.EscapeUnityRichText(mining.TargetOreSlug)}" +
                   $"{holdLine}{returnLine}\n" +
                   $"<color=#77DDFF>{MushProtocol.EscapeUnityRichText(mining.FormatPrepHintLine())}</color>";
        }

        public static string FormatRefitHoldCheckMarkup(QuestRefitHoldReadiness refit)
        {
            if (refit.Ready)
            {
                return $"<color=#55EE99><b>[READY TO REFIT]</b> Cargo: 0t [OK]  |  Stores: {refit.ProvisionsDays}d OK  |  Tank: {refit.PropellantTonnes}t OK</color>";
            }
            string cargoStatus = refit.CargoEmpty ? "0t [OK]" : $"{refit.CargoTonnes}t [CLEAR]";
            return $"<color=#FFCC44><b>[CLEAR HOLD FIRST]</b> Cargo: {cargoStatus}  |  Stores: {refit.ProvisionsDays}d OK  |  Tank: {refit.PropellantTonnes}t OK</color>";
        }

        public static string FormatCoopReadyTurnInBannerMarkup(MushActiveQuest active, bool needsRigRecovery = false)
        {
            if (active == null || (!active.CanFinishNow && !active.ReadyToFinish))
                return string.Empty;
            int step = TacSimQuestJournal.GuidedStepNumber(active.Key);
            string stepTag = step > 0 ? $" [Step {step}/7]" : string.Empty;
            string safeTitle = MushProtocol.EscapeUnityRichText(active.Title);
            if (needsRigRecovery)
            {
                return $"<color=#FF7766><b>[RECOVER RIG FIRST]{stepTag} {safeTitle}</b></color> — Stow mined ore (+tv/1 recover go) before turning in\n\n";
            }
            string safeNpc = MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(active.TurnInName) ? "quest contact" : active.TurnInName);
            if (active.CanFinishNow && !string.IsNullOrEmpty(active.FinishCmd))
            {
                return $"<color=#55EE99><b>[QUEST READY]{stepTag} {safeTitle}</b></color> — Ready to turn in to <b>{safeNpc}</b> here\n\n";
            }
            string roomPart = string.IsNullOrEmpty(active.NextRoomName)
                ? string.Empty
                : $" ({MushProtocol.EscapeUnityRichText(active.NextRoomName)})";
            return $"<color=#FFDD44><b>[QUEST READY]{stepTag} {safeTitle}</b></color> — Return to <b>{safeNpc}</b>{roomPart}\n\n";
        }

        private void ShowCoopEnrolPrompt()
        {
            string suggested = SuggestUniqueHullName();
            string questBanner = string.Empty;
            var actions = new List<(string, Action)>();
            bool questWantsEnroll = false;
            if (Hud?.QuestJournal != null &&
                Hud.QuestJournal.TryGetActiveCoopAction(out string qTitle, out string qLbl, out string qCmd))
            {
                questWantsEnroll = !string.IsNullOrEmpty(qCmd) && qCmd.StartsWith("+coop/enroll", StringComparison.OrdinalIgnoreCase);
                questBanner = $"<color=#FFDD44><b>[QUEST] {MushProtocol.EscapeUnityRichText(qLbl.ToUpperInvariant())} — {MushProtocol.EscapeUnityRichText(qTitle)}</b></color>\n";
                if (Hud.QuestJournal.TryGetRefitHoldReadiness(TradeState, out var refitReadiness))
                {
                    questBanner += FormatRefitHoldCheckMarkup(refitReadiness) + "\n";
                }
                questBanner += "\n";
            }
            else if (Hud?.QuestJournal != null)
            {
                var readyActive = Hud.QuestJournal.GetTrackedActiveQuest();
                if (readyActive != null && (readyActive.CanFinishNow || readyActive.ReadyToFinish))
                {
                    bool needsRigRecovery =
                        Hud.QuestJournal.TryGetQuestHoldReadinessSummary(readyActive, out string holdSum, out _) &&
                        holdSum.StartsWith("[RECOVER RIG FIRST]", StringComparison.Ordinal);
                    questBanner = FormatCoopReadyTurnInBannerMarkup(readyActive, needsRigRecovery);
                    if (needsRigRecovery)
                    {
                        actions.Add(("Recover Rig (+tv/1 recover go)", () => ExecutePlayerCommand("+tv/1 recover go")));
                    }
                    else if (readyActive.CanFinishNow && !string.IsNullOrEmpty(readyActive.FinishCmd))
                    {
                        string finishCmd = readyActive.FinishCmd;
                        actions.Add(("Turn In Quest (?)", () => ExecutePlayerCommand(finishCmd)));
                    }
                    else
                    {
                        string destLabel = string.IsNullOrEmpty(readyActive.NextRoomName) ? "Objective" : readyActive.NextRoomName;
                        actions.Add(($"Wayfinder -> {destLabel}", () => Hud.QuestJournal.TriggerTrackerWayfinder()));
                    }
                }
            }

            bool hasCharterHull = TradeState != null && !string.IsNullOrEmpty(TradeState.ShipHullId);
            string charterBlock;
            if (hasCharterHull && !questWantsEnroll)
            {
                string hullLabel = !string.IsNullOrWhiteSpace(TradeState.ShipHullName)
                    ? TradeState.ShipHullName
                    : $"Hull {TradeState.ShipHullId}";
                string safeHull = MushProtocol.EscapeUnityRichText(hullLabel);
                charterBlock =
                    $"<color=#66EEAA><b>Active Charter: {safeHull}</b></color> · Fuel {TradeState.TankTonnes}/{TradeState.TankLimitTonnes}t · Stores {TradeState.StoresCrewDays}d · Hold {TradeState.HoldMassTonnes}/{TradeState.HoldMassLimitTonnes}t\n\n";
                actions.Add(("Open Exchange (Fuel & Cargo)", () => ExecutePlayerCommand("ui:open_exchange")));
                if (string.IsNullOrEmpty(TradeState.AboardDockedPortHint))
                {
                    actions.Add(("Board Ship (+ship/board)", () =>
                    {
                        Hud.CloseDetailModal(cancelServerRequest: false);
                        ExecutePlayerCommand("+ship/board");
                    }));
                }
                else
                {
                    actions.Add(("Sailing Plan", () => ExecutePlayerCommand("ui:open_sailing")));
                }
            }
            else
            {
                charterBlock =
                    "<color=#77DDFF><b>Starter Dray Bulk Hauler</b></color> · 100t cargo hold · 80t propellant tank · 1.0g torch drive (~4h Ceres ↔ Stickney)\n" +
                    "<color=#AADDFF>0 cr upfront · Co-op takes its lay from settled cargo sales until buyout.</color>\n\n";
                actions.Add(("Roll Name", () => Hud.SetModalInputValue(SuggestUniqueHullName())));
            }

            actions.Add(("Read Terms (+coop)", () => ExecutePlayerCommand("+coop")));
            actions.Add(("Enroll Charter Hull", () =>
            {
                string chosenName = Hud.GetModalInputValue();
                if (string.IsNullOrWhiteSpace(chosenName))
                    chosenName = suggested;
                ExecutePlayerCommand($"+coop/enroll {chosenName}");
            }));
            actions.Add(("Refit Dray-P (+coop/refit prospector)", () => ExecutePlayerCommand("+coop/refit prospector")));
            actions.Add(("Account Statement", () => ExecutePlayerCommand("+coop/statement")));
            Hud.ShowDetailModal(
                "CO-OP FIRST CAPTAIN DESK",
                $"{questBanner}{charterBlock}The Co-op stakes the Dray hull and your first hold; it takes its lay from settled sales until buyout.\n\nEnter your hull's registry name below (must be unique on the server) and click <b>Enroll Charter Hull</b>:",
                actions,
                commandPrefix: "+coop/enroll",
                defaultInputValue: suggested);
        }

        private void OpenServiceDeskModal(string deskKey)
        {
            Audio?.PlayUiClick();
            Player?.TriggerEmote(CharacterEmoteKind.Interact, 1.5f);
            switch (deskKey)
            {
                case "desk:coop":
                    ShowCoopEnrolPrompt();
                    break;

                case "desk:exchange":
                    OpenVisualTradeTerminal("FREEPORT COMMODITY EXCHANGE", openSailingTab: false);
                    break;

                case "desk:chandlery":
                    OpenVisualTradeTerminal("CO-OP CHANDLERY & OCCATOR BUNKERING", openSailingTab: false);
                    break;

                case "desk:dockmaster":
                    OpenVisualTradeTerminal("DOCKMASTER — SAILING PLANS & CLEARANCES", openSailingTab: true);
                    break;

                case "desk:refit":
                    {
                        string refitQuestBanner = string.Empty;
                        if (Hud?.QuestJournal != null &&
                            Hud.QuestJournal.TryGetActiveCoopAction(out string rqTitle, out string rqLbl, out string rqCmd) &&
                            rqCmd.StartsWith("+coop/refit", StringComparison.OrdinalIgnoreCase))
                        {
                            refitQuestBanner = $"<color=#FFDD44><b>[QUEST] {MushProtocol.EscapeUnityRichText(rqLbl.ToUpperInvariant())} — {MushProtocol.EscapeUnityRichText(rqTitle)}</b></color>\n";
                            if (Hud.QuestJournal.TryGetRefitHoldReadiness(TradeState, out var refitReadiness))
                            {
                                refitQuestBanner += FormatRefitHoldCheckMarkup(refitReadiness) + "\n";
                            }
                            refitQuestBanner += "\n";
                        }
                        Hud.ShowDetailModal(
                            "STICKNEY YARD REFIT & SERVICE DESK",
                            $"{refitQuestBanner}Refit a chartered Dray into a <b>Dray-P Prospector</b> (adds 2-rig stern Vehicle Bay + 86 t ore hold), inspect Stickney yard works, or review rig status (Occator terrain rigs are leased at Ceres Freeport Exchange):",
                            new List<(string, Action)>
                            {
                                ("Refit Dray-P (+coop/refit prospector)", () => ExecutePlayerCommand("+coop/refit prospector")),
                                ("Inspect Works (+works)", () => ExecutePlayerCommand("+works")),
                                ("Rig Status (+tv)", () => ExecutePlayerCommand("+tv")),
                                ("Check Ship Status (+ship)", () => ExecutePlayerCommand("+ship"))
                            });
                    }
                    break;

                case "desk:sim_lobby":
                    if (ArenaStage != null) ArenaStage.IsShipSimBay = false;
                    RequestPortTradeRefresh();
                    Hud.Overlays?.ShowArenaLobbyModal(true);
                    break;

                case "desk:ship_sim":
                    OpenOnboardShipSimModal();
                    break;

                case "desk:ship_hold":
                    OpenShipHoldManifestModal();
                    break;

                case "desk:ship_log":
                    OpenCrewShipLogModal();
                    break;

                default:
                    ExecutePlayerCommand(deskKey);
                    break;
            }
        }

        private void OpenShipHoldManifestModal()
        {
            string hullName = TradeState != null && !string.IsNullOrEmpty(TradeState.ShipHullName)
                ? TradeState.ShipHullName
                : "Active Vessel";
            string safeHull = MushProtocol.EscapeUnityRichText(hullName);
            var sb = new System.Text.StringBuilder(320);
            sb.Append($"<color=#77EECC><b>{safeHull.ToUpperInvariant()} — CARGO HOLD MANIFEST</b></color>\n");
            if (TradeState != null)
            {
                sb.Append($"Cargo Mass: <b>{TradeState.HoldMassTonnes} / {TradeState.HoldMassLimitTonnes} t</b>  ·  ");
                sb.Append($"Volume: <b>{TradeState.HoldVolumeM3:F1} / {TradeState.HoldVolumeLimitM3:F0} m³</b>\n");
                sb.Append($"Reaction Tank: <b>{TradeState.TankTonnes} / {TradeState.TankLimitTonnes} t</b>  ·  ");
                sb.Append($"Crew Stores: <b>{TradeState.StoresCrewDays} / {TradeState.StoresLimitCrewDays} crew-days</b>\n");
                if (TradeState.CargoLots != null && TradeState.CargoLots.Count > 0)
                {
                    sb.Append("\n<b>Stowed Cargo Lots:</b>");
                    for (int i = 0; i < TradeState.CargoLots.Count && i < 8; i++)
                    {
                        var lot = TradeState.CargoLots[i];
                        string lotLabel = MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(lot.Label) ? lot.GoodId : lot.Label);
                        sb.Append($"\n  • {lotLabel}: <b>{lot.Quantity}</b>");
                    }
                }
                else
                {
                    sb.Append("\n<color=#88AABB>Cargo hold is currently empty.</color>");
                }
            }
            var actions = new List<(string, Action)>
            {
                ("Audit Hold (+ship/hold)", () => ExecutePlayerCommand("+ship/hold")),
                ("Ship Status (+ship)", () => ExecutePlayerCommand("+ship")),
                ("Walk to Engineering Sim Bay", () =>
                {
                    Hud?.CloseDetailModal(cancelServerRequest: false);
                    ExecutePlayerCommand("ui:goto_engineering");
                }),
                ("Walk to Bridge", () =>
                {
                    Hud?.CloseDetailModal(cancelServerRequest: false);
                    PlotShipWayfinderRoute("bridge", autoWalk: true);
                })
            };
            Hud?.ShowDetailModal("CARGO HOLD MANIFEST CONSOLE", sb.ToString(), actions);
        }

        private void OpenCrewShipLogModal()
        {
            string hullName = TradeState != null && !string.IsNullOrEmpty(TradeState.ShipHullName)
                ? TradeState.ShipHullName
                : "Active Vessel";
            string safeHull = MushProtocol.EscapeUnityRichText(hullName);
            var sb = new System.Text.StringBuilder(380);
            sb.Append($"<color=#77EECC><b>{safeHull.ToUpperInvariant()} — CREW QUARTERS LOG &amp; TOURNAMENT JOURNAL</b></color>\n");
            if (TradeState != null && TradeState.HasActiveVoyage)
            {
                string dest = MushProtocol.EscapeUnityRichText(TradeState.VoyageDestination ?? "Destination");
                sb.Append($"Voyage Under Way: <b>→ {dest}</b> ({Mathf.RoundToInt(TradeState.GetVoyageProgress01() * 100f)}% · {MushProtocol.EscapeUnityRichText(TradeState.FormatCompactVoyageEta())})\n");
            }
            else if (TradeState != null && !string.IsNullOrEmpty(TradeState.ShipDockedPort))
            {
                string port = MushProtocol.EscapeUnityRichText(TacSimTradeAndShipState.FormatArrivalPortDisplayName(TradeState.ShipDockedPort));
                sb.Append($"Status: <b>Docked at {port}</b>\n");
            }
            if (ArenaStage != null && ArenaStage.TournamentDrills != null && ArenaStage.TournamentDrills.Count > 0)
            {
                sb.Append("\n<color=#FFCC55><b>Co-op Async Sim Tournament Standing:</b></color>");
                for (int i = 0; i < ArenaStage.TournamentDrills.Count; i++)
                {
                    var d = ArenaStage.TournamentDrills[i];
                    string title = MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(d.Title) ? d.Id : d.Title);
                    string pb = d.MyBestScore > 0 ? $"<color=#77FFAA>Rank #{d.MyBestRank} ({d.MyBestScore} pts)</color>" : "<color=#88AABB>Not flown</color>";
                    sb.Append($"\n  • {title}: {pb}");
                }
            }
            else
            {
                sb.Append("\n<color=#88AABB>Head down to Engineering during transit to post verified Co-op Async Sim Tournament runs.</color>");
            }
            var actions = new List<(string, Action)>
            {
                ("Voyage Orders (+ship/orders)", () => ExecutePlayerCommand("+ship/orders")),
                ("Async Leaderboard (SIM TOURNAMENT)", () => ExecutePlayerCommand("sim tournament")),
                ("Walk to Engineering Sim Bay", () =>
                {
                    Hud?.CloseDetailModal(cancelServerRequest: false);
                    ExecutePlayerCommand("ui:goto_engineering");
                }),
                ("Walk to Bridge", () =>
                {
                    Hud?.CloseDetailModal(cancelServerRequest: false);
                    PlotShipWayfinderRoute("bridge", autoWalk: true);
                })
            };
            Hud?.ShowDetailModal("CREW QUARTERS — SHIP LOG & TOURNAMENT DESK", sb.ToString(), actions);
        }

        private void OpenOnboardShipSimModal()
        {
            if (ArenaStage != null)
            {
                ArenaStage.IsShipSimBay = true;
                if (string.IsNullOrEmpty(ArenaStage.ShipSimRigName))
                    ArenaStage.ShipSimRigName = "Onboard Engineering Combat Simulator";
            }
            RequestPortTradeRefresh();
            Hud?.Overlays?.ShowArenaLobbyModal(true);
        }

        /// <summary>Sends a query that no person typed. It would drop a void offer that is open (Q-53-9).</summary>
        private void SendOwnQuery(string query)
        {
            if (Hud != null && Hud.SceneIntelModal != null && Hud.SceneIntelModal.HoldsVoidOffer) return;
            _ws.SendLine(query);
        }

        private void OpenVisualTradeTerminal(string title, bool openSailingTab)
        {
            Hud.OpenTradeAndSailingModal(title, openSailingTab);
            TradeState.NotifyMarketRefreshRequested();
            if ((_ws == null || !_ws.IsConnected) && !_simulateConnectedForTests)
                return;

            FlushPendingRoomMovesBeforeAction();
            if (_ws.HasAdvertisedPanel("port.trade"))
            {
                _ws.SendPanelSubscribe("port.trade");
                if (openSailingTab)
                    SendOwnQuery("+ship/orders");
            }
            else
            {
                SendOwnQuery("+credit");
                SendOwnQuery("+ship");
                if (openSailingTab)
                    SendOwnQuery("+ship/orders");
                else
                    SendOwnQuery("+market/list");
            }
        }

        private void RequestPortTradeRefresh()
        {
            if (_ws == null || !_ws.IsConnected)
                return;

            FlushPendingRoomMovesBeforeAction();
            if (_ws.HasAdvertisedPanel("port.trade"))
            {
                _ws.SendPanelSubscribe("port.trade");
            }
            else
            {
                SendOwnQuery("+market/list");
                SendOwnQuery("+ship");
                SendOwnQuery("+credit");
            }
        }

        private void HandleLoadMoreTradeRequested(ulong afterListingId)
        {
            if (_ws == null || !_ws.IsConnected || !_ws.HasAdvertisedPanel("port.trade"))
                return;
            _tradePageAskedAfter = Math.Max(_tradePageAskedAfter, afterListingId);
            var p = JsonNode.NewObject();
            p["after"] = JsonNode.FromLong((long)afterListingId);
            _ws.SendPanelSubscribe("port.trade", p);
        }

        /// <summary>
        /// Whether a trade frame is a further page that was asked for. The server lists from the newest
        /// listing down, so that page holds only ids below its cursor. The reply to a refresh does not.
        /// </summary>
        private bool IsFurtherTradePage(JsonNode data)
        {
            var rows = data?["listings"].AsArray();
            if (_tradePageAskedAfter == 0 || TradeState == null || rows == null) return false;
            if (!string.Equals(data.Str("venue", string.Empty), TradeState.ActiveVenue, StringComparison.Ordinal))
            {
                _tradePageAskedAfter = 0;
                return false;
            }
            foreach (var row in rows)
                if ((ulong)Math.Max(0L, row.Long("id", 0)) >= _tradePageAskedAfter) return false;
            return true;
        }

        private static bool TryResolveVendorShopInfo(string npcName, out string shopTitle, out string[] preferredGoods)
        {
            shopTitle = string.Empty;
            preferredGoods = Array.Empty<string>();
            if (string.IsNullOrWhiteSpace(npcName)) return false;

            if (npcName.IndexOf("Dov", StringComparison.OrdinalIgnoreCase) >= 0 ||
                npcName.IndexOf("Akintola", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                shopTitle = "CO-OP CHANDLERY (DOV AKINTOLA)";
                preferredGoods = new[] { "provisions" };
                return true;
            }
            if (npcName.IndexOf("Rosalind", StringComparison.OrdinalIgnoreCase) >= 0 ||
                npcName.IndexOf("Qureshi", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                shopTitle = "OCCATOR BUNKERING (ROSALIND QURESHI-MBEKI)";
                preferredGoods = new[] { "propellant", "volatiles" };
                return true;
            }
            if (npcName.IndexOf("Margit", StringComparison.OrdinalIgnoreCase) >= 0 ||
                npcName.IndexOf("Søndergaard", StringComparison.OrdinalIgnoreCase) >= 0 ||
                npcName.IndexOf("Sondergaard", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                shopTitle = "FREEPORT EXCHANGE (MARGIT SØNDERGAARD-ACHEBE)";
                preferredGoods = new[] { "metals", "propellant" };
                return true;
            }
            if (npcName.IndexOf("Jonas", StringComparison.OrdinalIgnoreCase) >= 0 ||
                npcName.IndexOf("Achterberg", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                shopTitle = "KASEI METALS (JONAS ACHTERBERG-NKEMELU)";
                preferredGoods = new[] { "propellant", "structural_alloys" };
                return true;
            }
            if (npcName.IndexOf("Wren", StringComparison.OrdinalIgnoreCase) >= 0 ||
                npcName.IndexOf("Castillo", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                shopTitle = "STICKNEY YARDS SERVICE (WREN CASTILLO-HAUGEN)";
                preferredGoods = new[] { "industrial_parts", "carbon_ore" };
                return true;
            }
            if (npcName.IndexOf("Okonkwo", StringComparison.OrdinalIgnoreCase) >= 0)
            {
                shopTitle = "YARD COMMISSARY (OKONKWO)";
                preferredGoods = new[] { "provisions" };
                return true;
            }
            return false;
        }

        private static int DefaultQuickBuyQtyForGood(string slug)
        {
            switch ((slug ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "provisions": return 30;
                case "propellant": return 70;
                case "metals": return 60;
                case "industrial_parts": return 35;
                default: return 10;
            }
        }

        private static MarketListingRow FindBestVendorBidListing(List<MarketListingRow> listings, string goodSlug)
        {
            if (listings == null || string.IsNullOrWhiteSpace(goodSlug)) return null;
            string want = TacSimTradeAndShipState.CanonicalGoodSlug(goodSlug);
            if (string.IsNullOrEmpty(want)) return null;
            MarketListingRow best = null;
            for (int i = 0; i < listings.Count; i++)
            {
                var row = listings[i];
                if (row == null || !row.IsWantedBid || !row.IsFunded || row.Quantity <= 0 || row.UnitPriceMinor <= 0)
                    continue;
                string code = TacSimTradeAndShipState.CanonicalGoodSlug(row.GoodCode);
                if (string.IsNullOrEmpty(code))
                    code = TacSimTradeAndShipState.CanonicalGoodSlug(row.ItemName);
                if (!string.Equals(code, want, StringComparison.Ordinal)) continue;
                if (best == null ||
                    row.UnitPriceMinor > best.UnitPriceMinor ||
                    (row.UnitPriceMinor == best.UnitPriceMinor && row.ListingId < best.ListingId))
                    best = row;
            }
            return best;
        }

        private static MarketListingRow FindBestVendorAskListing(List<MarketListingRow> listings, string goodSlug, string npcName)
        {
            if (listings == null || string.IsNullOrWhiteSpace(goodSlug)) return null;
            string want = TacSimTradeAndShipState.CanonicalGoodSlug(goodSlug);
            if (string.IsNullOrEmpty(want)) return null;
            MarketListingRow best = null;
            for (int i = 0; i < listings.Count; i++)
            {
                var row = listings[i];
                if (row == null || row.IsWantedBid || row.SoldWhole || row.Quantity <= 0 || row.UnitPriceMinor <= 0)
                    continue;
                string code = TacSimTradeAndShipState.CanonicalGoodSlug(row.GoodCode);
                if (string.IsNullOrEmpty(code))
                    code = TacSimTradeAndShipState.CanonicalGoodSlug(row.ItemName);
                if (!string.Equals(code, want, StringComparison.Ordinal)) continue;
                if (best == null ||
                    row.UnitPriceMinor < best.UnitPriceMinor ||
                    (row.UnitPriceMinor == best.UnitPriceMinor && row.ListingId < best.ListingId))
                    best = row;
            }
            return best;
        }

        private void OpenVendorShop(string title, TacSimHudController.ExchangeListingFilter defaultFilter, int suggestedQty)
        {
            Hud.OpenVendorShopModal(title, defaultFilter, suggestedQty);
            TradeState.NotifyMarketRefreshRequested();
            if (_ws == null || !_ws.IsConnected)
                return;

            FlushPendingRoomMovesBeforeAction();
            if (_ws.HasAdvertisedPanel("port.trade"))
            {
                _ws.SendPanelSubscribe("port.trade");
            }
            else
            {
                SendOwnQuery("+credit");
                SendOwnQuery("+ship");
                SendOwnQuery("+market/list");
            }
        }

        private void HandleMarketBuyRequested(MarketListingRow row, int quantity, bool maxFit)
        {
            if (row == null) return;
            if (Audio != null) Audio.PlayMarketChime();
            long unitMinor = row.UnitPriceMinor > 0 ? row.UnitPriceMinor : (long)Math.Round(row.UnitPriceMajor * 100m);
            string atomicCmd = TradeState.FormatOneClickAtomicBuyCommand(row.ListingId, quantity, unitMinor);
            if (string.IsNullOrEmpty(atomicCmd))
            {
                Hud.AppendLogLine("<color=#FFAA55>[MARKET]</color> Cannot place 1-click buy without a known positive listing price; refresh the trade board first.");
                return;
            }
            ExecutePlayerCommand(atomicCmd);
            if (_ws != null && _ws.IsConnected && _ws.HasAdvertisedPanel("port.trade"))
            {
                _ws.SendPanelSubscribe("port.trade");
                _pendingPostTradeRefreshAt = Time.unscaledTime + 0.55f;
            }
        }

        private void HandleMarketSellRequested(MarketListingRow row, int quantity, bool sellAll)
        {
            if (row == null) return;
            if (Audio != null) Audio.PlayMarketChime();
            // Parts sell one at a time: the server refuses a count of them, and `=all` of two or more.
            bool part = TacSimTradeAndShipState.IsPartGood(row.GoodCode);
            string sellCmd = TacSimTradeAndShipState.FormatOneClickSellCommand(row.ListingId, part ? 1 : quantity, sellAll && !part);
            ExecutePlayerCommand(sellCmd);
            if (_ws != null && _ws.IsConnected && _ws.HasAdvertisedPanel("port.trade"))
            {
                _ws.SendPanelSubscribe("port.trade");
                _pendingPostTradeRefreshAt = Time.unscaledTime + 0.55f;
            }
        }

        public void SendRawWireCommand(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return;
            if (Audio != null) Audio.PlayForCommandLine(cmd);
            if (cmd.StartsWith("+market/list", StringComparison.OrdinalIgnoreCase))
                TradeState?.NotifyMarketRefreshRequested();

            string safeCmd = MushProtocol.EscapeUnityRichText(cmd);
            if (Hud != null)
            {
                Hud.AppendLogLine($"<color=#66CCFF>> {safeCmd}</color>");
                if (Hud.IsModalOpen)
                    Hud.AppendModalResponseLine($"<color=#66CCFF>> {safeCmd}</color>", resetPreviousResponses: true);
            }

            OnCommandDispatched?.Invoke(cmd);

            if (_ws != null && _ws.IsConnected)
            {
                FlushPendingRoomMovesBeforeAction();
                _navWalker.Cancel();
                var inferredEmote = CharacterVisualSpawner.InferEmoteFromCommand(cmd);
                if (inferredEmote != CharacterEmoteKind.None)
                    Player?.TriggerEmote(inferredEmote, inferredEmote == CharacterEmoteKind.Interact ? 1.5f : 2.1f);
                _ws.SendLine(cmd);
            }
            else
            {
                _navWalker.Cancel();
                LogDisconnectedCommandNotice();
            }
        }

        private void LogDisconnectedCommandNotice()
        {
            const string msg = "<color=#FF7766>[NET] Disconnected from mushd — command not sent.</color>";
            if (Hud != null)
            {
                Hud.AppendLogLine(msg);
                if (Hud.IsModalOpen)
                    Hud.AppendModalResponseLine(msg);
            }
        }

        public static string NormalizeCorridorPortSlug(string rawHint)
        {
            if (string.IsNullOrWhiteSpace(rawHint)) return null;
            string low = rawHint.Trim().ToLowerInvariant();
            if (low.Contains("stickney") || low.Contains("phobos")) return "stickney";
            if (low.Contains("aitken") || low.Contains("luna")) return "luna";
            if (low.Contains("voltaire") || low.Contains("deimos")) return "deimos";
            if (low.Contains("ligeia") || low.Contains("titan")) return "titan";
            if (low.Contains("rheasilvia") || low.Contains("vesta")) return "rheasilvia";
            if (low.Contains("kerwan")) return "kerwan";
            if (low.Contains("ahuna")) return "ahuna";
            if (low.Contains("juling")) return "juling";
            if (low.Contains("occator")) return "occator";
            if (low.Contains("urvara")) return "urvara";
            if (low.Contains("commons")) return "commons";
            if (low.Contains("ceres") || low.Contains("freeport")) return "ceres";
            return null;
        }

        public static string ResolveDockingTargetPort(
            string activeSpaceSiteId,
            string aboardDockedPortHint,
            string activeVenue,
            string loadedStationPackId,
            string selectedDestinationPort)
        {
            return NormalizeCorridorPortSlug(activeSpaceSiteId)
                ?? NormalizeCorridorPortSlug(aboardDockedPortHint)
                ?? NormalizeCorridorPortSlug(activeVenue)
                ?? NormalizeCorridorPortSlug(loadedStationPackId)
                ?? NormalizeCorridorPortSlug(selectedDestinationPort)
                ?? "ceres";
        }

        public void ExecutePlayerCommand(string cmd)
        {
            if (string.IsNullOrWhiteSpace(cmd)) return;

            if (cmd == "ui:open_ship_sim")
            {
                if (Audio != null) Audio.PlayUiClick();
                OpenOnboardShipSimModal();
                return;
            }
            if (cmd == "ui:open_ship_hold")
            {
                if (Audio != null) Audio.PlayUiClick();
                OpenShipHoldManifestModal();
                return;
            }
            if (cmd == "ui:open_ship_log")
            {
                if (Audio != null) Audio.PlayUiClick();
                OpenCrewShipLogModal();
                return;
            }
            if (cmd == "ui:goto_engineering")
            {
                if (Audio != null) Audio.PlayUiClick();
                if (Player != null && Player.IsSeatedAtHelm)
                    StandFromHelm();
                if (ShipInterior != null && string.Equals(ShipInterior.ActiveCompartmentId, "engineering", StringComparison.OrdinalIgnoreCase))
                    OpenOnboardShipSimModal();
                else
                    PlotShipWayfinderRoute("engineering", autoWalk: true);
                return;
            }
            if (cmd == "ui:open_map" || cmd == "ui:solar_map")
            {
                if (Audio != null) Audio.PlayUiClick();
                if (Hud?.SolarMap != null)
                    Hud.SolarMap.SetOpen(!Hud.SolarMap.IsOpen);
                return;
            }
            if (cmd == "ui:ground_chart")
            {
                if (Audio != null) Audio.PlayUiClick();
                if (Hud?.GroundChart != null)
                    Hud.GroundChart.SetOpen(!Hud.GroundChart.IsOpen);
                return;
            }
            if (cmd == "ui:open_coop_enrol")
            {
                if (Audio != null) Audio.PlayUiClick();
                ShowCoopEnrolPrompt();
                return;
            }
            if (cmd == "ui:refresh_trade")
            {
                if (Audio != null) Audio.PlayUiClick();
                RequestPortTradeRefresh();
                return;
            }
            if (cmd == "ui:open_exchange")
            {
                if (Audio != null) Audio.PlayUiClick();
                OpenVisualTradeTerminal("PORT EXCHANGE & HOLD LOGISTICS", openSailingTab: false);
                return;
            }
            if (cmd == "ui:open_sailing")
            {
                if (Audio != null) Audio.PlayUiClick();
                OpenVisualTradeTerminal("SAILING PLAN & CORRIDOR ROUTE BUILDER", openSailingTab: true);
                return;
            }
            if (cmd == "ui:cycle_holo")
            {
                CycleBridgeHoloTableMode();
                RefreshBridgeHoloControlsStrip();
                return;
            }
            if (cmd == "ui:holo_zoom_in")
            {
                Audio?.PlayUiClick();
                CameraRig?.StepBridgeHoloZoom(+1);
                RefreshBridgeHoloControlsStrip();
                return;
            }
            if (cmd == "ui:holo_zoom_out")
            {
                Audio?.PlayUiClick();
                CameraRig?.StepBridgeHoloZoom(-1);
                RefreshBridgeHoloControlsStrip();
                return;
            }
            if (cmd == "ui:holo_zoom_cycle")
            {
                HandleCycleBridgeHoloZoom();
                return;
            }
            if (cmd == "ui:holo_reset")
            {
                Audio?.PlayUiClick();
                CameraRig?.ResetBridgeHoloView();
                RefreshBridgeHoloControlsStrip();
                return;
            }
            if (cmd == "ui:sync_helm_bar")
            {
                Hud?.SyncHelmBarMode();
                return;
            }
            if (cmd == "ui:dock_brake" || cmd == "ui:dock_dampeners" || cmd == "ui:dock_assist" || cmd == "ui:dock_abort")
            {
                if (SpaceStage != null && SpaceStage.IsDockingActive)
                {
                    if (Audio != null) Audio.PlayUiClick();
                    if (cmd == "ui:dock_brake") SpaceStage.TriggerDockingBrakePulse();
                    else if (cmd == "ui:dock_dampeners") SpaceStage.TriggerDockingDampenerToggle();
                    else if (cmd == "ui:dock_assist") SpaceStage.TriggerDockingAssistToggle();
                    else SpaceStage.TriggerDockingAbort();
                    Hud?.UpdateDockingHud(SpaceStage.ActiveDockingSession, SpaceStage.GuidanceAssistEnabled);
                }
                return;
            }
            if (cmd.StartsWith("ui:", StringComparison.OrdinalIgnoreCase))
            {
                // Never forward internal client-side ui:* shortcuts to the MUSH server
                Debug.LogWarning($"[TacSim] Ignored unhandled local UI action '{cmd}'.");
                return;
            }
            if (cmd == "seat:helm")
            {
                if (Audio != null) Audio.PlayUiClick();
                SitAtBridgeHelm();
                return;
            }
            if (cmd.StartsWith("surface:family:", StringComparison.OrdinalIgnoreCase))
            {
                string fam = TacSim.Surface.SurfaceMiningController.NormalizeCanonicalOreFamilyToken(
                    cmd.Substring("surface:family:".Length));
                if (fam.Length > 0)
                {
                    if (Audio != null) Audio.PlayUiClick();
                    SurfaceStage?.SetOreFamilyFilter(fam);
                    if (_ws != null && _ws.IsConnected)
                        SendSiteMapPull(fam);
                    else
                        LogDisconnectedCommandNotice();
                    return;
                }
            }
            if (cmd.StartsWith("surface:", StringComparison.OrdinalIgnoreCase))
            {
                if (Audio != null && (cmd == "surface:scan" || cmd == "surface:sound"))
                    Audio.PlayRadarScanPing();
                string rigCmd = ResolveSurfaceCommand(cmd, SurfaceStage != null ? SurfaceStage.AddressedRigSlot : 1);
                // Never forward the panel's own words to the server: it knows none of them.
                if (string.IsNullOrEmpty(rigCmd)) Debug.LogWarning($"[TacSim] Ignored unknown rig action '{cmd}'.");
                else ExecutePlayerCommand(rigCmd);
                return;
            }
            if (cmd == "space:mine_ping")
            {
                if (SpaceStage != null && (SpaceStage.IsHullWrecked || SpaceStage.IsDockingActive)) return;
                if (Audio != null) Audio.PlayRadarScanPing();
                SetCameraMode(CameraRigMode.OrbitalExterior);
                RecordOutboundPendingParsers("+mine/ping", isSilent: false);
                if (_ws != null && _ws.IsConnected) _ws.SendLine("+mine/ping");
                else LogDisconnectedCommandNotice();
                return;
            }
            if (cmd == "space:mine_status")
            {
                if (SpaceStage != null && (SpaceStage.IsHullWrecked || SpaceStage.IsDockingActive)) return;
                if (Audio != null) Audio.PlayUiClick();
                RecordOutboundPendingParsers("+mine/status", isSilent: false);
                if (_ws != null && _ws.IsConnected) _ws.SendLine("+mine/status");
                else LogDisconnectedCommandNotice();
                return;
            }
            if (cmd == "space:license_check" || cmd == "space:license_buy")
            {
                if (Audio != null) Audio.PlayUiClick();
                string licCmd = cmd == "space:license_buy" ? "+license/buy go" : "+license";
                RecordOutboundPendingParsers(licCmd, isSilent: false);
                if (_ws != null && _ws.IsConnected) _ws.SendLine(licCmd);
                else LogDisconnectedCommandNotice();
                return;
            }
            if (cmd.StartsWith("space:rock:", StringComparison.OrdinalIgnoreCase))
            {
                if (SpaceStage != null && (SpaceStage.IsHullWrecked || SpaceStage.IsDockingActive)) return;
                string rawRock = cmd.Substring("space:rock:".Length);
                if (MushProtocol.TryValidateSafeCommandToken(rawRock, out string validRock))
                {
                    string rId = validRock.ToUpperInvariant();
                    if (RefusedAsMatchedAlready(rId)) return;
                    if (Audio != null) Audio.PlayUiClick();
                    SpaceStage.NotifyApproachOrdered(rId);
                    RefreshOrbitalReadout();
                    string approachCmd = $"+helm/approach {rId}";
                    RecordOutboundPendingParsers(approachCmd, isSilent: false);
                    if (_ws != null && _ws.IsConnected)
                        _ws.SendLine(approachCmd);
                    else
                        LogDisconnectedCommandNotice();
                    return;
                }
            }
            if (cmd == "space:helm_match" ||
                cmd == "space:mine_laser" ||
                cmd == "space:mine_drones" ||
                cmd == "space:mine_drones_full" ||
                cmd.StartsWith("space:mine_laser:", StringComparison.OrdinalIgnoreCase) ||
                cmd.StartsWith("space:mine_drones:", StringComparison.OrdinalIgnoreCase))
            {
                if (SpaceStage != null && (SpaceStage.IsHullWrecked || SpaceStage.IsDockingActive)) return;
                string wireCmd = ResolveOrbitalMiningCommand(
                    cmd,
                    SpaceStage.SelectedRockId,
                    SpaceStage.HasClusterMiningTelemetry,
                    SpaceStage.AuthoritativeMatchedRockId,
                    out string refusal);
                if (string.IsNullOrEmpty(wireCmd))
                {
                    if (Audio != null) Audio.PlayUiClick();
                    Hud.AppendLogLine($"<color=#FFAA55>[MINING]</color> {refusal}");
                    return;
                }
                if (Audio != null)
                {
                    if (cmd == "space:mine_laser" || cmd.StartsWith("space:mine_laser:", StringComparison.OrdinalIgnoreCase)) Audio.PlayLaserPulse();
                    else Audio.PlayUiClick();
                }
                SetCameraMode(CameraRigMode.OrbitalExterior);
                RecordOutboundPendingParsers(wireCmd, isSilent: false);
                if (_ws != null && _ws.IsConnected)
                    _ws.SendLine(wireCmd);
                else
                    LogDisconnectedCommandNotice();
                return;
            }
            if (cmd == "space:mine_stake" || cmd.StartsWith("space:mine_stake:", StringComparison.OrdinalIgnoreCase))
            {
                if (SpaceStage != null && (SpaceStage.IsHullWrecked || SpaceStage.IsDockingActive)) return;
                if (Audio != null) Audio.PlayUiClick();
                if (!MushProtocol.TryValidateSafeCommandToken(SpaceStage.SelectedRockId, out string stakeRock))
                {
                    Hud.AppendLogLine("<color=#FFAA55>[MINING]</color> Select an orbital rock (`A`, `B`, or `C`) before staking a claim.");
                    return;
                }
                string stakeCmd = $"+mine/stake {stakeRock.ToUpperInvariant()}";
                if (cmd.StartsWith("space:mine_stake:", StringComparison.OrdinalIgnoreCase))
                {
                    string rawFam = cmd.Substring("space:mine_stake:".Length).Trim().ToLowerInvariant();
                    if (MushProtocol.TryValidateSafeCommandToken(rawFam, out string safeFam))
                        stakeCmd = $"+mine/stake {stakeRock.ToUpperInvariant()} {safeFam}";
                }
                RecordOutboundPendingParsers(stakeCmd, isSilent: false);
                if (_ws != null && _ws.IsConnected)
                    _ws.SendLine(stakeCmd);
                else
                    LogDisconnectedCommandNotice();
                return;
            }
            if (cmd == "space:mine_contest")
            {
                if (SpaceStage != null && (SpaceStage.IsHullWrecked || SpaceStage.IsDockingActive)) return;
                if (Audio != null) Audio.PlayUiClick();
                if (!MushProtocol.TryValidateSafeCommandToken(SpaceStage.SelectedRockId, out string contestRock))
                {
                    Hud.AppendLogLine("<color=#FFAA55>[MINING]</color> Select an orbital rock (`A`, `B`, or `C`) before contesting a claim.");
                    return;
                }
                string contestCmd = TacSimSpaceCombatTactics.BuildMineContestCommand(contestRock);
                RecordOutboundPendingParsers(contestCmd, isSilent: false);
                if (_ws != null && _ws.IsConnected)
                    _ws.SendLine(contestCmd);
                else
                    LogDisconnectedCommandNotice();
                return;
            }
            if (cmd.StartsWith("space:lock:", StringComparison.OrdinalIgnoreCase))
            {
                if (SpaceStage != null && (SpaceStage.IsHullWrecked || SpaceStage.IsDockingActive)) return;
                string rawTgt = cmd.Substring("space:lock:".Length);
                if (MushProtocol.TryValidateSafeCommandToken(rawTgt, out string tgt))
                {
                    if (Audio != null) Audio.PlayRadarScanPing();
                    string lockCmd = $"+tac/lock {tgt}";
                    RecordOutboundPendingParsers(lockCmd, isSilent: false);
                    if (_ws != null && _ws.IsConnected)
                        _ws.SendLine(lockCmd);
                    else
                        LogDisconnectedCommandNotice();
                    return;
                }
            }
            if (cmd == "space:tac_beam" || cmd == "space:tac_railgun" || cmd == "space:tac_torp")
            {
                if (SpaceStage != null && (SpaceStage.IsHullWrecked || SpaceStage.IsDockingActive)) return;
                if (Audio != null)
                {
                    if (cmd == "space:tac_railgun") Audio.PlayRailgunCrack();
                    else if (cmd == "space:tac_torp") Audio.PlayTorpedoLaunch();
                    else Audio.PlayLaserPulse();
                }
                SetCameraMode(CameraRigMode.OrbitalExterior);
                string kind = cmd == "space:tac_railgun" ? "railgun" : (cmd == "space:tac_torp" ? "torp" : "beam");
                string tacCmd = $"+tac/{kind}";
                RecordOutboundPendingParsers(tacCmd, isSilent: false);
                if (_ws != null && _ws.IsConnected)
                    _ws.SendLine(tacCmd);
                else
                    LogDisconnectedCommandNotice();
                return;
            }
            if (cmd.StartsWith("helm:thrust:", StringComparison.OrdinalIgnoreCase))
            {
                string suffix = cmd.Substring("helm:thrust:".Length).Trim();
                if (suffix.IndexOf(' ') < 0 && int.TryParse(suffix, out int permille) && permille >= 0 && permille <= 1000)
                {
                    if (SpaceStage != null && (SpaceStage.IsHullWrecked || (SpaceStage.IsDockingActive && permille > 0)))
                        return;
                    if (Audio != null) Audio.PlayUiClick();
                    SpaceStage.SetLocalHelmPreview(SpaceStage.ShipYawDeg, SpaceStage.ShipPitchDeg, permille);
                    Hud.UpdateHelmStatus(SpaceStage.ThrottlePermille, SpaceStage.EmconPosture, SpaceStage);
                    if (_ws != null && _ws.IsConnected)
                    {
                        FlushPendingRoomMovesBeforeAction();
                        _ws.SendLine($"+helm/thrust {permille}");
                    }
                    else
                    {
                        LogDisconnectedCommandNotice();
                    }
                    return;
                }
            }
            if (cmd == "action:goto_bridge")
            {
                string fromComp = ShipInterior != null && !string.IsNullOrEmpty(ShipInterior.ActiveCompartmentId)
                    ? ShipInterior.ActiveCompartmentId
                    : "airlock";
                string hopCmd = "bridge";
                if (ShipInterior != null)
                {
                    var path = ShipInterior.FindExitPath(fromComp, "bridge");
                    if (path != null && path.Count > 0 && !string.IsNullOrEmpty(path[0].command))
                        hopCmd = path[0].command;
                }
                if (ShipInterior != null && Wayfinder != null)
                    Wayfinder.PlotShipRoute(ShipInterior, fromComp, "bridge", Player != null ? Player.transform.position : Vector3.zero);
                ExecutePlayerCommand(hopCmd);
                return;
            }
            if (cmd == "action:undock_selected")
            {
                string dest = TradeState != null && !string.IsNullOrEmpty(TradeState.SelectedDestinationPort)
                    ? TradeState.SelectedDestinationPort
                    : "stickney";
                ExecutePlayerCommand($"+ship/undock {dest}");
                return;
            }
            if (cmd == "action:start_docking")
            {
                // When underway in space, prefer the active space site or the player's selected
                // corridor destination over a stale departure station pack/venue.
                bool inSpace = _isAboardShip && !_hullIsDocked;
                string dockTarget = ResolveDockingTargetPort(
                    SpaceStage != null ? SpaceStage.ActiveSiteId : null,
                    inSpace ? null : (TradeState != null ? TradeState.AboardDockedPortHint : null),
                    inSpace ? null : (TradeState != null ? TradeState.ActiveVenue : null),
                    inSpace ? null : (StationWorld != null ? StationWorld.LoadedPackId : null),
                    TradeState != null ? TradeState.SelectedDestinationPort : null);
                ExecutePlayerCommand($"+helm/dock {dockTarget}");
                return;
            }

            if (Audio != null)
            {
                Audio.PlayForCommandLine(cmd);
                Audio.PlayUiClick();
            }

            if (cmd.StartsWith("+market/list", StringComparison.OrdinalIgnoreCase))
                TradeState.NotifyMarketRefreshRequested();
            if (string.Equals(cmd, "+ship/leave", StringComparison.OrdinalIgnoreCase))
            {
                TradeState?.ClearRecentArrival();
                bool wsReadyForAutoLeave = (_ws != null && _ws.IsConnected) || _simulateConnectedForTests;
                if (wsReadyForAutoLeave &&
                    _isAboardShip &&
                    _hullIsDocked &&
                    ShipInterior != null &&
                    !string.IsNullOrEmpty(_serverShipCompartment) &&
                    !string.Equals(_serverShipCompartment, "airlock", StringComparison.OrdinalIgnoreCase))
                {
                    var pathToAirlock = ShipInterior.FindExitPath(_serverShipCompartment, "airlock");
                    if (pathToAirlock != null && pathToAirlock.Count > 0)
                    {
                        if (Player != null && Player.IsSeatedAtHelm)
                            StandFromHelm();
                        _pendingLeaveShipAtAirlock = true;
                        Hud?.AppendLogLine("<color=#66EEFF>[AIRLOCK]</color> Heading to the Airlock to step ashore...");
                        if (Wayfinder != null)
                        {
                            Vector3 pPos = Player != null ? Player.transform.position : ShipInterior.GetCompartmentSpawnWorldPos(_serverShipCompartment);
                            Wayfinder.PlotShipRoute(ShipInterior, _serverShipCompartment, "airlock", pPos);
                            Hud?.OpsDirectory?.SyncWayfinderBanner(ActiveStage);
                        }
                        var firstHop = _navWalker.PlanAndDispatchOne(NavWalkerScope.Ship, _serverShipCompartment, pathToAirlock, Time.time);
                        if (firstHop.HasValue)
                            DispatchNavHop(firstHop.Value, 0.35f);
                        return;
                    }
                }
            }
            else
            {
                _pendingLeaveShipAtAirlock = false;
            }

            bool isTypedChat = Hud != null && Hud.IsSubmittingTypedChat;
            bool isSilentQuery = !isTypedChat && Hud != null && Hud.IsModalOpen && TacSimUiCommandSanitizer.IsBackgroundUiQuery(cmd);
            // A query of the client's own would drop a void offer that is open (Q-53-9).
            var fieldDesk = Hud != null ? Hud.SceneIntelModal : null;
            if (isSilentQuery && fieldDesk != null && fieldDesk.HoldsVoidOffer) return;
            fieldDesk?.CloseVoidOffer();
            bool effectiveSilent = isSilentQuery && (Time.unscaledTime - _lastVisibleCommandUnscaled >= 2.0f);
            RecordOutboundPendingParsers(cmd, effectiveSilent);
            string safeCmd = MushProtocol.EscapeUnityRichText(cmd);
            if (!isSilentQuery)
            {
                _lastVisibleCommandUnscaled = Time.unscaledTime;
                Hud.AppendLogLine($"<color=#66CCFF>> {safeCmd}</color>");
            }
            if (Hud.IsModalOpen)
                Hud.AppendModalResponseLine(isSilentQuery ? string.Empty : $"<color=#66CCFF>> {safeCmd}</color>", resetPreviousResponses: true);

            OnCommandDispatched?.Invoke(cmd);

            if (_ws != null && _ws.IsConnected)
            {
                FlushPendingRoomMovesBeforeAction();
                // Any explicit typed/UI command may initiate a server-driven room change (e.g. typing `concourse` or `bridge`
                // while standing still); cancel pending queued navigation so HandleServerRoomView teleports the stationary avatar
                // and stale queued hops never fire after an unrelated command!
                _navWalker.Cancel();
                var inferredEmote = CharacterVisualSpawner.InferEmoteFromCommand(cmd);
                if (inferredEmote != CharacterEmoteKind.None)
                    Player?.TriggerEmote(inferredEmote, inferredEmote == CharacterEmoteKind.Interact ? 1.5f : 2.1f);
                _ws.SendLine(cmd);
            }
            else
            {
                _navWalker.Cancel();
                LogDisconnectedCommandNotice();
            }
        }

        private void SitAtBridgeHelm()
        {
            Player.IsSeatedAtHelm = true;
            Hud?.SetFocusedInteractable(null);
            _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);
            if (ShipInterior.HelmSeatStandSpot != null)
                Player.TeleportTo(ShipInterior.HelmSeatStandSpot.position, 0f);

            bool underWay = !_hullIsDocked || (TradeState != null && TradeState.HasActiveVoyage);
            CameraRigMode targetCam = (underWay && !_playerChoseBridgeInteriorForCurrentVoyage)
                ? CameraRigMode.OrbitalExterior
                : CameraRigMode.ShipBridgeHolo;
            if (underWay && SpaceStage != null && !SpaceStage.IsInOrbitalCruiseMode)
            {
                SpaceStage.SetOrbitalTransitCruise(true, TradeState?.VoyageDestination, TradeState?.GetVoyageProgress01() ?? 0f);
            }
            if (CameraRig != null)
            {
                CameraRig.AmbientOrbitalDriftEnabled = underWay && targetCam == CameraRigMode.OrbitalExterior;
                CameraRig.SetMode(targetCam);
            }
            _stageDirector?.ApplySoundscapeForCamera(targetCam, isAboardShip: true);
            Hud.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
            Hud.UpdateVoyageTransitBar(TradeState, targetCam == CameraRigMode.OrbitalExterior || targetCam == CameraRigMode.OrbitalTacticalHigh, Time.unscaledTime, SpaceStage);
            Hud.UpdateHelmStatus(SpaceStage.ThrottlePermille, SpaceStage.EmconPosture, SpaceStage);

            if (_ws != null && _ws.IsConnected)
                _ws.SendLine("+helm/station command");
        }

        private void StandFromHelm()
        {
            SpaceStage.StopDockingSession();
            Player.IsSeatedAtHelm = false;
            string activeComp = !string.IsNullOrEmpty(_serverShipCompartment)
                ? _serverShipCompartment
                : (ShipInterior != null && !string.IsNullOrEmpty(ShipInterior.ActiveCompartmentId)
                    ? ShipInterior.ActiveCompartmentId
                    : "bridge");
            if (string.Equals(activeComp, "bridge", StringComparison.OrdinalIgnoreCase))
            {
                if (ShipInterior != null && ShipInterior.HelmDismountSpot != null)
                    Player.TeleportTo(ShipInterior.HelmDismountSpot.position, -30f);
            }
            else if (ShipInterior != null && Player != null)
            {
                string physComp = ShipInterior.TryFindContainingCompartment(Player.transform.position, activeComp, hysteresisM: 0.35f);
                if (!string.Equals(physComp, activeComp, StringComparison.OrdinalIgnoreCase))
                    Player.TeleportTo(ShipInterior.GetCompartmentSpawnWorldPos(activeComp), 180f);
            }
            if (CameraRig != null) CameraRig.AmbientOrbitalDriftEnabled = false;
            _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);
            CameraRig.SetMode(CameraRigMode.ThirdPersonWalk);
            _stageDirector?.ApplySoundscapeForCamera(CameraRigMode.ThirdPersonWalk, isAboardShip: true);
            Hud.RefreshContextualQuickActions($"interior:{activeComp}", isSeatedAtHelm: false);
        }

        private void SetCameraMode(CameraRigMode mode)
        {
            bool underWay = !_hullIsDocked || (TradeState != null && TradeState.HasActiveVoyage);
            if (underWay)
            {
                if (mode == CameraRigMode.ShipBridgeHolo)
                    _playerChoseBridgeInteriorForCurrentVoyage = true;
                else if (mode == CameraRigMode.OrbitalExterior || mode == CameraRigMode.OrbitalTacticalHigh)
                    _playerChoseBridgeInteriorForCurrentVoyage = false;
            }
            if (CameraRig != null)
            {
                CameraRig.AmbientOrbitalDriftEnabled = underWay && mode == CameraRigMode.OrbitalExterior;
                CameraRig.SetMode(mode);
            }
            _stageDirector?.ApplySoundscapeForCamera(mode, _isAboardShip);
            if (Player != null && Player.IsSeatedAtHelm)
            {
                Hud?.UpdateVoyageTransitBar(
                    TradeState,
                    mode == CameraRigMode.OrbitalExterior || mode == CameraRigMode.OrbitalTacticalHigh,
                    Time.unscaledTime);
            }
            RefreshBridgeHoloControlsStrip();
        }

        private void RefreshBridgeHoloControlsStrip()
        {
            if (Hud == null) return;
            bool showHoloStrip = Player != null &&
                                 Player.IsSeatedAtHelm &&
                                 CameraRig != null &&
                                 CameraRig.Mode == CameraRigMode.ShipBridgeHolo;
            float zoomFactor = CameraRig != null ? CameraRig.BridgeHoloZoomFactor : 1.0f;
            string modeLbl = ShipInterior != null ? $"Holo: {ShipInterior.ActiveHoloMode}" : "Holo: Auto";
            Hud.UpdateBridgeHoloControlsStrip(showHoloStrip, zoomFactor, modeLbl, TradeState);
        }

        private void HandleVoyageTransition(bool prevDocked, bool nowDocked, bool prevUnderWay, bool nowUnderWay, bool allowCinematic)
        {
            // A genuine berth-clamps launch only occurs when the hull was previously docked
            // and is now undocked or transitioning into a fresh departure — never when already
            // in flight (e.g., initial port.trade hydration) or when moving rooms while docked.
            bool launched = allowCinematic &&
                            _isAboardShip &&
                            prevDocked &&
                            (!nowDocked || (!prevUnderWay && nowUnderWay));
            bool arrived = !nowUnderWay && (prevUnderWay || (!prevDocked && nowDocked));

            if (launched)
            {
                _pendingLeaveShipAtAirlock = false;
                _playerChoseBridgeInteriorForCurrentVoyage = false;
                string origin = !string.IsNullOrWhiteSpace(TradeState?.VoyageOrigin)
                    ? TradeState.VoyageOrigin.Trim()
                    : (!string.IsNullOrWhiteSpace(TradeState?.AboardDockedPortHint) ? TradeState.AboardDockedPortHint.Trim() : (Hud?.ActivePortHint ?? "Station"));
                string dest = !string.IsNullOrWhiteSpace(TradeState?.VoyageDestination)
                    ? TradeState.VoyageDestination.Trim()
                    : (!string.IsNullOrWhiteSpace(TradeState?.SelectedDestinationPort) ? TradeState.SelectedDestinationPort.Trim() : "Corridor");
                if (string.IsNullOrWhiteSpace(dest))
                    dest = "Corridor";

                SpaceStage?.BeginStationDepartureSequence(origin, dest);
                ShipInterior?.ApplyVoyageTransitToHolotank(true, origin, dest, TradeState?.GetVoyageProgress01() ?? 0f);
                Audio?.PlayAirlockCycle();
                Hud?.FloatingCallouts?.ShowCallout(
                    $"BERTH CLAMPS RELEASED — DEPARTING FOR {dest.ToUpperInvariant()}",
                    new Color(0.40f, 0.96f, 0.72f, 1f),
                    3.2f);

                bool busyInOtherStage = (ArenaStage != null && ArenaStage.IsArenaActive) ||
                    (SurfaceStage != null && SurfaceStage.IsExcursionActive) ||
                    (SpaceStage != null && SpaceStage.IsDockingActive);
                if (!busyInOtherStage)
                {
                    if (Player != null && !Player.IsSeatedAtHelm)
                    {
                        Player.IsSeatedAtHelm = true;
                        Hud?.SetFocusedInteractable(null);
                    }
                    _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);
                    if (CameraRig != null)
                    {
                        CameraRig.SetOrbitalChasePose(44f, 16f, 34f);
                        CameraRig.AmbientOrbitalDriftEnabled = true;
                        CameraRig.SetMode(CameraRigMode.OrbitalExterior);
                    }
                    _stageDirector?.ApplySoundscapeForCamera(CameraRigMode.OrbitalExterior, isAboardShip: true);
                    Hud?.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                    Hud?.UpdateVoyageTransitBar(TradeState, isOrbitalCamera: true, Time.unscaledTime);
                }
            }
            else if (arrived)
            {
                _playerChoseBridgeInteriorForCurrentVoyage = false;
                SpaceStage?.SetOrbitalTransitCruise(false, string.Empty, 0f);
                ShipInterior?.ApplyVoyageTransitToHolotank(false, string.Empty, string.Empty, 0f);
                if (CameraRig != null)
                    CameraRig.AmbientOrbitalDriftEnabled = false;
                if (allowCinematic && _isAboardShip)
                {
                    string portLbl = !string.IsNullOrEmpty(TradeState?.AboardDockedPortHint)
                        ? TradeState.AboardDockedPortHint.ToUpperInvariant()
                        : "PORT";
                    Hud?.FloatingCallouts?.ShowCallout($"DOCKED AT {portLbl}", new Color(0.40f, 0.96f, 0.72f, 1f), 2.8f);
                    if (Player != null && Player.IsSeatedAtHelm &&
                        (SpaceStage == null || !SpaceStage.IsDockingActive) &&
                        CameraRig != null &&
                        (CameraRig.Mode == CameraRigMode.OrbitalExterior || CameraRig.Mode == CameraRigMode.OrbitalTacticalHigh))
                    {
                        CameraRig.SetMode(CameraRigMode.ShipBridgeHolo);
                        _stageDirector?.ApplySoundscapeForCamera(CameraRigMode.ShipBridgeHolo, isAboardShip: true);
                    }
                    if (Player != null && Player.IsSeatedAtHelm)
                    {
                        Hud?.RefreshContextualQuickActions("interior:bridge", isSeatedAtHelm: true);
                        Hud?.UpdateVoyageTransitBar(TradeState, isOrbitalCamera: false, Time.unscaledTime);
                    }
                }
            }
        }

        private void HandleDockingTapeReady(string tapeCommand, bool isClampCandidate)
        {
            if (string.IsNullOrWhiteSpace(tapeCommand) ||
                MushProtocol.ContainsControlChars(tapeCommand) ||
                !tapeCommand.StartsWith("+helm/dock tape ", StringComparison.Ordinal))
            {
                return;
            }
            Hud.AppendLogLine(isClampCandidate
                ? "<color=#88DDFF>[DOCKING]</color> Collar gates aligned — submitting 60 Hz RLE tape for server verification..."
                : "<color=#FFAA66>[DOCKING]</color> Collar contact outside gate tolerance — submitting 60 Hz RLE tape...");
            if (_ws != null && _ws.IsConnected)
                _ws.SendLine(tapeCommand);
        }

        private void HandleDockingEndedByServer(string outcome)
        {
            string norm = (outcome ?? "closed").ToLowerInvariant();
            bool seatedAtHelm = Player != null && Player.IsSeatedAtHelm;
            if (norm == "clamped")
            {
                Audio?.PlayDockHardClamp();
                Hud?.AppendLogLine("<color=#55FF99>[HARD CLAMP CONFIRMED]</color> Authoritative server collar seal locked.");
                CameraRig?.SetMode(seatedAtHelm ? CameraRigMode.ShipBridgeHolo : CameraRigMode.ThirdPersonWalk);
                Audio?.SetSoundscape(AmbientSoundscape.ShipInterior);
            }
            else
            {
                Hud?.AppendLogLine($"<color=#FF8866>[DOCKING CLOSED]</color> Session ended ({MushProtocol.EscapeUnityRichText(norm)}).");
                CameraRig?.SetMode(seatedAtHelm ? CameraRigMode.OrbitalExterior : CameraRigMode.ThirdPersonWalk);
            }
            if (SpaceStage != null)
                Hud?.UpdateHelmStatus(SpaceStage.ThrottlePermille, SpaceStage.EmconPosture, SpaceStage);
        }

        private void HandleDockingAborted()
        {
            Hud?.AppendLogLine("<color=#FF8866>[DOCKING]</color> Approach aborted.");
            if (_ws != null && _ws.IsConnected)
                _ws.SendLine("+helm/dock abort");
            bool seatedAtHelm = Player != null && Player.IsSeatedAtHelm;
            CameraRig?.SetMode(seatedAtHelm ? CameraRigMode.OrbitalExterior : CameraRigMode.ThirdPersonWalk);
            if (SpaceStage != null)
                Hud?.UpdateHelmStatus(SpaceStage.ThrottlePermille, SpaceStage.EmconPosture, SpaceStage);
        }

        private void HandleServerRoomView(MushRoomView rv)
        {
            string prevRoomId = _lastRoomView != null ? _lastRoomView.Id : null;
            _lastRoomView = rv;
            if (!string.IsNullOrEmpty(prevRoomId) && !string.Equals(prevRoomId, rv?.Id, StringComparison.Ordinal))
                Hud?.ClearChatOffers();
            // Review B-38: Prune stale remote avatars for players no longer present in the room.
            if (rv != null)
            {
                var presentActorIds = new HashSet<string>(StringComparer.Ordinal);
                if (rv.Contents != null)
                {
                    for (int ci = 0; ci < rv.Contents.Count; ci++)
                    {
                        var item = rv.Contents[ci];
                        if (item != null && !string.IsNullOrEmpty(item.Id))
                            presentActorIds.Add(item.Id);
                    }
                }
                StationWorld?.ReconcileRemoteAvatars(presentActorIds);
                ShipInterior?.ReconcileRemoteAvatars(presentActorIds);
            }
            if (rv != null && Hud?.QuestJournal != null)
            {
                Hud.QuestJournal.ObserveRoom(rv.Id);
                StationWorld?.ApplyQuestMarkers(Hud.QuestJournal.RoomMarkers, IsStep6RigRecoveryRequired());
            }
            _nextMoveStepAllowedAt = Time.time + 0.22f;
            SyncRoomNpcAddressChips(rv);

            if (rv.IcTime != null)
                _currentClockStr = $"{rv.IcTime.Hour:D2}:{rv.IcTime.Minute:D2} IC ({rv.IcTime.TimeOfDay})";

            if (Hud?.SceneIntelModal != null)
            {
                if (_ws?.ActiveCharacter != null)
                    Hud.SceneIntelModal.SetLocalCharacter(_ws.ActiveCharacter.Id, _ws.ActiveCharacter.Name);
                Hud.SceneIntelModal.SetActiveHullId(TradeState?.ShipHullId);
                Hud.SceneIntelModal.ApplyRoomSceneGlance(rv.Scene);
            }
            Hud?.SocialModal?.SetActiveHullId(TradeState?.ShipHullId);

            if (rv.TacSim != null)
            {
                if (rv.TacSim.Stowage != null)
                    TradeState?.ApplyStowageAmbient(rv.TacSim.Stowage);
                else if (rv.TacSim.OwnStowage != null)
                    TradeState?.ApplyStowageAmbient(rv.TacSim.OwnStowage);

                if (rv.TacSim.Mode == "simulator" && ArenaStage != null)
                {
                    ApplySimulatorRoomAmbient(rv.TacSim);
                    if (_ws != null && _ws.IsConnected && _ws.HasAdvertisedPanel("port.trade"))
                        _ws.SendPanelSubscribe("port.trade");
                }
            }

            string prevStationPackId = StationWorld != null ? StationWorld.LoadedPackId : null;
            string prevShipUnitId = ShipInterior != null ? ShipInterior.LoadedUnitId : null;

            bool enteringShipInterior = ShipInterior.TryResolveCompartmentFromRoomView(rv, out string resolvedComp);
            if (enteringShipInterior)
            {
                if (ArenaStage != null && ArenaStage.IsArenaActive)
                    ArenaStage.ExitArena();
                if (SurfaceStage != null && SurfaceStage.IsExcursionActive && (resolvedComp != "bay" || !SurfaceStage.RigOnGround))
                    ReconcileSurfaceExcursionEnded();

                bool wasAboard = _isAboardShip;
                bool firstSync = _awaitingInitialRoomSync;
                bool shipUnitChanged = !string.Equals(prevShipUnitId, ShipInterior.LoadedUnitId, StringComparison.OrdinalIgnoreCase);
                _awaitingInitialRoomSync = false;

                _isAboardShip = true;
                if (!firstSync && !wasAboard)
                    Audio?.PlayAirlockCycle();
                _serverShipCompartment = resolvedComp;
                _serverStationRoomEntry = null;
                ShipInterior.ApplyRoomView(rv, _ws != null && _ws.ActiveCharacter != null ? _ws.ActiveCharacter.Id : null);
                if (SurfaceStage == null || !SurfaceStage.IsExcursionActive)
                    Audio?.SetSoundscape(AmbientSoundscape.ShipInterior);

                string physComp = Player != null
                    ? ShipInterior.TryFindContainingCompartment(Player.transform.position, ShipInterior.ActiveCompartmentId, hysteresisM: 0.55f)
                    : null;

                string acknowledgedWalkTarget = null;
                QueuedNavHop? nextQueuedHop = null;
                if (!wasAboard || firstSync || shipUnitChanged)
                {
                    _navWalker.Cancel();
                    _pendingLeaveShipAtAirlock = false;
                    // Going ashore forgot the hull, and the server pushes no space frame at boarding (B-324).
                    if (!firstSync && _ws != null && _ws.HasAdvertisedPanel("space.cockpit"))
                        _ws.SendPanelSubscribe("space.cockpit");
                }
                else
                {
                    bool allowAdvance = (!string.IsNullOrEmpty(physComp) && physComp != resolvedComp) || _pendingLeaveShipAtAirlock;
                    var navRes = _navWalker.OnAuthoritativeRoomUpdate(NavWalkerScope.Ship, resolvedComp, Time.time, allowAdvance);
                    acknowledgedWalkTarget = navRes.AcknowledgedTarget;
                    nextQueuedHop = navRes.NextHopToSend;
                }

                bool alreadyInComp = wasAboard && !firstSync && !shipUnitChanged &&
                                     !string.IsNullOrEmpty(physComp) && physComp == resolvedComp;
                bool correlatedShipWalkAhead = wasAboard && !firstSync && !shipUnitChanged &&
                                               !string.IsNullOrEmpty(acknowledgedWalkTarget) &&
                                               acknowledgedWalkTarget == resolvedComp &&
                                               !string.IsNullOrEmpty(physComp) &&
                                               ShipInterior.FindExitPath(resolvedComp, physComp).Count > 0;
                bool keepPhysicalShipPose = alreadyInComp || correlatedShipWalkAhead;

                if (!keepPhysicalShipPose && (SurfaceStage == null || !SurfaceStage.IsExcursionActive))
                {
                    SpaceStage?.StopDockingSession();
                    Player.IsSeatedAtHelm = false;
                    Player.TeleportTo(ShipInterior.GetCompartmentSpawnWorldPos(resolvedComp), 180f);
                    CameraRig.SetMode(CameraRigMode.ThirdPersonWalk);
                    CameraRig.SnapBehindTarget(180f);
                }

                if (SurfaceStage == null || !SurfaceStage.IsExcursionActive)
                {
                    if (rv.TacSim != null)
                    {
                        bool prevDocked = _hullIsDocked;
                        bool prevUnderWay = !prevDocked || (TradeState != null && TradeState.HasActiveVoyage);
                        bool nowDocked = rv.TacSim.Docked || rv.TacSim.SettledPad;
                        if (nowDocked && TradeState != null)
                            TradeState.ReconcileAuthoritativeDocked(rv.TacSim.Port, rv.TacSim.SettledPad);
                        if (nowDocked)
                            Hud?.Overlays?.ObserveSpaceShipDocked();
                        bool nowUnderWay = !nowDocked || (TradeState != null && TradeState.HasActiveVoyage);
                        _hullIsDocked = nowDocked;
                        _currentHullBadge = $"{rv.TacSim.HullName} ({rv.TacSim.Mark}) — {(rv.TacSim.Docked ? "DOCKED" : (rv.TacSim.SettledPad ? "SETTLED PAD" : "UNDER WAY"))}";
                        if (ArenaStage != null && rv.TacSim.HasShipSim)
                        {
                            ArenaStage.IsShipSimBay = true;
                            ArenaStage.ShipSimHullName = rv.TacSim.HullName ?? string.Empty;
                            if (!string.IsNullOrEmpty(rv.TacSim.ShipSimRigName))
                                ArenaStage.ShipSimRigName = rv.TacSim.ShipSimRigName;
                            if (rv.TacSim.ShipSimMaxPods > 0)
                                ArenaStage.ShipSimMaxPods = rv.TacSim.ShipSimMaxPods;
                            ArenaStage.ShipSimRelayDelaySeconds = rv.TacSim.ShipSimRelayDelaySeconds;
                            if (rv.TacSim.ShipSimLastDebrief != null)
                                ObserveShipSimDebrief(rv.TacSim.ShipSimLastDebrief);
                            RequestPortTradeRefresh();
                        }
                        else if (firstSync || !wasAboard)
                        {
                            RequestPortTradeRefresh();
                        }
                        Hud.UpdateTopBar(
                            $"{rv.TacSim.HullName.ToUpperInvariant()} [{rv.TacSim.ClassWord}] — {rv.Name.ToUpperInvariant()}",
                            $"{_currentClockStr} | {_currentHullBadge}");
                        HandleVoyageTransition(
                            prevDocked,
                            nowDocked,
                            prevUnderWay: prevUnderWay,
                            nowUnderWay: nowUnderWay,
                            allowCinematic: !firstSync && wasAboard);
                    }
                    else
                    {
                        Hud.UpdateTopBar($"SHIP INTERIOR — {rv.Name.ToUpperInvariant()}", $"{_currentClockStr} | {_currentHullBadge}");
                    }
                    string activeUiComp = correlatedShipWalkAhead && !string.IsNullOrEmpty(physComp) ? physComp : resolvedComp;
                    Hud.RefreshContextualQuickActions($"interior:{activeUiComp}", Player.IsSeatedAtHelm);
                    if (!firstSync && !alreadyInComp && Hud.QuestJournal != null)
                    {
                        bool inBay = string.Equals(resolvedComp, "bay", StringComparison.OrdinalIgnoreCase) ||
                                     (!string.IsNullOrEmpty(rv.Name) && rv.Name.IndexOf("vehicle bay", StringComparison.OrdinalIgnoreCase) >= 0);
                        var trackedShipQ = Hud.QuestJournal.GetTrackedActiveQuest();
                        if (inBay &&
                            trackedShipQ != null &&
                            Hud.QuestJournal.TryGetQuestHoldReadinessSummary(trackedShipQ, out string shipHoldSum, out _) &&
                            shipHoldSum.IndexOf("[RECOVER RIG FIRST]", StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            int shipStep = TacSimQuestJournal.GuidedStepNumber(trackedShipQ.Key);
                            Hud.FloatingCallouts?.ShowCallout(
                                TacSimFloatingCallouts.FormatQuestRoomArrivalCallout(
                                    rv.Name ?? "Vehicle Bay",
                                    isTurnIn: false,
                                    guidedStep: shipStep,
                                    isRecoverRig: true),
                                new Color(1f, 0.47f, 0.40f, 1f),
                                2.8f);
                            Audio?.PlayUiClick();
                        }
                    }
                }

                bool wsReadyShip = (_ws != null && _ws.IsConnected) || _simulateConnectedForTests;
                if (nextQueuedHop.HasValue && wsReadyShip &&
                    string.Equals(nextQueuedHop.Value.FromRoom, resolvedComp, StringComparison.Ordinal))
                {
                    DispatchNavHop(nextQueuedHop.Value, 0.35f);
                }
                else if (_pendingLeaveShipAtAirlock &&
                         _hullIsDocked &&
                         wsReadyShip &&
                         string.Equals(resolvedComp, "airlock", StringComparison.OrdinalIgnoreCase))
                {
                    _pendingLeaveShipAtAirlock = false;
                    ExecutePlayerCommand("+ship/leave");
                }
            }
            else if (StationWorld.TryMatchStationRoom(rv, out string matchedStationEntry))
            {
                _pendingLeaveShipAtAirlock = false;
                if (ArenaStage != null && ArenaStage.IsArenaActive && (rv.TacSim == null || !rv.TacSim.SimInPod))
                    ArenaStage.ExitArena();
                if (SurfaceStage != null && SurfaceStage.IsExcursionActive)
                    ReconcileSurfaceExcursionEnded();

                bool wasAboard = _isAboardShip;
                bool firstSync = _awaitingInitialRoomSync;
                bool stationPackSwitched = !string.Equals(prevStationPackId, StationWorld.LoadedPackId, StringComparison.OrdinalIgnoreCase);
                _awaitingInitialRoomSync = false;

                _isAboardShip = false;
                if (!firstSync && wasAboard)
                    Audio?.PlayAirlockCycle();
                SpaceStage?.StopDockingSession();
                SpaceStage?.ClearHullState();
                Player.IsSeatedAtHelm = false;
                _serverStationRoomEntry = matchedStationEntry;
                _serverShipCompartment = null;

                string physRoom = Player != null
                    ? StationWorld.TryFindContainingRoomWithHysteresis(Player.transform.position, StationWorld.ActiveRoomEntryId)
                    : null;

                string acknowledgedWalkTarget = null;
                QueuedNavHop? nextQueuedHop = null;
                if (wasAboard || firstSync || stationPackSwitched)
                {
                    _navWalker.Cancel();
                }
                else
                {
                    bool allowAdvance = !string.IsNullOrEmpty(physRoom) && physRoom != matchedStationEntry;
                    var navRes = _navWalker.OnAuthoritativeRoomUpdate(NavWalkerScope.Station, matchedStationEntry, Time.time, allowAdvance);
                    acknowledgedWalkTarget = navRes.AcknowledgedTarget;
                    nextQueuedHop = navRes.NextHopToSend;
                }

                bool alreadyInRoom = !firstSync && !wasAboard && !stationPackSwitched &&
                                     !string.IsNullOrEmpty(physRoom) && physRoom == matchedStationEntry;
                bool correlatedStationWalkAhead = !firstSync && !wasAboard && !stationPackSwitched &&
                                                  !string.IsNullOrEmpty(acknowledgedWalkTarget) &&
                                                  acknowledgedWalkTarget == matchedStationEntry &&
                                                  !string.IsNullOrEmpty(physRoom) &&
                                                  StationWorld.AreRoomsConnectedWithinHops(matchedStationEntry, physRoom, maxHops: 3);
                bool keepPhysicalStationPose = alreadyInRoom || correlatedStationWalkAhead;
                bool playerAheadOfRoomView = correlatedStationWalkAhead && physRoom != matchedStationEntry;

                StationWorld.ApplyRoomView(
                    rv,
                    _ws != null && _ws.ActiveCharacter != null ? _ws.ActiveCharacter.Id : null,
                    updateHighlight: !playerAheadOfRoomView);
                Audio?.SetSoundscape(AmbientSoundscape.StationRing);

                if (!keepPhysicalStationPose && (ArenaStage == null || !ArenaStage.IsArenaActive))
                {
                    Player.TeleportTo(StationWorld.GetRoomSpawnPosition(matchedStationEntry), 0f);
                    CameraRig.SetMode(CameraRigMode.ThirdPersonWalk);
                    CameraRig.SnapBehindTarget(0f);
                }

                if (rv.TacSim != null && !string.IsNullOrEmpty(rv.TacSim.OwnHullName))
                    _currentHullBadge = $"{rv.TacSim.OwnHullName} — {(rv.TacSim.OwnHullDockedHere ? "CRADLED HERE" : "AWAY")}";

                bool isBerthGalleryRoom =
                    (rv.TacSim != null && string.Equals(rv.TacSim.Mode, "berth_gallery", StringComparison.OrdinalIgnoreCase)) ||
                    matchedStationEntry.IndexOf("berth_gallery", StringComparison.OrdinalIgnoreCase) >= 0;
                if (isBerthGalleryRoom && _ws != null && _ws.IsConnected && _ws.HasAdvertisedPanel("port.trade"))
                {
                    _ws.SendPanelSubscribe("port.trade");
                }

                if (!playerAheadOfRoomView && (ArenaStage == null || !ArenaStage.IsArenaActive))
                {
                    string surface = rv.Atlas != null && !string.IsNullOrEmpty(rv.Atlas.Surface) ? rv.Atlas.Surface.ToUpperInvariant() : "STATION";
                    Hud.UpdateTopBar($"{rv.Name.ToUpperInvariant()} [{surface}]", $"{_currentClockStr} | {_currentHullBadge}");
                    Hud.RefreshContextualQuickActions(matchedStationEntry, false);
                    if (!alreadyInRoom && !firstSync && Hud.QuestJournal != null)
                    {
                        if (Hud.QuestJournal.GetTrackedActiveQuest() == null &&
                            Hud.QuestJournal.TryGetNextGuidedOffer(out var nextOffer) &&
                            !string.IsNullOrEmpty(nextOffer.GiverRoomEntry) &&
                            string.Equals(nextOffer.GiverRoomEntry, matchedStationEntry, StringComparison.OrdinalIgnoreCase))
                        {
                            Hud.FloatingCallouts?.ShowCallout(
                                TacSimFloatingCallouts.FormatQuestRoomArrivalCallout(
                                    rv.Name ?? matchedStationEntry,
                                    isTurnIn: false,
                                    nextOffer.Step,
                                    nextOffer.GiverLabel),
                                new Color(1f, 0.86f, 0.32f, 1f),
                                2.6f);
                            Audio?.PlayUiClick();
                        }
                        else if (Hud.QuestJournal.TryGetMinimapObjective(out string questRoom, out bool questTurnIn, out _))
                        {
                            string resolvedRoom = questRoom;
                            bool resolvedTurnIn = questTurnIn;
                            bool isBoarding = false;
                            if (StationWorld != null)
                            {
                                bool needsOrigin = Hud.QuestJournal.NeedsOriginPortProcurement(TradeState);
                                bool needsExp = Hud.QuestJournal.NeedsSurfaceExpeditionBoarding();
                                if (StationWorld.TryResolveLocalQuestRoom(questRoom, needsOrigin, needsExp, out string localRoom, out isBoarding))
                                {
                                    if (!string.Equals(localRoom, questRoom, StringComparison.OrdinalIgnoreCase))
                                        resolvedTurnIn = false;
                                    resolvedRoom = localRoom;
                                }
                            }
                            if (!string.IsNullOrEmpty(resolvedRoom) &&
                                string.Equals(resolvedRoom, matchedStationEntry, StringComparison.OrdinalIgnoreCase))
                            {
                                var trackedStationQ = Hud.QuestJournal.GetTrackedActiveQuest();
                                int stationStep = trackedStationQ != null
                                    ? TacSimQuestJournal.GuidedStepNumber(trackedStationQ.Key)
                                    : 0;
                                bool stationNeedsRig = trackedStationQ != null &&
                                    Hud.QuestJournal.TryGetQuestHoldReadinessSummary(trackedStationQ, out string stationHoldSum, out _) &&
                                    stationHoldSum.IndexOf("[RECOVER RIG FIRST]", StringComparison.OrdinalIgnoreCase) >= 0;
                                Hud.FloatingCallouts?.ShowCallout(
                                    TacSimFloatingCallouts.FormatQuestRoomArrivalCallout(
                                        rv.Name ?? matchedStationEntry,
                                        resolvedTurnIn && !stationNeedsRig,
                                        isBoarding: isBoarding,
                                        guidedStep: stationStep,
                                        isRecoverRig: stationNeedsRig && !isBoarding),
                                    stationNeedsRig && !isBoarding
                                        ? new Color(1f, 0.47f, 0.40f, 1f)
                                        : new Color(1f, 0.86f, 0.32f, 1f),
                                    stationNeedsRig && !isBoarding ? 2.8f : (isBoarding ? 2.6f : 2.4f));
                                Audio?.PlayUiClick();
                            }
                        }
                    }
                }

                bool wsReadyStation = (_ws != null && _ws.IsConnected) || _simulateConnectedForTests;
                if (nextQueuedHop.HasValue && wsReadyStation &&
                    string.Equals(nextQueuedHop.Value.FromRoom, matchedStationEntry, StringComparison.Ordinal))
                {
                    DispatchNavHop(nextQueuedHop.Value, 0.35f);
                }
            }
            else
            {
                _navWalker.Cancel();
                _isAboardShip = false;
                _serverStationRoomEntry = null;
                _serverShipCompartment = null;

                bool wsReady = (_ws != null && _ws.IsConnected) || _simulateConnectedForTests;
                if (wsReady && _awaitingInitialRoomSync && !_limboAutoEnterAttempted && IsLimboStartRoom(rv))
                {
                    string ceresExitCmd = FindExitToCeresFreeport(rv);
                    if (!string.IsNullOrEmpty(ceresExitCmd))
                    {
                        _limboAutoEnterAttempted = true;
                        _awaitingInitialRoomSync = false;
                        string safeRoom = MushProtocol.EscapeUnityRichText(rv.Name);
                        string safeCmd = MushProtocol.EscapeUnityRichText(ceresExitCmd);
                        Hud.AppendLogLine($"<color=#88DDFF>[TRANSIT]</color> Stepping from <b>{safeRoom}</b> into Ceres Freeport ({safeCmd})...");
                        if (_ws != null && _ws.IsConnected)
                            _ws.SendLine(ceresExitCmd);
                        else
                            OnCommandDispatched?.Invoke(ceresExitCmd);
                        return;
                    }
                }

                _awaitingInitialRoomSync = false;
                Hud.UpdateTopBar($"{rv.Name.ToUpperInvariant()} [OUTSIDE PORT]", $"{_currentClockStr} | {_currentHullBadge}");
                Hud.RefreshContextualQuickActions(string.Empty, false);
            }

            _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);
            Hud?.OpsDirectory?.UpdateLiveRoom(rv, ActiveStage);

            if (_ws != null && _ws.IsConnected && _ws.HasAdvertisedPanel("tacsim.quests"))
                _ws.SendPanelSubscribe("tacsim.quests");
            if (_ws != null && _ws.IsConnected && _ws.HasAdvertisedPanel("tacsim.avatar"))
                _ws.SendPanelSubscribe("tacsim.avatar");

            if (!string.IsNullOrWhiteSpace(rv.Name))
            {
                string safeRoomName = MushProtocol.EscapeUnityRichText(rv.Name);
                string descMarkup = !string.IsNullOrWhiteSpace(rv.RichDesc) ? rv.RichDesc : MushProtocol.EscapeUnityRichText(rv.Desc);
                Hud.AppendLogLine($"<color=#88DDFF>[{safeRoomName}]</color> {descMarkup}");
            }
        }

        private void ApplySimulatorRoomAmbient(TacSimRoomAmbient sim)
        {
            if (!string.IsNullOrEmpty(sim.SimMatchState))
                ArenaStage.LiveLobbyMatchState = sim.SimMatchState;
            if (sim.SimAiFill > 0)
                ArenaStage.SelectedLobbyAiCount = sim.SimAiFill;
            if (!string.IsNullOrEmpty(sim.SimMyTeam))
                ArenaStage.SelectedLobbyTeam = sim.SimMyTeam;
            if (!string.IsNullOrEmpty(sim.SimMyUnit))
                ArenaStage.SelectedLobbyUnit = sim.SimMyUnit.Replace("tacsim.unit.", string.Empty);

            if (sim.SimSlots != null && sim.SimSlots.Count > 0)
            {
                var sb = new StringBuilder(192);
                sb.Append("CLAIMED SLOTS: ");
                for (int i = 0; i < sim.SimSlots.Count; i++)
                {
                    var s = sim.SimSlots[i];
                    if (i > 0) sb.Append("  |  ");
                    string col = string.Equals(s.Team, "red", StringComparison.OrdinalIgnoreCase) ? "#FF7766" : "#66BBFF";
                    string tag = s.Seated ? " [IN POD]" : string.Empty;
                    string shortUnit = MushProtocol.EscapeUnityRichText((s.Unit ?? string.Empty).Replace("tacsim.unit.", string.Empty));
                    string safePilot = MushProtocol.EscapeUnityRichText(s.PilotName);
                    sb.AppendFormat("<color={0}>{1}{2}</color> {3} ({4}){5}",
                        col,
                        string.Equals(s.Team, "red", StringComparison.OrdinalIgnoreCase) ? "R" : "B",
                        s.Index >= 1 ? s.Index : s.Index + 1,
                        safePilot,
                        shortUnit,
                        tag);
                }
                ArenaStage.LiveLobbySlotSummary = sb.ToString();
            }
            else
            {
                ArenaStage.LiveLobbySlotSummary = string.Empty;
            }

            Hud.Overlays?.RefreshLobbySelectionHighlights();
        }

        private void ApplySimulatorTradeRoster(JsonNode simNode)
        {
            if (simNode == null || !simNode.IsObject || ArenaStage == null) return;
            ArenaStage.IsShipSimBay = simNode.Bool("is_ship_sim", false);
            string rigName = simNode.Str("rig_name", string.Empty);
            if (!string.IsNullOrEmpty(rigName))
                ArenaStage.ShipSimRigName = rigName;
            string hullName = simNode.Str("hull_name", string.Empty);
            if (!string.IsNullOrEmpty(hullName))
                ArenaStage.ShipSimHullName = hullName;
            int maxPods = simNode.Int("max_pods", 0);
            if (maxPods > 0)
                ArenaStage.ShipSimMaxPods = maxPods;
            int maxAi = simNode.Int("max_ai_per_side", 0);
            if (maxAi > 0)
                ArenaStage.ShipSimMaxAi = maxAi;
            ArenaStage.ShipSimRelayDelaySeconds = simNode.Int("relay_delay_s", 0);
            ArenaStage.ShipSimRelaySummary = simNode.Str("relay_summary", string.Empty);
            ArenaStage.ActiveTournamentDrill = simNode.Str("active_drill", string.Empty);
            var parsedDebrief = TacSimShipSimDebrief.TryParse(simNode["last_debrief"]);
            if (parsedDebrief != null)
                ObserveShipSimDebrief(parsedDebrief);

            string ms = simNode.Str("match_state", string.Empty);
            if (!string.IsNullOrEmpty(ms))
                ArenaStage.LiveLobbyMatchState = ms;
            int ai = simNode.Int("ai_fill", 0);
            if (ai > 0)
                ArenaStage.SelectedLobbyAiCount = ai;
            string myTeam = simNode.Str("my_team", string.Empty);
            if (!string.IsNullOrEmpty(myTeam))
                ArenaStage.SelectedLobbyTeam = myTeam;
            string myUnit = simNode.Str("my_unit", string.Empty);
            if (!string.IsNullOrEmpty(myUnit))
                ArenaStage.SelectedLobbyUnit = myUnit.Replace("tacsim.unit.", string.Empty);

            var tourArr = simNode["tournaments"].AsArray();
            if (tourArr != null)
            {
                ArenaStage.TournamentDrills.Clear();
                for (int i = 0; i < tourArr.Count; i++)
                {
                    var d = tourArr[i];
                    if (!d.IsObject) continue;
                    var drill = new TacSimTournamentDrill
                    {
                        Id = d.Str("id", string.Empty),
                        Title = d.Str("title", string.Empty),
                        Summary = d.Str("summary", string.Empty),
                        Mode = d.Str("mode", "skirmish"),
                        PlayerUnit = d.Str("player_unit", "line_tank"),
                        EnemyCount = d.Int("enemy_count", 1),
                        TargetSeconds = d.Int("target_s", 180),
                        MyBestScore = d.Int("my_best_score", 0),
                        MyBestRank = d.Int("my_best_rank", 0),
                        MyBestMedal = d["my_best_medal"].IsNull ? string.Empty : d.Str("my_best_medal", string.Empty)
                    };
                    var lbArr = d["leaderboard"].AsArray();
                    if (lbArr != null)
                    {
                        for (int k = 0; k < lbArr.Count; k++)
                        {
                            var r = lbArr[k];
                            if (!r.IsObject) continue;
                            drill.Leaderboard.Add(new TacSimTournamentRow
                            {
                                Rank = r.Int("rank", k + 1),
                                PilotName = r.Str("pilot_name", string.Empty),
                                HullName = r.Str("hull_name", string.Empty),
                                ShipClass = r.Str("ship_class", string.Empty),
                                Score = r.Int("score", 0),
                                Medal = r["medal"].IsNull ? string.Empty : r.Str("medal", string.Empty),
                                ElapsedMs = r.Long("elapsed_ms", 0),
                                Outcome = r.Str("outcome", string.Empty),
                                Digest = r.Str("digest", string.Empty),
                                RelayDelaySeconds = r.Int("relay_delay_s", 0)
                            });
                        }
                    }
                    ArenaStage.TournamentDrills.Add(drill);
                }
            }

            var slotsArr = simNode["slots"].AsArray();
            if (slotsArr != null && slotsArr.Count > 0)
            {
                var sb = new StringBuilder(192);
                sb.Append("CLAIMED SLOTS: ");
                for (int i = 0; i < slotsArr.Count; i++)
                {
                    var s = slotsArr[i];
                    if (!s.IsObject) continue;
                    if (i > 0) sb.Append("  |  ");
                    string team = s.Str("team", "red");
                    string col = string.Equals(team, "red", StringComparison.OrdinalIgnoreCase) ? "#FF7766" : "#66BBFF";
                    string tag = s.Bool("seated", false) ? " [IN POD]" : string.Empty;
                    string shortUnit = MushProtocol.EscapeUnityRichText(s.Str("unit", "line_tank").Replace("tacsim.unit.", string.Empty));
                    string safeName = MushProtocol.EscapeUnityRichText(s.Str("pilot_name", string.Empty));
                    int rawIdx = s.Int("index", 1);
                    sb.AppendFormat("<color={0}>{1}{2}</color> {3} ({4}){5}",
                        col,
                        string.Equals(team, "red", StringComparison.OrdinalIgnoreCase) ? "R" : "B",
                        rawIdx >= 1 ? rawIdx : rawIdx + 1,
                        safeName,
                        shortUnit,
                        tag);
                }
                ArenaStage.LiveLobbySlotSummary = sb.ToString();
            }
            else if (slotsArr != null)
            {
                ArenaStage.LiveLobbySlotSummary = string.Empty;
            }
            Hud.Overlays?.RefreshLobbySelectionHighlights();
        }

        private void ObserveShipSimDebrief(TacSimShipSimDebrief debrief)
        {
            if (debrief == null || ArenaStage == null) return;
            ArenaStage.LastShipSimDebrief = debrief;
            if (debrief.MatchId > 0UL && debrief.MatchId != _lastCelebratedSimDebriefMatchId)
            {
                _lastCelebratedSimDebriefMatchId = debrief.MatchId;
                string safeTitle = MushProtocol.EscapeUnityRichText(string.IsNullOrEmpty(debrief.DrillTitle) ? debrief.DrillId : debrief.DrillTitle);
                if (debrief.IsNewPb)
                {
                    Audio?.PlayMarketChime();
                    string rankTag = debrief.Rank > 0 ? $"#{debrief.Rank} · " : string.Empty;
                    string deltaTag = debrief.PreviousBestScore > 0 && debrief.Score > debrief.PreviousBestScore
                        ? $" (+{debrief.Score - debrief.PreviousBestScore})"
                        : string.Empty;
                    Hud?.FloatingCallouts?.ShowMilestoneBanner(
                        $"★ NEW SIM PERSONAL BEST: {safeTitle.ToUpperInvariant()} — {rankTag}{debrief.Score} PTS{deltaTag}",
                        new Color(1f, 0.84f, 0.28f, 1f),
                        4.0f);
                }
                else
                {
                    Hud?.FloatingCallouts?.ShowCallout(
                        $"SIM DRILL COMPLETE: {safeTitle.ToUpperInvariant()} — {debrief.Score} PTS ({debrief.AccuracyPct}% ACC)",
                        new Color(0.45f, 0.90f, 1.0f, 1f),
                        3.0f);
                }
            }
        }

        private void SyncRoomNpcAddressChips(MushRoomView rv)
        {
            if (Hud == null) return;
            var npcNames = new List<string>();
            var allActors = new List<string>();
            if (rv != null && rv.Contents != null)
            {
                string selfId = _ws != null && _ws.ActiveCharacter != null ? _ws.ActiveCharacter.Id : string.Empty;
                for (int i = 0; i < rv.Contents.Count; i++)
                {
                    var obj = rv.Contents[i];
                    if (obj == null || string.IsNullOrWhiteSpace(obj.Name)) continue;
                    bool isNpc = rv.NpcIds != null && rv.NpcIds.Contains(obj.Id);
                    bool isDormant = rv.DormantNpcIds != null && rv.DormantNpcIds.Contains(obj.Id);
                    bool isPlayer = rv.PlayerIds != null && rv.PlayerIds.Contains(obj.Id);
                    if (isNpc || isPlayer)
                        allActors.Add(obj.Name);
                    if (isNpc && !isDormant && !string.Equals(obj.Id, selfId, StringComparison.Ordinal))
                        npcNames.Add(obj.Name);
                }
            }
            Hud.SetRoomNpcAddressTargets(npcNames, allActors);
        }

        public static bool IsLimboStartRoom(MushRoomView rv)
        {
            if (rv == null) return false;
            if (string.Equals(rv.Id, "#0", StringComparison.Ordinal))
                return true;
            if (rv.Atlas != null &&
                (string.Equals(rv.Atlas.Entry, "limbo", StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(rv.Atlas.Entry, "room.limbo", StringComparison.OrdinalIgnoreCase)))
                return true;
            return string.Equals((rv.Name ?? string.Empty).Trim(), "Limbo", StringComparison.OrdinalIgnoreCase) &&
                   rv.Atlas == null &&
                   rv.TacSim == null;
        }

        public static string FindExitToCeresFreeport(MushRoomView rv)
        {
            if (rv == null || rv.Exits == null || !IsLimboStartRoom(rv)) return null;
            for (int i = 0; i < rv.Exits.Count; i++)
            {
                var ex = rv.Exits[i];
                bool matchesCeres = ex.Name.IndexOf("Ceres", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    ex.Name.IndexOf("Freeport", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                    ex.Name.IndexOf("Arrivals", StringComparison.OrdinalIgnoreCase) >= 0;
                if (matchesCeres)
                {
                    string candidate = ex.Aliases.Count > 0 ? ex.Aliases[0] : ex.Name;
                    string safeCmd = TacSimContentLoader.FormatSafeExitCommand(candidate);
                    if (!string.IsNullOrEmpty(safeCmd))
                        return safeCmd;
                }

                for (int j = 0; j < ex.Aliases.Count; j++)
                {
                    string al = ex.Aliases[j];
                    if (string.Equals(al, "ceres", StringComparison.OrdinalIgnoreCase) ||
                        string.Equals(al, "freeport", StringComparison.OrdinalIgnoreCase))
                    {
                        string safeCmd = TacSimContentLoader.FormatSafeExitCommand(al);
                        if (!string.IsNullOrEmpty(safeCmd))
                            return safeCmd;
                    }
                }
            }
            return null;
        }

        private void HandleServerNarrative(MushNarrativeEvent nar)
        {
            if (!string.IsNullOrEmpty(nar.Text))
            {
                // Review B-29: Never synthesize clickable offer chips from player say, page, pose, or ooc lines.
                // Only accept server-signed HMAC offers spoken by a verified room NPC.
                bool isDirectSpeech = string.Equals(nar.Kind, "say", StringComparison.OrdinalIgnoreCase) ||
                                      string.Equals(nar.Kind, "emit", StringComparison.OrdinalIgnoreCase);
                bool isVerifiedNpc = nar.Actor != null &&
                                     !string.IsNullOrEmpty(nar.Actor.Id) &&
                                     _lastRoomView != null &&
                                     _lastRoomView.NpcIds != null &&
                                     _lastRoomView.NpcIds.Contains(nar.Actor.Id);
                if (isDirectSpeech && isVerifiedNpc)
                    Hud.ObserveChatOfferLine(nar.Text, nar.Actor.Name, signedOnly: true);
                // The server tells the whole hull of a contact and of the picket's hail as narration that names
                // no actor.
                if (nar.Kind == "emit" && nar.Actor == null &&
                    TacSimSpaceCombatTactics.TryParsePicketEvent(nar.Text, out var picketEv))
                    DispatchSpaceCombatEventFeedback(picketEv);
            }

            bool wasSanitized = TacSimUiCommandSanitizer.TrySanitizeChatProse(nar.Text, out string cleanPlain);
            string speaker = nar.Actor != null ? MushProtocol.EscapeUnityRichText(nar.Actor.Name) : "";
            string body = wasSanitized
                ? MushProtocol.EscapeUnityRichText(cleanPlain)
                : (!string.IsNullOrEmpty(nar.RichMarkup) ? nar.RichMarkup : MushProtocol.EscapeUnityRichText(nar.Text));
            string formatted = nar.Kind == "say" && !string.IsNullOrEmpty(speaker)
                ? $"<b>{speaker}</b> says, \"{body}\""
                : (!string.IsNullOrEmpty(speaker) ? $"<b>{speaker}</b> {body}" : body);

            Hud.AppendLogLine(formatted);
            if (Hud.IsModalOpen)
                Hud.AppendModalResponseLine(formatted, playerText: true);

            if (nar.Actor != null)
            {
                string bubbleText = wasSanitized ? cleanPlain : nar.Text;
                if (_isAboardShip)
                    ShipInterior?.ShowActorSpeech(nar.Actor.Id, nar.Actor.Name, bubbleText);
                else
                    StationWorld?.ShowActorSpeech(nar.Actor.Id, nar.Actor.Name, bubbleText);
            }

            // Event-driven live roster/berth refresh when another pilot acts in Simulator Lobby, Berth Gallery,
            // or while a station modal is open (debounced >= 0.6s so room chatter never floods `port.trade`).
            if (!_isAboardShip && _ws != null && _ws.IsConnected && _ws.HasAdvertisedPanel("port.trade"))
            {
                bool inLiveRosterRoom =
                    string.Equals(_serverStationRoomEntry, "room.simulator_lobby", StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrEmpty(_serverStationRoomEntry) &&
                     _serverStationRoomEntry.IndexOf("berth_gallery", StringComparison.OrdinalIgnoreCase) >= 0);
                if ((inLiveRosterRoom || (Hud != null && Hud.IsModalOpen)) &&
                    (Time.unscaledTime - _lastAutoTradeRefreshAt) >= 0.6f)
                {
                    _lastAutoTradeRefreshAt = Time.unscaledTime;
                    _ws.SendPanelSubscribe("port.trade");
                }
            }
        }

        private void HandleServerChannel(MushChannelEvent ch)
        {
            string safeChan = MushProtocol.EscapeUnityRichText(ch.Channel);
            string safeSpeaker = MushProtocol.EscapeUnityRichText(ch.Actor?.Name ?? string.Empty);
            string body = !string.IsNullOrEmpty(ch.RichMarkup) ? ch.RichMarkup : MushProtocol.EscapeUnityRichText(ch.Text);
            Hud.AppendLogLine($"<color=#77DDAA>[{safeChan}]</color> {safeSpeaker}: {body}");
            Hud.SocialModal?.IngestChannelMessage(ch);
        }

        private void HandleServerComposing(MushComposingEvent comp)
        {
            if (comp?.Actor == null) return;
            if (_ws?.ActiveCharacter != null && comp.Actor.Id == _ws.ActiveCharacter.Id) return;
            if (_isAboardShip)
                ShipInterior?.SetActorComposing(comp.Actor.Id, comp.Actor.Name, comp.Active);
            else
                StationWorld?.SetActorComposing(comp.Actor.Id, comp.Actor.Name, comp.Active);
        }

        private void ClearAllBatchQueues()
        {
            _coordinatorBatchQueue.Clear();
            Hud?.BatchQueue.Clear();
            Hud?.EconomyPanels?.BatchQueue.Clear();
            Hud?.GroundChart?.BatchQueue.Clear();
            Hud?.InventoryModal?.BatchQueue.Clear();
        }

        private void TickBatchQueueWatchdogs(float unscaledNow)
        {
            _coordinatorBatchQueue.TickWatchdog(unscaledNow);
            Hud?.BatchQueue.TickWatchdog(unscaledNow);
            Hud?.EconomyPanels?.BatchQueue.TickWatchdog(unscaledNow);
            Hud?.GroundChart?.BatchQueue.TickWatchdog(unscaledNow);
            Hud?.InventoryModal?.BatchQueue.TickWatchdog(unscaledNow);
        }

        private void NotifyBatchQueues(string plainLine, bool isError)
        {
            if (string.IsNullOrWhiteSpace(plainLine)) return;
            _coordinatorBatchQueue.ObserveServerLine(plainLine, isError);
            Hud?.BatchQueue.ObserveServerLine(plainLine, isError);
            Hud?.EconomyPanels?.BatchQueue.ObserveServerLine(plainLine, isError);
            Hud?.GroundChart?.BatchQueue.ObserveServerLine(plainLine, isError);
            Hud?.InventoryModal?.BatchQueue.ObserveServerLine(plainLine, isError);
        }

        internal void HandleServerSystemLine(
            string plainLine,
            string richMarkup,
            IReadOnlyList<string> serverOffers = null,
            PlayerText playerText = PlayerText.None,
            bool isError = false)
        {
            string trimmedLine = (plainLine ?? string.Empty).Trim();
            bool serverLine = playerText == PlayerText.None;

            // Review B-01: Fence `@mail/read` headers & body (`MAIL: Message ...` .. `----` .. `----`)
            // so arbitrary player-mailed prose can never mutate panel state or synthesize offer chips.
            if (serverLine && RxMailHeaderStart.IsMatch(trimmedLine))
            {
                _mailReadState = MailReadFenceState.Header;
                _inRecapStream = false;
                string mailDisp = !string.IsNullOrEmpty(richMarkup)
                    ? $"<color=#BBD8EE>{richMarkup}</color>"
                    : $"<color=#BBD8EE>{MushProtocol.EscapeUnityRichText(plainLine)}</color>";
                Hud.AppendLogLine(mailDisp);
                if (Hud.IsModalOpen) Hud.AppendModalResponseLine(mailDisp, playerText: true);
                Hud.SocialModal?.AppendMailReaderLineOnly(plainLine, richMarkup);
                return;
            }
            if (_mailReadState == MailReadFenceState.Header)
            {
                if (trimmedLine == "----")
                {
                    _mailReadState = MailReadFenceState.Body;
                    Hud.SocialModal?.AppendMailReaderLineOnly(plainLine, richMarkup);
                    Hud.AppendLogLine($"<color=#BBD8EE>{MushProtocol.EscapeUnityRichText(plainLine)}</color>");
                    return;
                }
                if (RxMailHeaderField.IsMatch(trimmedLine) || string.IsNullOrEmpty(trimmedLine))
                {
                    Hud.SocialModal?.AppendMailReaderLineOnly(plainLine, richMarkup);
                    Hud.AppendLogLine($"<color=#BBD8EE>{MushProtocol.EscapeUnityRichText(plainLine)}</color>");
                    return;
                }
                _mailReadState = MailReadFenceState.Idle;
            }
            else if (_mailReadState == MailReadFenceState.Body)
            {
                // The body can hold its own "----"; only the server's closes it.
                if (serverLine && trimmedLine == "----")
                    _mailReadState = MailReadFenceState.Idle;
                string bodyDisp = !string.IsNullOrEmpty(richMarkup)
                    ? $"<color=#BBD8EE>{richMarkup}</color>"
                    : $"<color=#BBD8EE>{MushProtocol.EscapeUnityRichText(plainLine)}</color>";
                Hud.AppendLogLine(bodyDisp);
                if (Hud.IsModalOpen) Hud.AppendModalResponseLine(bodyDisp, playerText: true);
                Hud.SocialModal?.AppendMailReaderLineOnly(plainLine, richMarkup);
                return;
            }

            // Review B-01: Fence `+recap` replays (`Recap of ... (scene #N)` + indented lines) so
            // replayed player emits go ONLY to `SceneIntelModal` when pending and never to any other panel.
            if (serverLine && RxRecapHeader.IsMatch(trimmedLine))
            {
                _inRecapStream = true;
                bool recapAllowed = TryGetPendingParser("sceneNpcIntel", out bool recapSilent);
                bool recapConsumed = recapAllowed && (Hud.SceneIntelModal?.IngestRecapLineOnly(plainLine) ?? false);
                bool suppressRecap = recapConsumed && recapSilent && !TacSimUiCommandSanitizer.ShouldAlwaysShowInComms(plainLine);
                string recapDisp = !string.IsNullOrEmpty(richMarkup)
                    ? $"<color=#BBD8EE>{richMarkup}</color>"
                    : $"<color=#BBD8EE>{MushProtocol.EscapeUnityRichText(plainLine)}</color>";
                if (!suppressRecap) Hud.AppendLogLine(recapDisp);
                if (Hud.IsModalOpen) Hud.AppendModalResponseLine(recapDisp, playerText: true);
                return;
            }
            if (_inRecapStream)
            {
                if ((plainLine != null && plainLine.StartsWith("  ", StringComparison.Ordinal)) || string.IsNullOrEmpty(trimmedLine))
                {
                    bool recapAllowed = TryGetPendingParser("sceneNpcIntel", out bool recapSilent);
                    bool recapConsumed = recapAllowed && (Hud.SceneIntelModal?.IngestRecapLineOnly(plainLine) ?? false);
                    bool suppressRecap = recapConsumed && recapSilent && !TacSimUiCommandSanitizer.ShouldAlwaysShowInComms(plainLine);
                    string recapDisp = !string.IsNullOrEmpty(richMarkup)
                        ? $"<color=#BBD8EE>{richMarkup}</color>"
                        : $"<color=#BBD8EE>{MushProtocol.EscapeUnityRichText(plainLine)}</color>";
                    if (!suppressRecap) Hud.AppendLogLine(recapDisp);
                    if (Hud.IsModalOpen) Hud.AppendModalResponseLine(recapDisp, playerText: true);
                    return;
                }
                _inRecapStream = false;
            }

            // Another person's words are shown and nothing is read from them.
            if (playerText == PlayerText.Whole)
            {
                string theirDisp = !string.IsNullOrEmpty(richMarkup)
                    ? $"<color=#BBD8EE>{richMarkup}</color>"
                    : $"<color=#BBD8EE>{MushProtocol.EscapeUnityRichText(plainLine)}</color>";
                Hud.AppendLogLine(theirDisp);
                if (Hud.IsModalOpen) Hud.AppendModalResponseLine(theirDisp, playerText: true);
                if (_isAboardShip) ShipInterior?.UpdateGaugeText(plainLine);
                else StationWorld?.AppendBoardLine(plainLine);
                return;
            }

            // No desk reads a help page. The open trade terminal shows it in a view of its own.
            if (serverLine && Hud.TryShowTradeHelp(plainLine))
            {
                Hud.AppendLogLine(!string.IsNullOrEmpty(richMarkup)
                    ? $"<color=#BBD8EE>{richMarkup}</color>"
                    : $"<color=#BBD8EE>{MushProtocol.EscapeUnityRichText(plainLine)}</color>");
                return;
            }

            bool allowSquad = TryGetPendingParser("squadAndLog", out bool silentSquad);
            bool allowQuarters = TryGetPendingParser("quartersAndRelay", out bool silentQuarters);
            bool allowTravel = TryGetPendingParser("travelSeatsOrders", out bool silentTravel);
            bool allowRfm = TryGetPendingParser("relayFoundryMuster", out bool silentRfm);
            bool allowWorld = TryGetPendingParser("worldAffairs", out bool silentWorld);
            bool allowComp = TryGetPendingParser("compliance", out bool silentComp);
            bool allowSceneIntel = TryGetPendingParser("sceneNpcIntel", out bool silentSceneIntel);
            bool allowFieldRigs = TryGetPendingParser("fieldRigs", out bool silentFieldRigs);
            bool allowBuild = TryGetPendingParser("siteBuilder", out bool silentBuild);
            bool allowSimHist = TryGetPendingParser("simHistory", out bool silentSimHist);
            bool allowQuests = TryGetPendingParser("quests", out bool silentQuests);
            bool allowTradeMarket = TryGetPendingParser("tradeMarket", out bool silentTradeMarket);
            bool allowSailingOrders = TryGetPendingParser("sailingOrders", out bool silentSailingOrders);
            bool allowCoopCredit = TryGetPendingParser("coopCredit", out bool silentCoopCredit);
            bool allowMiningClaims = TryGetPendingParser("miningClaims", out bool silentMiningClaims);

            // Review B-162: Always admit unsolicited server `+field` / friendly-fire void pushes
            // even outside a pending query window, and never suppress them from Comms.
            bool isUnsolicitedFieldPush = serverLine && TacSimFieldAndRigsState.IsUnsolicitedFieldPushLine(trimmedLine);

            // A line the server opens and a person's words close still fills the panels that list such words
            // (notes, tickets, recaps, intel, ship orders); their rows are told by those opening words.
            if (!serverLine)
                allowQuarters = allowRfm = allowWorld = allowFieldRigs = allowBuild = allowSimHist = allowQuests = false;

            // Review B-189: Only suppress when the SPECIFIC family that consumed the line is silent.
            bool consumedBySilentQuery = false;
            bool consumedByPlayerAuthored = !serverLine;
            if (Hud.SocialModal != null)
            {
                Hud.SocialModal.IngestSystemLineScoped(
                    plainLine, richMarkup,
                    allowSquad, silentSquad,
                    allowQuarters, silentQuarters,
                    allowTravel, silentTravel,
                    allowRfm, silentRfm,
                    out bool socialSilent,
                    out bool socialPlayerAuthored);
                if (socialSilent) consumedBySilentQuery = true;
                if (socialPlayerAuthored) consumedByPlayerAuthored = true;
            }
            if (allowQuests && Hud.QuestJournal != null)
            {
                bool qConsumed = Hud.QuestJournal.IngestServerOutput(plainLine, richMarkup);
                if (qConsumed && silentQuests) consumedBySilentQuery = true;
            }
            if (Hud.SceneIntelModal != null)
            {
                Hud.SceneIntelModal.IngestServerOutputScoped(
                    plainLine, richMarkup,
                    allowWorld, silentWorld,
                    allowComp, silentComp,
                    allowSceneIntel, silentSceneIntel,
                    allowFieldRigs || isUnsolicitedFieldPush, allowFieldRigs && silentFieldRigs && !isUnsolicitedFieldPush,
                    allowBuild, silentBuild,
                    out bool sceneSilent,
                    out bool scenePlayerAuthored);
                if (sceneSilent) consumedBySilentQuery = true;
                if (scenePlayerAuthored) consumedByPlayerAuthored = true;
            }
            if (allowSimHist && Hud.Overlays != null)
            {
                bool shConsumed = Hud.Overlays.IngestSimHistoryOutput(plainLine);
                if (shConsumed && silentSimHist) consumedBySilentQuery = true;
            }

            // Review B-165: Player-authored Sys lines consumed by `+jobs`/`+job`, `+notes`, `+party`,
            // or `+intel` must never feed batch queues, or space/trade regexes.
            if (!consumedByPlayerAuthored && !string.IsNullOrEmpty(plainLine))
            {
                // Review B-150 / B-151 / B-152 / B-155: Drive all commit-paced batch queues centrally
                // from authoritative server sys/error lines (never from local echoes or UI refreshes).
                NotifyBatchQueues(trimmedLine, isError);
            }

            bool prevUnderWayNar = TradeState != null && TradeState.HasActiveVoyage;
            bool prevDockedNar = _hullIsDocked;
            List<string> tradeFollowUps = null;
            bool tradeMutated = false;
            if (!consumedByPlayerAuthored && TradeState != null)
            {
                tradeMutated = TradeState.IngestServerLineScoped(
                    plainLine, Time.time,
                    allowMarket: allowTradeMarket,
                    allowShipAndSailing: allowSailingOrders,
                    allowCoopCredit: allowCoopCredit,
                    allowMiningClaims: allowMiningClaims,
                    out tradeFollowUps,
                    out bool cMarket,
                    out bool cSailing,
                    out bool cCoop,
                    out bool cMining);
                if ((cMarket && silentTradeMarket) ||
                    (cSailing && silentSailingOrders) ||
                    (cCoop && silentCoopCredit) ||
                    (cMining && silentMiningClaims))
                {
                    consumedBySilentQuery = true;
                }
            }

            // Review B-163: Also suppress silent Trade Terminal modal query echoes (e.g. `+works`,
            // `+yard`, `+market/jobs`, `+market/orders`, `+debts`, `+bay`, `+core`) while a silent
            // `tradeMarket` query is pending and the modal is open, without hiding unrelated room notices.
            if (!consumedBySilentQuery && allowTradeMarket && silentTradeMarket && Hud.IsModalOpen &&
                (IsLikelySilentTradeModalReplyLine(trimmedLine) ||
                 (plainLine != null && plainLine.StartsWith("  ", StringComparison.Ordinal))))
            {
                consumedBySilentQuery = true;
            }

            // A listing puts its commands on its own cards. Rows of them would push the offer the player was
            // just made out of the chip bar.
            if (!consumedByPlayerAuthored && !string.IsNullOrEmpty(plainLine))
            {
                bool listed = consumedBySilentQuery || TacSimEconomyParsers.IsJobListingLine(plainLine);
                Hud.ObserveChatOfferLine(plainLine, null, signedOnly: false, serverOffers: listed ? null : serverOffers);
            }

            bool wasSanitized = TacSimUiCommandSanitizer.TrySanitizeChatProse(plainLine, out string cleanPlain);
            string display = wasSanitized
                ? $"<color=#BBD8EE>{MushProtocol.EscapeUnityRichText(cleanPlain)}</color>"
                : (!string.IsNullOrEmpty(richMarkup)
                    ? $"<color=#BBD8EE>{richMarkup}</color>"
                    : $"<color=#BBD8EE>{MushProtocol.EscapeUnityRichText(plainLine)}</color>");

            // Review B-25 & B-190: Hide ONLY lines actively consumed by a pending silent query; never swallow
            // unrelated arrivals, combat events, or server flood/queue refusals.
            bool suppressCommsSpam = consumedBySilentQuery &&
                !TacSimUiCommandSanitizer.ShouldAlwaysShowInComms(plainLine);
            if (!suppressCommsSpam)
                Hud.AppendLogLine(display);
            if (Hud.IsModalOpen)
                Hud.AppendModalResponseLine(
                    display,
                    playerText: consumedByPlayerAuthored,
                    serverOffers: serverOffers,
                    tabLine: serverLine ? null : TacSim.UI.TacSimEconomyParsers.EnvelopeRowWithoutPayload(plainLine));

            // Trigger surface/orbital action VFX and space sys telemetry only for non-player-authored lines.
            if (!consumedByPlayerAuthored && !string.IsNullOrEmpty(plainLine))
            {
                if (SurfaceStage != null && SurfaceStage.IsExcursionActive)
                {
                    if (plainLine.IndexOf("sounding", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        plainLine.IndexOf("refused", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        SurfaceStage.TriggerScanPulseVfx(seismicSounding: true);
                        if (Audio != null) Audio.PlayRadarScanPing();
                        Hud?.FloatingCallouts?.ShowCallout("SEISMIC SOUNDING PULSE", new Color(1f, 0.78f, 0.28f, 1f));
                    }
                    else if (plainLine.IndexOf("scan", StringComparison.OrdinalIgnoreCase) >= 0 &&
                             plainLine.IndexOf("field", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        SurfaceStage.TriggerScanPulseVfx(seismicSounding: false);
                        if (Audio != null) Audio.PlayRadarScanPing();
                        Hud?.FloatingCallouts?.ShowCallout("SURFACE RADAR SWEEP", new Color(0.32f, 0.94f, 1f, 1f));
                    }
                    else if (plainLine.IndexOf("mining cycle", StringComparison.OrdinalIgnoreCase) >= 0 ||
                             plainLine.IndexOf("hopper", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        SurfaceStage.TriggerDrillVfx(3.0f);
                        Hud?.FloatingCallouts?.ShowCallout("CORE DRILL EXTRACTING ORE", new Color(0.35f, 1f, 0.62f, 1f));
                    }
                }

                // Review B-164: Scope bridge seat updates to the active local character name.
                Hud?.Overlays?.ObserveSpaceSysLine(plainLine, _ws?.ActiveCharacter?.Name);
                // The line may have begun or ended free flight.
                if (SpaceStage != null)
                    Hud?.UpdateHelmStatus(SpaceStage.ThrottlePermille, SpaceStage.EmconPosture, SpaceStage);
                if (TacSimSpaceCombatTactics.TryParseSpaceCombatEvent(plainLine, out var spaceEv))
                {
                    DispatchSpaceCombatEventFeedback(spaceEv);
                }
            }

            if (_isAboardShip) ShipInterior?.UpdateGaugeText(plainLine);
            else StationWorld?.AppendBoardLine(plainLine);

            if (tradeMutated && tradeFollowUps != null && _ws != null && _ws.IsConnected)
            {
                for (int i = 0; i < tradeFollowUps.Count; i++)
                {
                    string nextCmd = tradeFollowUps[i];
                    if (nextCmd == "ui:refresh_trade")
                    {
                        RequestPortTradeRefresh();
                        continue;
                    }
                    _ws.SendLine(nextCmd);
                }
            }
            if (!consumedByPlayerAuthored && TradeState != null)
            {
                bool nowUnderWayNar = TradeState.HasActiveVoyage;
                if (nowUnderWayNar != prevUnderWayNar)
                {
                    _hullIsDocked = !nowUnderWayNar;
                    HandleVoyageTransition(prevDockedNar, _hullIsDocked, prevUnderWayNar, nowUnderWayNar, allowCinematic: true);
                }
            }
        }

        public void ApplyServerAvatarPanel(JsonNode data)
        {
            if (data == null || !data.IsObject) return;
            string selfId = data.Str("self_id", ActiveAvatarCharacterKey);
            if (!string.IsNullOrEmpty(selfId))
            {
                // A reconnect of the same character leaves an edit in the box.
                if (selfId != _pendingAvatarCharacterKey) Hud?.CharacterSheet?.ClearLookParts();
                _pendingAvatarCharacterKey = selfId;
            }

            // What people read of the player. A change brings the part that changed.
            if (data.ContainsKey("self_line")) Hud?.CharacterSheet?.SetLookLine(data.Str("self_line", null));
            if (data.ContainsKey("self_description")) Hud?.CharacterSheet?.SetOwnDescription(data.Str("self_description", null));

            if (data.ContainsKey("self_avatar"))
            {
                var selfNode = data["self_avatar"];
                string selfSpec = (selfNode != null && !selfNode.IsNull) ? selfNode.AsString(string.Empty) : string.Empty;
                if (!string.IsNullOrEmpty(selfSpec) && TacSimAvatarProfile.TryParse(selfSpec, out var parsedSelf))
                    AdoptOwnAvatar(parsedSelf, selfId);
                else
                    AnswerNoStoredAvatar(selfId);
            }

            var avatarsMap = data["avatars"]?.AsObject();
            if (avatarsMap != null)
            {
                var seenRemoteIds = new HashSet<string>(StringComparer.Ordinal);
                foreach (var kv in avatarsMap)
                {
                    if (string.IsNullOrEmpty(kv.Key)) continue;
                    string spec = (kv.Value != null && !kv.Value.IsNull) ? kv.Value.AsString(string.Empty) : string.Empty;
                    TacSimAvatarProfile parsed = null;
                    if (!string.IsNullOrEmpty(spec))
                        TacSimAvatarProfile.TryParse(spec, out parsed);
                    if (!string.IsNullOrEmpty(selfId) && string.Equals(kv.Key, selfId, StringComparison.Ordinal))
                    {
                        if (parsed != null) AdoptOwnAvatar(parsed, selfId);
                        continue;
                    }
                    if (parsed != null)
                        seenRemoteIds.Add(kv.Key);
                    StationWorld?.ApplyRemoteAvatar(kv.Key, parsed);
                    ShipInterior?.ApplyRemoteAvatar(kv.Key, parsed);
                }
                // Review B-38: Remove stale remote avatars absent from the authoritative room keyframe.
                StationWorld?.ReconcileRemoteAvatars(seenRemoteIds);
                ShipInterior?.ReconcileRemoteAvatars(seenRemoteIds);
            }

            // Live Delta: updates map (`{ "#id": "v1:..." | null }`)
            var updatesMap = data["updates"]?.AsObject();
            if (updatesMap != null)
            {
                foreach (var kv in updatesMap)
                {
                    if (string.IsNullOrEmpty(kv.Key)) continue;
                    string spec = (kv.Value != null && !kv.Value.IsNull) ? kv.Value.AsString(string.Empty) : string.Empty;
                    TacSimAvatarProfile parsed = null;
                    if (!string.IsNullOrEmpty(spec))
                        TacSimAvatarProfile.TryParse(spec, out parsed);
                    if (!string.IsNullOrEmpty(selfId) && string.Equals(kv.Key, selfId, StringComparison.Ordinal))
                    {
                        AdoptOwnAvatar(parsed, selfId);
                        continue;
                    }
                    StationWorld?.ApplyRemoteAvatar(kv.Key, parsed);
                    ShipInterior?.ApplyRemoteAvatar(kv.Key, parsed);
                }
            }
        }

        private void HandleServerPanelUpdated(string feed, JsonNode data)
        {
            switch (feed)
            {
                case "tacsim.content":
                    _contentSync?.HandleWebSocketContentPanel(_ws, data, Time.realtimeSinceStartup);
                    break;
                case "mail":
                    Hud?.SocialModal?.ApplyMailPanel(data);
                    break;
                case "comsys":
                    Hud?.SocialModal?.ApplyComsysPanel(data);
                    break;
                case "commands.list":
                    Hud?.CommandPalette?.ApplyServerCommandsList(data);
                    break;
                case "narrative":
                    Hud?.ApplyNarrativeBacklog(data);
                    break;
                case "npc.thinking":
                    if (data != null && data.IsObject)
                    {
                        string npcId = data.Str("npc", string.Empty);
                        string npcName = data.Str("name", string.Empty);
                        bool active = data.Bool("active", false);
                        if (_isAboardShip)
                            ShipInterior?.SetActorThinking(npcId, npcName, active);
                        else
                            StationWorld?.SetActorThinking(npcId, npcName, active);
                        Hud?.SetNpcModalThinking(npcName, active);
                        Hud?.SetRoomNpcThinking(npcName, active);
                    }
                    break;
                case "scenes":
                    if (Hud?.SceneIntelModal != null)
                    {
                        if (_ws?.ActiveCharacter != null)
                            Hud.SceneIntelModal.SetLocalCharacter(_ws.ActiveCharacter.Id, _ws.ActiveCharacter.Name);
                        Hud.SceneIntelModal.ApplyScenesPanel(data);
                    }
                    break;
                case "tactics.contacts":
                    Hud?.SceneIntelModal?.ApplySignalContactsPanel(data);
                    break;
                case "tacsim.quests":
                {
                    var qp = MushProtocol.ParseQuestsPanel(data);
                    if (qp != null)
                    {
                        Hud?.QuestJournal?.ApplyQuestsPanel(qp);
                        StationWorld?.RefreshQuestMarkersForRecoveryState(IsStep6RigRecoveryRequired());
                        SyncMinimapQuestObjective();
                        SyncQuestDestinationToBridgeHolo();
                    }
                    break;
                }
                case "tacsim.marks":
                    if (data != null && data.IsObject && Hud?.QuestJournal != null)
                    {
                        Hud.QuestJournal.ApplyMarks(data.Str("room_id", string.Empty), MushProtocol.ParseQuestMarkers(data["marks"]));
                        StationWorld?.ApplyQuestMarkers(Hud.QuestJournal.RoomMarkers, IsStep6RigRecoveryRequired());
                        SyncMinimapQuestObjective();
                    }
                    break;
                case "tacsim.avatar":
                    ApplyServerAvatarPanel(data);
                    break;
                case "port.trade":
                {
                    bool append = IsFurtherTradePage(data);
                    bool prevUnderWayFeed = TradeState != null && TradeState.HasActiveVoyage;
                    bool prevDockedFeed = _hullIsDocked;
                    TradeState?.ApplyPortTradeFeed(data, appendPage: append);
                    if (_ws != null && _ws.HasAdvertisedPanel("sky.chart") && TradeState != null && TradeState.WantsSkyChart(_lastRoomView?.Id))
                        _ws.SendPanelSubscribe("sky.chart");
                    if (TradeState != null && TradeState.LastTradeDeltas != null && TradeState.LastTradeDeltas.Count > 0 && !append)
                    {
                        bool hasCreditOrCargoDelta = false;
                        for (int di = 0; di < TradeState.LastTradeDeltas.Count; di++)
                        {
                            var dk = TradeState.LastTradeDeltas[di].Kind;
                            if (dk == TradeStateDeltaKind.Credits || dk == TradeStateDeltaKind.Cargo)
                            {
                                hasCreditOrCargoDelta = true;
                                break;
                            }
                        }
                        if (hasCreditOrCargoDelta)
                            Audio?.PlayMarketChime();
                    }
                    if (TradeState != null && TradeState.HasAuthoritativeBerthFeed && StationWorld != null)
                        StationWorld.ApplyBerthDockedHulls(TradeState.BerthDockedHulls);
                    if (TradeState != null)
                    {
                        bool nowUnderWayFeed = TradeState.HasActiveVoyage;
                        if (nowUnderWayFeed != prevUnderWayFeed)
                        {
                            _hullIsDocked = !nowUnderWayFeed;
                            HandleVoyageTransition(prevDockedFeed, _hullIsDocked, prevUnderWayFeed, nowUnderWayFeed, allowCinematic: !_awaitingInitialRoomSync);
                        }
                    }

                    if (TradeState != null &&
                        TradeState.TryResolvePendingQuoteFromFeed(data, Time.time, out string acceptCmd, out string priceWarn))
                    {
                        if (!string.IsNullOrEmpty(acceptCmd) && _ws != null && _ws.IsConnected)
                        {
                            if (Audio != null) Audio.PlayMarketChime();
                            Hud.AppendLogLine($"<color=#66EEAA>[QUOTE VERIFIED]</color> {MushProtocol.EscapeUnityRichText(acceptCmd)}");
                            _ws.SendLine(acceptCmd);
                            _ws.SendPanelSubscribe("port.trade");
                        }
                        else if (!string.IsNullOrEmpty(priceWarn))
                        {
                            string safeWarn = MushProtocol.EscapeUnityRichText(priceWarn);
                            Hud.AppendLogLine($"<color=#FFBB55>[PRICE MOVED]</color> {safeWarn}");
                            if (Hud.IsModalOpen)
                                Hud.AppendModalResponseLine($"<color=#FFBB55>{safeWarn}</color>");
                        }
                    }
                    if (data != null && data.IsObject && data["simulator"].IsObject && ArenaStage != null)
                        ApplySimulatorTradeRoster(data["simulator"]);
                    break;
                }
                case "sky.chart":
                {
                    var chart = TacSimSolarChartFrame.FromJson(data);
                    if (chart != null)
                    {
                        TradeState?.ObserveSkyChart(chart);
                        Hud?.SolarMap?.ApplyChartFrame(chart);
                        ShipInterior?.ApplySolarChartFrame(chart);
                        Hud?.QuestJournal?.RefreshForChartUpdate();
                        if (Hud?.CharacterSheet != null && Hud.CharacterSheet.IsOpen)
                            Hud.CharacterSheet.RefreshContents();
                        if (Hud?.OpsDirectory != null && Hud.OpsDirectory.IsOpen)
                            Hud.OpsDirectory.RefreshModalContents();
                        Hud?.RefreshTradeTerminal();
                    }
                    else if (data != null && data.IsObject)
                    {
                        string why = data.Str("title", string.Empty);
                        if (!string.IsNullOrWhiteSpace(why))
                        {
                            Hud?.SolarMap?.ApplyStatusMessage(
                                "SKY CHART UNAVAILABLE",
                                $"<b>Server sky.chart status:</b> {MushProtocol.EscapeUnityRichText(why)}");
                        }
                    }
                    break;
                }
                case "body.ground":
                    Hud?.GroundChart?.ApplyGroundFrame(data);
                    break;
                case "space.holotank":
                {
                    int prevTorps = SpaceStage.IncomingTorpedoCount;
                    ShipInterior.PopulateHoloBlips(data);
                    SpaceStage.ApplyHolotankFeed(data);
                    if (SpaceStage.IncomingTorpedoCount > prevTorps)
                    {
                        Audio?.PlayRedAlertKlaxon();
                        Hud?.FloatingCallouts?.ShowCallout(
                            $"INCOMING TORPEDO ({SpaceStage.IncomingTorpedoCount})",
                            new Color(1f, 0.30f, 0.22f, 1f),
                            2.2f);
                    }
                    RefreshOrbitalReadout();
                    Hud?.UpdateHelmStatus(SpaceStage.ThrottlePermille, SpaceStage.EmconPosture, SpaceStage);
                    break;
                }
                case "space.cockpit":
                    SpaceStage.ApplyCockpitFeed(data);
                    // Review B-92: Clear stale `+mine/ping` rock assays when switching/leaving orbital clusters.
                    TradeState?.ReconcileOrbitalCluster(SpaceStage.AuthoritativeMiningClusterId, SpaceStage.HasClusterMiningTelemetry);
                    ShipInterior?.SetHoloHullWrecked(SpaceStage.IsHullWrecked);
                    if (data != null && data.ContainsKey("free_flight"))
                        Hud?.Overlays?.ObserveSpaceFreeFlight(data.Bool("free_flight", false));
                    Hud.UpdateHelmStatus(SpaceStage.ThrottlePermille, SpaceStage.EmconPosture, SpaceStage);
                    RefreshOrbitalReadout();
                    break;
                case "space.docking":
                    HandleDockingPanelFrame(data);
                    break;
                case "tv.status":
                    Hud?.QuestJournal?.ObserveRigStatus(data);
                    if (SurfaceStage != null)
                    {
                        SurfaceStage.ApplyTvStatusFrame(data);
                        if (SurfaceStage.IsExcursionActive && !SurfaceStage.RigOnGround)
                            ReconcileSurfaceExcursionEnded();
                    }
                    if (_ws != null && _ws.IsConnected && data != null && data.IsObject && !data.Bool("cleared", false))
                    {
                        bool rigActiveOnGround = (SurfaceStage != null && SurfaceStage.RigOnGround) ||
                                                 (data.ContainsKey("seated") && data.Bool("seated", false));
                        if (rigActiveOnGround)
                            SendSiteMapPull(SurfaceStage != null ? SurfaceStage.ActiveOreFamily : "volatiles");
                    }
                    break;
                case "site.map":
                    if (SurfaceStage != null && data != null && data.IsObject && data["rows"].IsArray)
                    {
                        SurfaceStage.ApplySiteMapFrame(data);
                        var youArr = data["you"].AsArray();
                        if (!SurfaceStage.IsExcursionActive && SurfaceStage.RigOnGround && youArr != null && youArr.Count >= 2)
                            EnterPlanetarySurfaceStage();
                        else if (SurfaceStage.IsExcursionActive && (!SurfaceStage.RigOnGround || youArr == null || youArr.Count < 2))
                            ReconcileSurfaceExcursionEnded();
                    }
                    break;
                case "arena.map":
                    if (ArenaStage != null)
                    {
                        ArenaStage.ApplyLiveArenaMap(data);
                        if (ArenaStage.IsStageVisible)
                            BindCameraToArenaRig();
                    }
                    break;
                case "arena.replay":
                    if (ArenaStage != null)
                    {
                        ArenaStage.HandleReplayPanelFrame(data);
                        if (ArenaStage.IsReplayModeActive)
                        {
                            _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);
                            BindCameraToArenaRig();
                            Hud.UpdateTopBar(
                                $"3D ARENA REPLAY THEATER — MATCH #{ArenaStage.ActiveSpectatorMatchId}",
                                "SPACE: Play/Pause | Left/Right: Keyframe | TAB: Follow Unit | ESC: Exit");
                        }
                    }
                    break;
                case "arena.observer":
                    if (ArenaStage != null)
                    {
                        ArenaStage.HandleObserverPanelFrame(data);
                        if (ArenaStage.IsLiveObserverActive)
                        {
                            _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);
                            BindCameraToArenaRig();
                            Hud.UpdateTopBar(
                                $"3D ARENA LIVE OBSERVER — MATCH #{ArenaStage.ActiveSpectatorMatchId}",
                                "LIVE 1 Hz STAFF FEED | TAB: Follow Unit | V: Cupola | ESC: Stop Watch");
                        }
                    }
                    break;
                case "arena.cockpit":
                    if (ArenaStage != null)
                    {
                        bool wasActive = ArenaStage.IsArenaActive;
                        ArenaStage.ApplyLiveCockpitFrame(data);
                        if (ArenaStage.IsArenaActive)
                        {
                            Hud?.Overlays?.ShowArenaLobbyModal(false);
                            _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);
                            BindCameraToArenaRig();
                            string arenaTitle = (_isAboardShip || ArenaStage.IsShipSimBay)
                                ? $"ONBOARD SIMULATOR — {ArenaStage.State.Callsign} [{ArenaStage.State.Mode.ToUpperInvariant()}]"
                                : $"OOC SIMULATOR ARENA — {ArenaStage.State.Callsign} [{ArenaStage.State.Mode.ToUpperInvariant()}]";
                            string arenaSub = (_isAboardShip || ArenaStage.IsShipSimBay)
                                ? $"ENGINEERING SIM BAY · WASD: Drive | LMB: Lock | SPACE: Fire | EXIT: Step Out"
                                : $"LIVE MATCH #{ArenaStage.State.MatchId} | WASD: Drive | LMB: Lock | SPACE: Fire";
                            Hud.UpdateTopBar(arenaTitle, arenaSub);
                        }
                        else if (wasActive)
                        {
                            _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);
                            CameraRig.SetMode(CameraRigMode.ThirdPersonWalk);
                            if (Player != null) CameraRig.SnapBehindTarget(Player.transform.eulerAngles.y);
                            Audio?.SetSoundscape(_isAboardShip ? AmbientSoundscape.ShipInterior : AmbientSoundscape.StationRing);
                            if (_isAboardShip) RequestPortTradeRefresh();
                        }
                    }
                    break;
                default:
                    if (!string.IsNullOrEmpty(feed))
                    {
                        if (feed.EndsWith(".sheet", StringComparison.Ordinal))
                            Hud?.CharacterSheet?.ApplySheetPanel(data);
                        else if (feed.EndsWith(".vitals", StringComparison.Ordinal))
                            Hud?.CharacterSheet?.ApplyVitalsPanel(feed, data);
                        else if (feed.EndsWith(".unit", StringComparison.Ordinal))
                            Hud?.CharacterSheet?.ApplyUnitChassisPanel(data);
                    }
                    break;
            }
        }

        private void RequestLiveSheetHydration()
        {
            if (_ws == null || !_ws.IsConnected) return;
            foreach (string feed in _ws.AdvertisedPanels)
            {
                if (!string.IsNullOrEmpty(feed) && feed.EndsWith(".sheet", StringComparison.Ordinal))
                {
                    _ws.SendSheetQuery();
                    return;
                }
            }
        }

        private void RequestLiveVitalsAndUnitHydration()
        {
            if (_ws == null || !_ws.IsConnected) return;
            foreach (string feed in _ws.AdvertisedPanels)
            {
                if (string.IsNullOrEmpty(feed)) continue;
                if (feed.EndsWith(".vitals", StringComparison.Ordinal) ||
                    feed.EndsWith(".unit", StringComparison.Ordinal))
                {
                    _ws.SendPanelSubscribe(feed);
                }
            }
        }

        public void HandleDockingPanelFrame(JsonNode data)
        {
            if (SpaceStage == null) return;
            bool isTerminalFrame = data == null || !data.IsObject || data.Bool("closed", false) || data.Bool("refused", false);
            if (isTerminalFrame)
            {
                if (SpaceStage.IsDockingActive)
                    SpaceStage.StartDockingFromFeed(data);
                Hud?.UpdateHelmStatus(SpaceStage.ThrottlePermille, SpaceStage.EmconPosture, SpaceStage);
                return;
            }

            // Server broadcasts `space.docking` to every player aboard the hull (`commands.rs:push_space_panels`).
            // Gate pilot 6-DOF docking mode, bow camera, and walk suspension strictly on whether the local player
            // is actually seated at the bridge helm so unseated passengers keep walking unimpeded.
            bool inVehicleOrArena = (ArenaStage != null && ArenaStage.IsArenaActive) ||
                                    (SurfaceStage != null && SurfaceStage.IsExcursionActive);
            bool seatedAtHelm = !inVehicleOrArena && Player != null && Player.IsSeatedAtHelm;
            if (!seatedAtHelm)
                return;

            SpaceStage.StartDockingFromFeed(data);
            Hud?.UpdateHelmStatus(SpaceStage.ThrottlePermille, SpaceStage.EmconPosture, SpaceStage);
            if (SpaceStage.IsDockingActive)
            {
                CameraRig?.SetMode(CameraRigMode.BowDockingCollar);
                if (Audio != null) Audio.SetSoundscape(AmbientSoundscape.OrbitalSpace);
                _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);
            }
        }

        private void SendSiteMapPull(string family)
        {
            if (_ws == null || !_ws.IsConnected) return;
            var q = JsonNode.NewObject();
            q["view"] = JsonNode.FromString("drive");
            q["rig"] = JsonNode.FromLong(SurfaceStage != null ? SurfaceStage.AddressedRigSlot : 1);
            if (!string.IsNullOrEmpty(family))
                q["family"] = JsonNode.FromString(family);
            _ws.SendPanelSubscribe("site.map", q);
        }

        private void EnterPlanetarySurfaceStage()
        {
            if (SurfaceStage == null) return;
            if (ArenaStage != null && ArenaStage.IsArenaActive)
                ArenaStage.ExitArena();

            SurfaceStage.EnterSurfaceMode();
            _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);
            CameraRig.GroundVehicleTarget = SurfaceStage.RoverTransform;
            CameraRig.GroundCupolaAnchor = SurfaceStage.RoverCupolaAnchor;
            CameraRig.SetMode(CameraRigMode.GroundVehicleChase);
            Hud.Overlays?.SetHelmSeatedVisible(false);
            Hud.UpdateTopBar(
                $"{SurfaceStage.ActiveSiteTitle.ToUpperInvariant()} — SURFACE ROVER RIG {SurfaceStage.AddressedRigSlot}",
                "WASD / LMB Terrain: Drive | RMB + Scroll: Camera | Scan -> Sound -> Core Drill");
        }

        private void ExitPlanetarySurfaceStage()
        {
            if (SurfaceStage == null) return;
            if (!SurfaceStage.RigOnGround)
            {
                ReconcileSurfaceExcursionEnded();
                return;
            }
            ExecutePlayerCommand($"+tv/{SurfaceStage.AddressedRigSlot} recover go");
        }

        private void ReconcileSurfaceExcursionEnded()
        {
            if (SurfaceStage == null) return;
            SurfaceStage.ExitSurfaceMode();
            _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);

            bool seatedAtHelm = Player != null && Player.IsSeatedAtHelm;
            CameraRigMode restoredMode = seatedAtHelm
                ? (_hullIsDocked ? CameraRigMode.ShipBridgeHolo : CameraRigMode.OrbitalExterior)
                : CameraRigMode.ThirdPersonWalk;
            if (CameraRig != null)
            {
                CameraRig.SetMode(restoredMode);
                if (restoredMode == CameraRigMode.ThirdPersonWalk && Player != null)
                    CameraRig.SnapBehindTarget(Player.transform.eulerAngles.y);
            }
            _stageDirector?.ApplySoundscapeForCamera(restoredMode, _isAboardShip);

            if (Hud != null)
            {
                Hud.Overlays?.SetHelmSeatedVisible(seatedAtHelm);
                Hud.UpdateTopBar("RETURNED FROM SURFACE EXCURSION", $"{_currentClockStr} | {_currentHullBadge}");
                if (_isAboardShip && !string.IsNullOrEmpty(_serverShipCompartment))
                    Hud.RefreshContextualQuickActions($"interior:{_serverShipCompartment}", seatedAtHelm);
                else if (!string.IsNullOrEmpty(_serverStationRoomEntry))
                    Hud.RefreshContextualQuickActions(_serverStationRoomEntry, false);
            }
        }

        public bool DispatchQuickMacroForTests(string label, string command)
        {
            if (string.IsNullOrWhiteSpace(command) || MushProtocol.ContainsControlChars(command))
                return false;
            string trimmed = command.Trim();
            string low = trimmed.ToLowerInvariant();

            bool inActiveArena = ArenaStage != null && ArenaStage.IsArenaActive &&
                                 !trimmed.StartsWith("+", StringComparison.Ordinal);
            if (inActiveArena && ArenaStage.State != null && ArenaStage.State.IsWreck)
            {
                bool allowOnWreck =
                    low == "exit" ||
                    low == "status" ||
                    low == "look" ||
                    low == "mind card" ||
                    low == "sim" ||
                    low.StartsWith("sim ", StringComparison.Ordinal) ||
                    low.StartsWith("say ", StringComparison.Ordinal);
                if (!allowOnWreck)
                {
                    Hud?.FloatingCallouts?.ShowCallout("RIG WRECKED — MACRO BLOCKED", new Color(1f, 0.42f, 0.34f, 1f), 1.6f);
                    return false;
                }
            }

            if (SpaceStage != null && SpaceStage.IsHullWrecked &&
                (low.StartsWith("+tac/", StringComparison.Ordinal) || low.StartsWith("+helm/", StringComparison.Ordinal)))
            {
                bool allowSpaceOnWreck =
                    low == "+helm/status" ||
                    low == "+helm/dock abort";
                if (!allowSpaceOnWreck)
                {
                    Hud?.FloatingCallouts?.ShowCallout("HULL WRECKED — MACRO BLOCKED", new Color(1f, 0.42f, 0.34f, 1f), 1.6f);
                    return false;
                }
            }

            if (SpaceStage != null && SpaceStage.IsDockingActive)
            {
                bool blockedDuringDock =
                    low.StartsWith("+helm/thrust", StringComparison.Ordinal) ||
                    low.StartsWith("+helm/approach", StringComparison.Ordinal) ||
                    low.StartsWith("+helm/match", StringComparison.Ordinal) ||
                    low.StartsWith("+helm/heading", StringComparison.Ordinal) ||
                    low.StartsWith("+helm/guidance", StringComparison.Ordinal) ||
                    low.StartsWith("+tac/beam", StringComparison.Ordinal) ||
                    low.StartsWith("+tac/railgun", StringComparison.Ordinal) ||
                    low.StartsWith("+tac/torp", StringComparison.Ordinal) ||
                    low.StartsWith("+tac/lock", StringComparison.Ordinal);
                if (blockedDuringDock)
                {
                    Hud?.FloatingCallouts?.ShowCallout("6-DOF DOCKING ACTIVE — ABORT DOCK FIRST", new Color(1f, 0.78f, 0.32f, 1f), 1.6f);
                    return false;
                }
            }

            if (Audio != null) Audio.PlayUiClick();
            string safeLabel = string.IsNullOrWhiteSpace(label) ? trimmed : label.Trim();
            Hud?.FloatingCallouts?.ShowCallout($"MACRO: {safeLabel.ToUpperInvariant()}", new Color(0.45f, 0.92f, 1f, 1f), 1.5f);
            if (inActiveArena)
                HandleArenaCockpitVerb(trimmed);
            else
                ExecutePlayerCommand(trimmed);
            return true;
        }

        private void HandleArenaCockpitVerb(string verb)
        {
            if (ArenaStage == null) return;
            ArenaStage.ExecuteCockpitAction(verb);
            if (string.Equals(verb?.Trim(), "exit", StringComparison.OrdinalIgnoreCase) && ArenaStage.IsArenaActive)
                ArenaStage.ExitArena();

            if (!ArenaStage.IsArenaActive)
            {
                _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);
                CameraRig.SetMode(CameraRigMode.ThirdPersonWalk);
                if (Player != null) CameraRig.SnapBehindTarget(Player.transform.eulerAngles.y);
                Audio?.SetSoundscape(AmbientSoundscape.StationRing);
                Hud.UpdateTopBar("OOC SIMULATOR POD BAY", $"{_currentClockStr} | {_currentHullBadge}");
            }
        }

        private void HandleArenaCombatNotice(ArenaCombatNotice notice)
        {
            if (notice == null || string.IsNullOrEmpty(notice.Kind)) return;
            string safeDesig = MushProtocol.EscapeUnityRichText(notice.Designator ?? string.Empty);
            string safeSec = MushProtocol.EscapeUnityRichText((notice.Section ?? string.Empty).Replace("_", " ").ToUpperInvariant());
            switch (notice.Kind)
            {
                case "kill":
                    Hud?.TacticalBrackets?.TriggerArenaHitmarker(ArenaHitmarkerKind.Kill);
                    CameraRig?.TriggerCameraShake(0.32f, 0.28f);
                    Audio?.PlayKillConfirmChord();
                    Hud?.FloatingCallouts?.ShowMilestoneBanner(
                        TacSimFloatingCallouts.FormatKillStreakTitle(ArenaStage?.State?.MatchKills ?? 1, safeDesig),
                        new Color(1.0f, 0.30f, 0.20f, 0.96f),
                        3.0f);
                    break;
                case "target_section_lost":
                    Hud?.TacticalBrackets?.TriggerArenaHitmarker(ArenaHitmarkerKind.SectionCrit);
                    Audio?.PlayHitConfirmTick(isCrit: true);
                    Hud?.FloatingCallouts?.ShowCallout(
                        $"{safeDesig} {safeSec} DESTROYED!",
                        new Color(1.0f, 0.74f, 0.18f, 1f), 2.2f);
                    break;
                case "locked":
                    Audio?.PlayTargetLockTone();
                    if (!string.IsNullOrEmpty(safeDesig))
                        Hud?.FloatingCallouts?.ShowCallout($"LOCK ACQUIRED: {safeDesig}", new Color(1.0f, 0.88f, 0.36f, 1f), 1.3f);
                    break;
                case "hit":
                    Hud?.TacticalBrackets?.TriggerArenaHitmarker(ArenaHitmarkerKind.Hit);
                    Audio?.PlayHitConfirmTick(isCrit: false);
                    break;
                case "miss":
                    Hud?.TacticalBrackets?.TriggerArenaHitmarker(ArenaHitmarkerKind.Miss);
                    break;
                case "struck":
                case "struck_spent":
                    Audio?.PlayArmorImpactThud();
                    CameraRig?.TriggerCameraShake(0.24f, 0.18f);
                    Hud?.TacticalBrackets?.TriggerDirectionalDamageArc(string.IsNullOrEmpty(safeSec) ? "FRONT" : safeSec, internalBreach: false);
                    break;
                case "emcon_on":
                    Audio?.PlayRadarScanPing();
                    Hud?.FloatingCallouts?.ShowCallout(
                        notice.DetailRadiusM > 1f ? $"ECM POD ACTIVE ({notice.DetailRadiusM:0}m)" : "ECM POD ACTIVE",
                        new Color(0.80f, 0.54f, 1.0f, 1f), 1.8f);
                    break;
                case "emcon_off":
                    Audio?.PlayUiClick();
                    Hud?.FloatingCallouts?.ShowCallout("EMCON SILENT", new Color(0.54f, 0.82f, 0.96f, 1f), 1.6f);
                    break;
                case "section_lost":
                    Hud?.TacticalBrackets?.TriggerDirectionalDamageArc("INTERNALS", internalBreach: true);
                    CameraRig?.TriggerCameraShake(0.65f, 0.38f);
                    Audio?.PlayRedAlertKlaxon();
                    Hud?.FloatingCallouts?.ShowCallout(
                        $"SECTION LOST: {(string.IsNullOrEmpty(safeSec) ? "HULL" : safeSec)}!",
                        new Color(1.0f, 0.20f, 0.18f, 1f), 2.6f);
                    break;
                case "destroyed":
                    Hud?.TacticalBrackets?.TriggerDirectionalDamageArc("INTERNALS", internalBreach: true);
                    CameraRig?.TriggerCameraShake(0.90f, 0.55f);
                    Audio?.PlayRedAlertKlaxon();
                    Hud?.FloatingCallouts?.ShowCallout("VEHICLE DESTROYED!", new Color(1.0f, 0.18f, 0.16f, 1f), 3.2f);
                    break;
                case "disabled":
                    Audio?.PlayRedAlertKlaxon();
                    Hud?.FloatingCallouts?.ShowCallout("MOBILITY DISABLED!", new Color(1.0f, 0.52f, 0.18f, 1f), 2.4f);
                    break;
                case "refused":
                case "blocked":
                    string reason = !string.IsNullOrEmpty(notice.Refusal) ? notice.Refusal : notice.Cause;
                    if (!string.IsNullOrEmpty(reason))
                        Hud?.FloatingCallouts?.ShowCallout($"ORDER {notice.Kind.ToUpperInvariant()}: {reason.ToUpperInvariant()}", new Color(1.0f, 0.62f, 0.22f, 1f), 1.8f);
                    break;
                case "receiver_degraded":
                    Audio?.PlayRedAlertKlaxon();
                    Hud?.FloatingCallouts?.ShowCallout("ECM JAMMING DETECTED!", new Color(1.0f, 0.72f, 0.22f, 1f), 2.2f);
                    break;
                case "drive_arrived":
                    Audio?.PlayUiClick();
                    Hud?.FloatingCallouts?.ShowCallout("WAYPOINT ARRIVED", new Color(0.32f, 0.96f, 1.0f, 1f), 1.6f);
                    break;
            }
        }

        private void CloseActiveReplayOrObserver()
        {
            if (ArenaStage == null || !ArenaStage.IsSpectatorTheaterActive) return;
            bool wasLive = ArenaStage.IsLiveObserverActive;
            ArenaStage.CloseReplayOrObserver();
            if (wasLive && _ws != null && _ws.IsConnected)
                _ws.SendLine("@arena/watch off");
        }

        private void HandleReplayOrObserverClosed()
        {
            if (ArenaStage != null && ArenaStage.IsArenaActive) return;
            _stageDirector?.SyncFrame(_isAboardShip, Hud != null && Hud.IsTextInputFocused);
            Hud?.ReplayHud?.RefreshView();
            if (CameraRig != null)
            {
                CameraRig.SetMode(CameraRigMode.ThirdPersonWalk);
                if (Player != null) CameraRig.SnapBehindTarget(Player.transform.eulerAngles.y);
            }
            Audio?.SetSoundscape(_isAboardShip ? AmbientSoundscape.ShipInterior : AmbientSoundscape.StationRing);
            if (_lastRoomView != null && !string.IsNullOrEmpty(_lastRoomView.Name))
                Hud?.UpdateTopBar(_lastRoomView.Name.ToUpperInvariant(), $"{_currentClockStr} | {_currentHullBadge}");
            else
                Hud?.UpdateTopBar("OOC SIMULATOR CENTRE", $"{_currentClockStr} | {_currentHullBadge}");
        }

        private void BindCameraToArenaRig()
        {
            if (ArenaStage == null) return;
            Transform target = ArenaStage.IsArenaActive ? ArenaStage.PlayerVehicleTransform : ArenaStage.SpectatorFocusTransform;
            Transform cupola = ArenaStage.IsArenaActive ? ArenaStage.PlayerCupolaAnchor : ArenaStage.SpectatorFocusCupolaAnchor;
            if (target == null) return;
            CameraRig.GroundVehicleTarget = target;
            CameraRig.GroundCupolaAnchor = cupola;
            if (CameraRig.Mode != CameraRigMode.GroundVehicleChase &&
                CameraRig.Mode != CameraRigMode.GroundVehicleCupola &&
                CameraRig.Mode != CameraRigMode.GroundVehicleOverhead)
                CameraRig.SetMode(CameraRigMode.GroundVehicleChase);
        }

        public void ToggleGroundVehicleCameraMode()
        {
            if (CameraRig == null) return;
            if (CameraRig.Mode == CameraRigMode.GroundVehicleChase)
            {
                CameraRig.SetMode(CameraRigMode.GroundVehicleCupola);
                Hud?.FloatingCallouts?.ShowCallout("CAMERA: COMMANDER CUPOLA", new Color(0.56f, 0.92f, 1f, 1f), 1.3f);
            }
            else if (CameraRig.Mode == CameraRigMode.GroundVehicleCupola)
            {
                CameraRig.SetMode(CameraRigMode.GroundVehicleOverhead);
                Hud?.FloatingCallouts?.ShowCallout("CAMERA: TACTICAL OVERHEAD", new Color(0.65f, 0.95f, 0.72f, 1f), 1.3f);
            }
            else
            {
                CameraRig.SetMode(CameraRigMode.GroundVehicleChase);
                Hud?.FloatingCallouts?.ShowCallout("CAMERA: CHASE VIEW", new Color(0.75f, 0.90f, 1f, 1f), 1.3f);
            }
            Hud?.Overlays?.UpdateArenaOpticsButton(CameraRig.ArenaOpticsZoomLevel);
            Hud?.ReplayHud?.UpdateOpticsButton(CameraRig.ArenaOpticsZoomLevel);
        }

        public void CycleArenaOpticsZoom()
        {
            if (CameraRig == null) return;
            bool inArenaOrReplay = ActiveStage == TacSimActiveStage.SimulatorArena ||
                                   (ArenaStage != null && ArenaStage.IsSpectatorTheaterActive);
            if (!inArenaOrReplay) return;

            int level = CameraRig.CycleArenaOpticsZoom();
            Audio?.PlayUiClick();
            Hud?.Overlays?.UpdateArenaOpticsButton(level);
            Hud?.ReplayHud?.UpdateOpticsButton(level);
            string label = level == 2
                ? "OPTICS: 4.0x SNIPER ZOOM"
                : (level == 1 ? "OPTICS: 2.5x GUNNER ZOOM" : "OPTICS: 1.0x WIDE VIEW");
            Color col = level > 0 ? new Color(0.36f, 0.96f, 1f, 1f) : new Color(0.75f, 0.90f, 1f, 1f);
            Hud?.FloatingCallouts?.ShowCallout(label, col, 1.2f);
        }

        private void HandlePlayerFootstepStrike(bool isSprinting, bool isStairStep)
        {
            Audio?.PlayFootstep(ActiveStage == TacSimActiveStage.ShipInteriorWalk, isSprinting, isStairStep);
        }

        public void DispatchSpaceCombatEventFeedback(TacSim.Space.SpaceCombatEventItem spaceEv)
        {
            Hud?.Overlays?.AppendSpaceCombatEvent(spaceEv);
            if (SpaceStage == null) return;

            string vfxTarget = !string.IsNullOrEmpty(spaceEv.TargetId) ? spaceEv.TargetId : SpaceStage.LockedContactId;
            if (spaceEv.Kind == "torpedo")
            {
                if (SpaceStage.HasPerceivedContact(vfxTarget)) SpaceStage.TriggerNavalWeaponVfx("torp", vfxTarget);
                ShipInterior?.TriggerHoloTankCombatPulse("torpedo", vfxTarget);
                if (Audio != null) Audio.PlayTorpedoLaunch();
                Hud?.FloatingCallouts?.ShowCallout("TORPEDO SALVO AWAY", new Color(1f, 0.56f, 0.22f, 1f));
            }
            else if (spaceEv.Kind == "railgun")
            {
                if (SpaceStage.HasPerceivedContact(vfxTarget)) SpaceStage.TriggerNavalWeaponVfx("railgun", vfxTarget);
                ShipInterior?.TriggerHoloTankCombatPulse("railgun", vfxTarget);
                if (Audio != null) Audio.PlayRailgunCrack();
                Hud?.FloatingCallouts?.ShowCallout("SPINAL RAILGUN SALVO", new Color(1f, 0.86f, 0.34f, 1f));
            }
            else if (spaceEv.Kind == "beam")
            {
                if (SpaceStage.HasPerceivedContact(vfxTarget)) SpaceStage.TriggerNavalWeaponVfx("beam", vfxTarget);
                ShipInterior?.TriggerHoloTankCombatPulse("beam", vfxTarget);
                if (Audio != null) Audio.PlayLaserPulse();
                Hud?.FloatingCallouts?.ShowCallout("LASER BATTERY FIRED", new Color(1f, 0.36f, 0.40f, 1f));
            }
            else if (spaceEv.Kind == "pdc")
            {
                string pdcSum = (spaceEv.Summary ?? string.Empty).ToLowerInvariant();
                bool isPdcConfigToggle = pdcSum.Contains("auto-intercept enabled") ||
                                         pdcSum.Contains("auto-intercept disabled") ||
                                         pdcSum.Contains("mode set");
                if (isPdcConfigToggle)
                {
                    if (Audio != null) Audio.PlayUiClick();
                    string toggleLbl = pdcSum.Contains("disabled") ? "PDC AUTO-INTERCEPT OFF" : "PDC AUTO-INTERCEPT ON";
                    Hud?.FloatingCallouts?.ShowCallout(toggleLbl, new Color(0.55f, 0.88f, 0.96f, 1f), 1.3f);
                }
                else
                {
                    SpaceStage.TriggerNavalWeaponVfx("pdc");
                    ShipInterior?.TriggerHoloTankCombatPulse("pdc");
                    if (Audio != null) Audio.PlayHitConfirmTick(isCrit: false);
                    Hud?.FloatingCallouts?.ShowCallout("POINT DEFENSE ACTIVE", new Color(0.35f, 0.92f, 1f, 1f));
                }
            }
            else if (spaceEv.Kind == "lock")
            {
                string lockSum = (spaceEv.Summary ?? string.Empty).ToLowerInvariant();
                if (Audio != null)
                {
                    if (lockSum.Contains("cleared")) Audio.PlayUiClick();
                    else Audio.PlayTargetLockTone();
                }
            }
            else if (spaceEv.Kind == "impact")
            {
                bool isKill = (spaceEv.Summary ?? string.Empty).IndexOf("disabled", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              (spaceEv.Summary ?? string.Empty).IndexOf("derelict", StringComparison.OrdinalIgnoreCase) >= 0 ||
                              (spaceEv.Summary ?? string.Empty).IndexOf("destroyed", StringComparison.OrdinalIgnoreCase) >= 0;
                SpaceStage.TriggerNavalWeaponVfx(isKill ? "kill" : "impact", vfxTarget);
                ShipInterior?.TriggerHoloTankCombatPulse("impact", vfxTarget, isKill);
                Hud?.TacticalBrackets?.TriggerArenaHitmarker(isKill ? ArenaHitmarkerKind.Kill : ArenaHitmarkerKind.Hit);
                if (Audio != null)
                {
                    if (isKill) Audio.PlayKillConfirmChord();
                    else Audio.PlayHitConfirmTick(isCrit: true);
                }
                Hud?.FloatingCallouts?.ShowCallout(isKill ? "HULL DISABLED — TARGET DERELICT" : "DIRECT NAVAL IMPACT", isKill ? new Color(0.42f, 1f, 0.62f, 1f) : new Color(1f, 0.62f, 0.28f, 1f));
            }
            else if (spaceEv.Kind == "warning")
            {
                // Review B-56: Ammo/order refusals must not sound the red-alert klaxon.
                string sum = spaceEv.Summary ?? string.Empty;
                bool isRefusal = sum.IndexOf("no torpedo left", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 sum.IndexOf("no round left", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                 sum.IndexOf("refused", StringComparison.OrdinalIgnoreCase) >= 0;
                if (Audio != null)
                {
                    if (isRefusal) Audio.PlayUiClick();
                    else Audio.PlayRedAlertKlaxon();
                }
            }
        }
    }
}
