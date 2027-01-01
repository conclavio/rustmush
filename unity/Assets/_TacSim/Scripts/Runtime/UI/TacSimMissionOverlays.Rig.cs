using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The older screen of a rig on the ground: its card and its bar. They stand until each part of the quiet one is there.</summary>
    public sealed partial class TacSimMissionOverlays
    {
        public bool HasSurfaceQuestChecklist { get; private set; }
        public string SurfaceGaugesTextForTests => _surfaceGaugesText != null ? _surfaceGaugesText.text : string.Empty;
        public string SurfaceReadingsTextForTests => _surfaceReadingsText != null ? _surfaceReadingsText.text : string.Empty;
        public string HighlightedSurfaceQuestStepForTests { get; private set; } = string.Empty;
        public bool IsSurfaceReturnPortButtonVisible => _surfReturnPortBtn != null && _surfReturnPortBtn.gameObject.activeSelf;
        public string SurfaceReturnPortButtonLabel => _surfReturnPortBtnLbl != null ? _surfReturnPortBtnLbl.text : string.Empty;
        public bool IsSurfaceDriveNearestVisible => _surfDriveNearestBtn != null && _surfDriveNearestBtn.gameObject.activeSelf;
        public string SurfaceDriveNearestLabelForTests => _surfDriveNearestBtnLbl != null ? _surfDriveNearestBtnLbl.text : string.Empty;
        public string SurfaceRigButtonLabelsSnapshot { get; private set; } = string.Empty;
        public string SurfaceOreMarketSnapshot { get; private set; } = string.Empty;
        public string SurfaceFleetExtractionSnapshot { get; private set; } = string.Empty;
        public string SurfaceAutomationStatusSnapshot { get; private set; } = string.Empty;
        public string SurfaceBayStatusSnapshot { get; private set; } = string.Empty;
        public string SurfaceFleetTriageSnapshot { get; private set; } = string.Empty;
        public string SurfaceReadingPortfolioSnapshot { get; private set; } = string.Empty;
        public bool IsSurfaceReadingFilterVisible => _surfReadingFilterBtn != null && _surfReadingFilterBtn.gameObject.activeSelf;
        public string SurfaceReadingFilterLabelSnapshot => _surfReadingFilterBtnLbl != null ? _surfReadingFilterBtnLbl.text : string.Empty;
        public bool CycleSurfaceReadingFilterForTests()
        {
            if (_surface == null || !IsSurfaceReadingFilterVisible) return false;
            _surface.CycleReadingFilterMode();
            RefreshSurfaceHud();
            return true;
        }
        public bool SetSurfaceReadingFilterForTests(TacSim.Surface.SurfaceReadingFilterMode mode)
        {
            if (_surface == null) return false;
            _surface.SetReadingFilterMode(mode);
            RefreshSurfaceHud();
            return true;
        }
        public bool IsSurfaceFleetTriageVisible => _surfFleetTriageBtn != null && _surfFleetTriageBtn.gameObject.activeSelf;
        public string SurfaceFleetTriageLabelSnapshot => _surfFleetTriageBtnLbl != null ? _surfFleetTriageBtnLbl.text : string.Empty;
        public bool TriggerSurfaceFleetTriageForTests()
        {
            if (!IsSurfaceFleetTriageVisible || string.IsNullOrEmpty(_surfFleetTriageCmd)) return false;
            if (_surfFleetTriageSlot > 0)
                _surface?.SelectRigSlot(_surfFleetTriageSlot);
            OnCommandRequested?.Invoke(_surfFleetTriageCmd);
            return true;
        }
        public bool IsSurfaceDrillInteractable => _surfMineBtn != null && _surfMineBtn.interactable;
        public bool IsSurfaceLaunchVisible => _surfLaunchBtn != null && _surfLaunchBtn.gameObject.activeSelf;
        public bool IsSurfaceLaunchInteractable => _surfLaunchBtn != null && _surfLaunchBtn.gameObject.activeSelf && _surfLaunchBtn.interactable;
        public string SurfaceLaunchLabelSnapshot => _surfLaunchBtnLbl != null ? _surfLaunchBtnLbl.text : string.Empty;
        public bool IsSurfaceDumpVisible => _surfDumpBtn != null && _surfDumpBtn.gameObject.activeSelf;
        public bool IsSurfaceDumpInteractable => _surfDumpBtn != null && _surfDumpBtn.gameObject.activeSelf && _surfDumpBtn.interactable;
        public string SurfaceDumpLabelSnapshot => _surfDumpBtnLbl != null ? _surfDumpBtnLbl.text : string.Empty;
        public bool IsSurfaceDumpArmed => _surface != null && _twice.IsArmed(SurfaceLine("surface:dump"), SurfaceDumpNames);
        private string SurfaceDumpNames => $"rig {_surface.AddressedRigSlot}, {_surface.HopperLoadedTonnes}t";
        public bool TriggerSurfaceLaunchForTests()
        {
            if (!IsSurfaceLaunchInteractable) return false;
            OnCommandRequested?.Invoke("surface:launch");
            return true;
        }
        public bool TriggerSurfaceDumpForTests()
        {
            if (!IsSurfaceDumpInteractable) return false;
            HandleSurfaceDumpClick();
            return true;
        }
        public bool IsSurfaceAutoPlanVisible => _surfAutoPlanBtn != null && _surfAutoPlanBtn.gameObject.activeSelf;
        public bool IsSurfaceAutoPlanInteractable => _surfAutoPlanBtn != null && _surfAutoPlanBtn.gameObject.activeSelf && _surfAutoPlanBtn.interactable;
        public string SurfaceAutoPlanLabelSnapshot => _surfAutoPlanBtnLbl != null ? _surfAutoPlanBtnLbl.text : string.Empty;
        public bool IsSurfaceStopRunVisible => _surfStopRunBtn != null && _surfStopRunBtn.gameObject.activeSelf;
        public bool IsSurfaceStopRunInteractable => _surfStopRunBtn != null && _surfStopRunBtn.gameObject.activeSelf && _surfStopRunBtn.interactable;
        public string SurfaceStopRunLabelSnapshot => _surfStopRunBtnLbl != null ? _surfStopRunBtnLbl.text : string.Empty;
        public bool TriggerSurfaceAutoPlanForTests()
        {
            if (!IsSurfaceAutoPlanInteractable || string.IsNullOrEmpty(_surfAutoPlanCmd)) return false;
            OnCommandRequested?.Invoke(_surfAutoPlanCmd);
            return true;
        }
        public bool TriggerSurfaceStopRunForTests()
        {
            if (!IsSurfaceStopRunInteractable) return false;
            OnCommandRequested?.Invoke("surface:mine_stop");
            return true;
        }
        // Wave OB: Surface Mining Depth, Stealth Sounding, Route Plan, Mind Launch & Field Recovery helpers
        /// <summary>The rigs of the player: where each is, and its posture. The map of a site tells neither.</summary>
        private readonly PortFeedPane _rigsFeed = new PortFeedPane(TacSimFieldDesk.OperationsFeed, "rigs");
        private JsonNode _rigsRead;
        private string AddressedRigPosture
        {
            get
            {
                string mark = _surface?.OwnedRigs.FirstOrDefault(rig => rig.Slot == _surface.AddressedRigSlot)?.Mark;
                return TacSimFeedWords.Rows(_rigsFeed.View("rigs").Data).Find(row => row.Str("mark") == mark)?.Str("posture", string.Empty).ToUpperInvariant() ?? string.Empty;
            }
        }

        /// <summary>The quiet screen of the ground has all its parts, so nothing of this one is ever shown.</summary>
        internal bool IsGroundQuiet { get; set; }

        /// <summary>The row of a rig in `port.operations`, by its mark, or null while nobody has said it.</summary>
        internal JsonNode RigRows => _rigsFeed.View("rigs").Data;
        internal JsonNode RigRowOf(string mark) => TacSimFeedWords.Rows(RigRows).Find(row => row.Str("mark") == mark);
        internal void AskForRigsAgain() => _rigsFeed.Refresh();

        private void ReadRigs()
        {
            var rigs = _rigsFeed.View("rigs").Data;
            if (_surface == null || ReferenceEquals(rigs, _rigsRead)) return;
            _rigsRead = rigs;
            _surface.ReadRigPlaces(mark => rigs == null ? string.Empty : TacSimFieldDesk.RigPlace(rigs, mark));
            RefreshSurfaceHud();
        }

        private void RefreshSurfacePostureLabel()
        {
            if (_surfPostureBtnLbl == null) return;
            string posture = AddressedRigPosture;
            _surfPostureBtnLbl.text = posture.Length > 0 ? $"POST: {posture}" : "POST";
        }
        private Button _surfQuietSoundBtn;
        private Button _surfPostureBtn;
        private Text _surfPostureBtnLbl;
        private Button _surfScrapBtn;
        private Text _surfScrapBtnLbl;
        public bool IsSurfaceQuietSoundInteractable => _surfQuietSoundBtn != null && _surfQuietSoundBtn.interactable;
        public bool TriggerSurfaceQuietSoundForTests()
        {
            if (_surface == null || !_surface.IsExcursionActive) return false;
            OnCommandRequested?.Invoke("surface:sound_quiet");
            return true;
        }
        public bool TriggerSurfaceQuietAlertsForTests(bool mute)
        {
            OnCommandRequested?.Invoke(mute ? "surface:quiet_on" : "surface:quiet_off");
            return true;
        }
        public bool TriggerSurfaceTargetedMineForTests(string family, int? cycles)
        {
            if (_surface == null || !_surface.IsExcursionActive) return false;
            string fam = (family ?? string.Empty).Trim().ToLowerInvariant();
            string cyc = cycles.HasValue && cycles.Value > 0 ? cycles.Value.ToString() : string.Empty;
            OnCommandRequested?.Invoke($"surface:mine_targeted:{fam}:{cyc}");
            return true;
        }
        public bool TriggerSurfaceMindLaunchForTests(string mindRef, string orgName = "")
        {
            if (_surface == null || !_surface.IsExcursionActive) return false;
            OnCommandRequested?.Invoke($"surface:launch_mind:{mindRef ?? string.Empty}|{orgName ?? string.Empty}");
            return true;
        }
        public bool TriggerSurfacePostureCycleForTests()
        {
            string next = AddressedRigPosture switch
            {
                "GUARD" => "hold",
                "HOLD" => "return",
                _ => "guard"
            };
            OnCommandRequested?.Invoke($"surface:posture:{next}");
            _rigsFeed.Refresh();
            return true;
        }
        public bool TriggerSurfaceFieldRecoveryForTests(string action, string targetRef = "")
        {
            if (_surface == null || !_surface.IsExcursionActive) return false;
            string act = (action ?? string.Empty).Trim().ToLowerInvariant();
            if (act == "tow" || act == "pickup" || act == "scrap")
            {
                string t = (targetRef ?? string.Empty).Trim();
                OnCommandRequested?.Invoke(string.IsNullOrEmpty(t) ? $"surface:{act}" : $"surface:{act}:{t}");
                return true;
            }
            if (act == "release" || act == "load")
            {
                OnCommandRequested?.Invoke($"surface:{act}");
                return true;
            }
            return false;
        }
        public bool TriggerSurfacePlanShowForTests()
        {
            if (_surface == null || !_surface.IsExcursionActive) return false;
            OnCommandRequested?.Invoke("surface:plan_show");
            return true;
        }
        public bool TriggerSurfacePermissionsForTests()
        {
            if (_surface == null || !_surface.IsExcursionActive) return false;
            OnCommandRequested?.Invoke("surface:permissions");
            return true;
        }
        public int InactiveRigAlertCountForTests { get; private set; }
        public bool TriggerSurfaceDriveNearestForTests()
        {
            return IsSurfaceDriveNearestVisible && DriveToPocket();
        }
        public bool TriggerSurfaceReturnPortForTests()
        {
            if (!IsSurfaceReturnPortButtonVisible || !_surfReturnPortBtn.interactable || string.IsNullOrEmpty(_surfReturnPortId)) return false;
            OnCommandRequested?.Invoke(TacSimPassages.Command(_tradeState, "+ship/plan", _surfReturnPortId));
            return true;
        }

        // Wave D (P4): Surface Prospecting Pipeline Strip & Orbital Mining Collar Reticle telemetry
        public int SurfacePipelineStageIndex { get; private set; }
        public string SurfacePipelineSnapshot { get; private set; } = string.Empty;
        public bool IsSurfaceReturnPortInteractable => _surfReturnPortBtn != null && _surfReturnPortBtn.gameObject.activeSelf && _surfReturnPortBtn.interactable;
        private readonly List<Action> _surfaceSlotActions = new List<Action>(8);
        private readonly List<string> _surfaceSlotLabels = new List<string>(8);
        private readonly List<OverlaySlotChrome> _surfaceSlotChrome = new List<OverlaySlotChrome>(8);
        public bool IsSurfaceActionBarActive => _surfaceHudRoot != null && _surfaceHudRoot.activeSelf;

        public bool TriggerSurfaceActionSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= _surfaceSlotActions.Count) return false;
            // Slot 7 (index 6) dynamically triggers Return Port when ore is stowed and ready — respect live interactable guard (B-05).
            if (slotIndex == 6 && IsSurfaceReturnPortButtonVisible)
            {
                if (_surfReturnPortBtn == null || !_surfReturnPortBtn.interactable || string.IsNullOrEmpty(_surfReturnPortId))
                    return false;
                OnCommandRequested?.Invoke(TacSimPassages.Command(_tradeState, "+ship/plan", _surfReturnPortId));
                return true;
            }
            if (slotIndex < _surfaceSlotChrome.Count && _surfaceSlotChrome[slotIndex].Button != null && !_surfaceSlotChrome[slotIndex].Button.interactable)
                return false;
            _surfaceSlotActions[slotIndex]?.Invoke();
            return true;
        }

        // Slice 3: Surface Rover HUD
        private GameObject _surfaceHudRoot;
        private Text _surfaceHeaderText;
        private Text _surfaceGaugesText;
        private Text _surfaceReadingsText;
        private GameObject _surfaceRigRow;
        private readonly List<Image> _surfaceRigBtnImages = new List<Image>();
        private readonly List<Text> _surfaceRigBtnLabels = new List<Text>();
        private readonly List<int> _surfaceRigBtnSlots = new List<int>();
        private readonly List<Image> _familyBtnImages = new List<Image>();
        private readonly List<Text> _familyBtnLabels = new List<Text>();
        private Image _surfScanBtnBg;
        private Image _surfSoundBtnBg;
        private Button _surfMineBtn;
        private Image _surfMineBtnBg;
        private Text _surfMineBtnLbl;
        private Image _surfUnloadBtnBg;
        private Image _surfRecoverBtnBg;
        private Button _surfDriveNearestBtn;
        private Text _surfDriveNearestBtnLbl;
        private GameObject _surfAutoOpsRow;
        private Button _surfAutoPlanBtn;
        private Image _surfAutoPlanBtnImg;
        private Text _surfAutoPlanBtnLbl;
        private string _surfAutoPlanCmd = string.Empty;
        private Button _surfStopRunBtn;
        private Image _surfStopRunBtnImg;
        private Text _surfStopRunBtnLbl;
        private Button _surfLaunchBtn;
        private Text _surfLaunchBtnLbl;
        private Button _surfDumpBtn;
        private Image _surfDumpBtnImg;
        private Text _surfDumpBtnLbl;
        private Button _surfFleetTriageBtn;
        private Image _surfFleetTriageBtnImg;
        private Text _surfFleetTriageBtnLbl;
        private Button _surfReadingFilterBtn;
        private Image _surfReadingFilterBtnImg;
        private Text _surfReadingFilterBtnLbl;
        private int _surfFleetTriageSlot = -1;
        private string _surfFleetTriageCmd = string.Empty;
        private readonly List<Image> _surfPipeBtnImages = new List<Image>(4);
        private readonly List<Text> _surfPipeBtnLabels = new List<Text>(4);
        private Button _surfReturnPortBtn;
        private Text _surfReturnPortBtnLbl;
        private string _surfReturnPortId = string.Empty;
        private static readonly string[] SurfaceFamilyNames = { "volatiles", "metals", "strategic", "carbon" };

        // ---- SLICE 3: PLANETARY SURFACE ROVER & QUARRY HUD ----

        private void BuildSlice3SurfaceHud(Transform parent)
        {
            _surfaceHudRoot = CreatePanel(parent, "SurfaceMiningHud", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, Color.clear);

            var card = CreatePanel(_surfaceHudRoot.transform, "QuarryCard", new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-470f, -464f), new Vector2(-16f, -74f), new Color(0.04f, 0.08f, 0.12f, 0.92f));
            _surfaceHeaderText = CreateTxt(card.transform, "OCCATOR RIM — SURFACE PROSPECTOR RIG 1", 15, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.84f, 0.42f));
            SetRect(_surfaceHeaderText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -32f), new Vector2(-12f, -6f));

            _surfaceGaugesText = CreateTxt(card.transform, "HOPPER: 0 / 6 t  |  BATTERY: 100%  |  HOLD ROOM: 86 t", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.55f, 0.95f, 0.78f));
            SetRect(_surfaceGaugesText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -56f), new Vector2(-12f, -34f));

            _surfaceRigRow = CreatePanel(card.transform, "MultiRigSwitcherRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -84f), new Vector2(-10f, -58f), Color.clear);
            var rHlg = _surfaceRigRow.AddComponent<HorizontalLayoutGroup>();
            rHlg.spacing = 5f; rHlg.childControlWidth = true; rHlg.childControlHeight = true; rHlg.childForceExpandWidth = true;
            _surfaceRigBtnImages.Clear();
            _surfaceRigBtnLabels.Clear();
            _surfaceRigBtnSlots.Clear();
            for (int i = 0; i < 4; i++)
            {
                int btnIdx = i;
                var rb = CreateBtn(_surfaceRigRow.transform, $"RIG {i + 1}", new Color(0.14f, 0.24f, 0.34f), () =>
                {
                    if (btnIdx < _surfaceRigBtnSlots.Count && _surfaceRigBtnSlots[btnIdx] > 0)
                        _surface?.SelectRigSlot(_surfaceRigBtnSlots[btnIdx]);
                });
                _surfaceRigBtnImages.Add(rb.GetComponent<Image>());
                _surfaceRigBtnLabels.Add(rb.GetComponentInChildren<Text>());
                _surfaceRigBtnSlots.Add(i + 1);
                rb.gameObject.SetActive(false);
            }
            _surfaceRigRow.SetActive(false);

            var famRow = CreatePanel(card.transform, "OreFamilyRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -116f), new Vector2(-10f, -88f), Color.clear);
            var fHlg = famRow.AddComponent<HorizontalLayoutGroup>();
            fHlg.spacing = 6f; fHlg.childControlWidth = true; fHlg.childControlHeight = true; fHlg.childForceExpandWidth = true;

            for (int i = 0; i < SurfaceFamilyNames.Length; i++)
            {
                int idx = i;
                string fam = SurfaceFamilyNames[i];
                var b = CreateBtn(famRow.transform, fam.ToUpperInvariant(), new Color(0.14f, 0.28f, 0.38f), () =>
                {
                    _surface?.SetOreFamilyFilter(fam);
                    HighlightPillGroup(_familyBtnImages, idx, new Color(0.22f, 0.65f, 0.85f));
                    OnCommandRequested?.Invoke($"surface:family:{fam}");
                });
                _familyBtnImages.Add(b.GetComponent<Image>());
                _familyBtnLabels.Add(b.GetComponentInChildren<Text>());
            }
            HighlightPillGroup(_familyBtnImages, 0, new Color(0.22f, 0.65f, 0.85f));

            // Tactile Surface Prospecting Pipeline Strip (SCAN -> SOUND -> DRIVE -> DRILL -> RECOVER)
            var pipeRow = CreatePanel(card.transform, "SurfacePipelineStrip", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -148f), new Vector2(-10f, -120f), Color.clear);
            var pHlg = pipeRow.AddComponent<HorizontalLayoutGroup>();
            pHlg.spacing = 4f; pHlg.childControlWidth = true; pHlg.childControlHeight = true; pHlg.childForceExpandWidth = true;
            _surfPipeBtnImages.Clear();
            _surfPipeBtnLabels.Clear();
            var pipeSpecs = new (string label, string cmd)[]
            {
                ("1. SCAN", "surface:scan"),
                ("2. SOUND", "surface:sound"),
                ("3. DRIVE", string.Empty),
                ("4. DRILL", Drill),
                ("5. RECOVER", "surface:recover")
            };
            for (int i = 0; i < pipeSpecs.Length; i++)
            {
                string pCmd = pipeSpecs[i].cmd;
                var pb = CreateBtn(pipeRow.transform, pipeSpecs[i].label, new Color(0.10f, 0.18f, 0.26f), () =>
                {
                    if (pCmd == Drill) OnCommandRequested?.Invoke(DrillOrder);
                    else if (pCmd.Length > 0) OnCommandRequested?.Invoke(pCmd);
                    else DriveToPocket();
                });
                var pLbl = pb.GetComponentInChildren<Text>();
                if (pLbl != null) pLbl.fontSize = 10;
                WatchRig(pb, pCmd.Length > 0 ? pCmd : AnyDrive);
                _surfPipeBtnImages.Add(pb.GetComponent<Image>());
                _surfPipeBtnLabels.Add(pLbl);
            }

            // Wave LV: 1-Click Drive to Nearest Rich/Quest Ore Pocket CTA inside QuarryCard
            _surfDriveNearestBtn = CreateBtn(card.transform, "DRIVE NEAREST POCKET", new Color(0.14f, 0.44f, 0.56f), () => DriveToPocket());
            _surfDriveNearestBtn.name = "SurfaceDriveNearestBtn";
            _surfDriveNearestBtnLbl = _surfDriveNearestBtn.GetComponentInChildren<Text>();
            if (_surfDriveNearestBtnLbl != null) _surfDriveNearestBtnLbl.fontSize = 11;
            SetRect(_surfDriveNearestBtn.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -176f), new Vector2(-10f, -152f));
            _surfDriveNearestBtn.gameObject.SetActive(false);
            WatchRig(_surfDriveNearestBtn, AnyDrive);

            // Wave MU: Automated Surface Fill-Plan Builder & Active Drill Run Stop Row inside QuarryCard
            _surfAutoOpsRow = CreatePanel(card.transform, "SurfaceAutoOpsRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -204f), new Vector2(-10f, -180f), Color.clear);
            var aoHlg = _surfAutoOpsRow.AddComponent<HorizontalLayoutGroup>();
            aoHlg.spacing = 5f; aoHlg.childControlWidth = true; aoHlg.childControlHeight = true; aoHlg.childForceExpandWidth = true;

            _surfAutoPlanBtn = CreateBtn(_surfAutoOpsRow.transform, "AUTO-FILL PLAN", new Color(0.14f, 0.50f, 0.36f), () =>
            {
                if (_surfAutoPlanBtn != null && _surfAutoPlanBtn.interactable && !string.IsNullOrEmpty(_surfAutoPlanCmd))
                    OnCommandRequested?.Invoke(_surfAutoPlanCmd);
            });
            _surfAutoPlanBtn.name = "SurfaceAutoPlanBtn";
            _surfAutoPlanBtnImg = _surfAutoPlanBtn.GetComponent<Image>();
            _surfAutoPlanBtnLbl = _surfAutoPlanBtn.GetComponentInChildren<Text>();
            if (_surfAutoPlanBtnLbl != null) _surfAutoPlanBtnLbl.fontSize = 10;
            _surfAutoPlanBtn.gameObject.SetActive(false);

            _surfStopRunBtn = CreateBtn(_surfAutoOpsRow.transform, "STOP RUN", new Color(0.58f, 0.18f, 0.18f), () =>
            {
                if (_surfStopRunBtn != null && _surfStopRunBtn.interactable)
                    OnCommandRequested?.Invoke("surface:mine_stop");
            });
            _surfStopRunBtn.name = "SurfaceStopRunBtn";
            _surfStopRunBtnImg = _surfStopRunBtn.GetComponent<Image>();
            _surfStopRunBtnLbl = _surfStopRunBtn.GetComponentInChildren<Text>();
            if (_surfStopRunBtnLbl != null) _surfStopRunBtnLbl.fontSize = 10;
            _surfStopRunBtn.gameObject.SetActive(false);
            WatchRig(_surfStopRunBtn, "surface:mine_stop");

            _surfLaunchBtn = CreateBtn(_surfAutoOpsRow.transform, "LAUNCH RIG", new Color(0.16f, 0.56f, 0.36f), () =>
            {
                if (_surfLaunchBtn != null && _surfLaunchBtn.interactable)
                    OnCommandRequested?.Invoke("surface:launch");
            });
            _surfLaunchBtn.name = "SurfaceLaunchRigBtn";
            _surfLaunchBtnLbl = _surfLaunchBtn.GetComponentInChildren<Text>();
            if (_surfLaunchBtnLbl != null) _surfLaunchBtnLbl.fontSize = 10;
            WatchRig(_surfLaunchBtn, "surface:launch");
            _surfLaunchBtn.gameObject.SetActive(false);

            _surfDumpBtn = CreateBtn(_surfAutoOpsRow.transform, "DUMP SPOIL", new Color(0.52f, 0.28f, 0.14f), HandleSurfaceDumpClick);
            _surfDumpBtn.name = "SurfaceDumpSpoilBtn";
            _surfDumpBtnImg = _surfDumpBtn.GetComponent<Image>();
            _surfDumpBtnLbl = _surfDumpBtn.GetComponentInChildren<Text>();
            if (_surfDumpBtnLbl != null) _surfDumpBtnLbl.fontSize = 10;
            WatchRig(_surfDumpBtn, "surface:dump");
            _surfDumpBtn.gameObject.SetActive(false);

            _surfFleetTriageBtn = CreateBtn(_surfAutoOpsRow.transform, "FLEET TRIAGE", new Color(0.60f, 0.26f, 0.14f), () =>
            {
                TriggerSurfaceFleetTriageForTests();
            });
            _surfFleetTriageBtn.name = "SurfaceFleetTriageBtn";
            _surfFleetTriageBtnImg = _surfFleetTriageBtn.GetComponent<Image>();
            _surfFleetTriageBtnLbl = _surfFleetTriageBtn.GetComponentInChildren<Text>();
            if (_surfFleetTriageBtnLbl != null) _surfFleetTriageBtnLbl.fontSize = 10;
            _surfFleetTriageBtn.gameObject.SetActive(false);

            _surfReadingFilterBtn = CreateBtn(_surfAutoOpsRow.transform, "POCKETS: ALL", new Color(0.16f, 0.34f, 0.46f), () =>
            {
                CycleSurfaceReadingFilterForTests();
            });
            _surfReadingFilterBtn.name = "SurfaceReadingFilterBtn";
            _surfReadingFilterBtnImg = _surfReadingFilterBtn.GetComponent<Image>();
            _surfReadingFilterBtnLbl = _surfReadingFilterBtn.GetComponentInChildren<Text>();
            if (_surfReadingFilterBtnLbl != null) _surfReadingFilterBtnLbl.fontSize = 10;
            _surfReadingFilterBtn.gameObject.SetActive(false);

            _surfAutoOpsRow.SetActive(false);

            // Wave OB: Stealth Sounding, Plan Inspection, Autonomy Posture & Surface Field Recovery Strip
            var fieldDepthRow = CreatePanel(card.transform, "SurfaceFieldDepthRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -230f), new Vector2(-10f, -208f), Color.clear);
            var fdHlg = fieldDepthRow.AddComponent<HorizontalLayoutGroup>();
            fdHlg.spacing = 4f; fdHlg.childControlWidth = true; fdHlg.childControlHeight = true; fdHlg.childForceExpandWidth = true;
            _surfQuietSoundBtn = CreateBtn(fieldDepthRow.transform, "QUIET SND", new Color(0.24f, 0.32f, 0.44f), () => OnCommandRequested?.Invoke("surface:sound_quiet"));
            if (_surfQuietSoundBtn.GetComponentInChildren<Text>() != null) _surfQuietSoundBtn.GetComponentInChildren<Text>().fontSize = 9;
            WatchRig(_surfQuietSoundBtn, "surface:sound_quiet");
            var planShowBtn = CreateBtn(fieldDepthRow.transform, "PLAN", new Color(0.18f, 0.34f, 0.42f), () => OnCommandRequested?.Invoke("surface:plan_show"));
            if (planShowBtn.GetComponentInChildren<Text>() != null) planShowBtn.GetComponentInChildren<Text>().fontSize = 9;
            _surfPostureBtn = CreateBtn(fieldDepthRow.transform, "POST", new Color(0.22f, 0.30f, 0.46f), () => TriggerSurfacePostureCycleForTests());
            _surfPostureBtnLbl = _surfPostureBtn.GetComponentInChildren<Text>();
            if (_surfPostureBtnLbl != null) _surfPostureBtnLbl.fontSize = 9;
            var towBtn = CreateBtn(fieldDepthRow.transform, "TOW", new Color(0.32f, 0.34f, 0.18f), () => OnCommandRequested?.Invoke("surface:tow"));
            if (towBtn.GetComponentInChildren<Text>() != null) towBtn.GetComponentInChildren<Text>().fontSize = 9;
            WatchRig(towBtn, "surface:tow");
            var loadBtn = CreateBtn(fieldDepthRow.transform, "LOAD", new Color(0.16f, 0.44f, 0.36f), () => OnCommandRequested?.Invoke("surface:load"));
            if (loadBtn.GetComponentInChildren<Text>() != null) loadBtn.GetComponentInChildren<Text>().fontSize = 9;
            var pickupBtn = CreateBtn(fieldDepthRow.transform, "PICKUP", new Color(0.22f, 0.38f, 0.46f), () => OnCommandRequested?.Invoke("surface:pickup"));
            if (pickupBtn.GetComponentInChildren<Text>() != null) pickupBtn.GetComponentInChildren<Text>().fontSize = 9;
            WatchRig(pickupBtn, "surface:pickup");
            _surfScrapBtn = CreateBtn(fieldDepthRow.transform, "SCRAP", new Color(0.50f, 0.22f, 0.16f), () =>
            {
                string rig = _surface != null ? $"rig {_surface.AddressedRigSlot}" : string.Empty;
                if (!_twice.Press(SurfaceLine("surface:scrap"), rig, _surfScrapBtn, "SCRAP", "CONFIRM")) return;
                OnCommandRequested?.Invoke("surface:scrap");
            });
            _surfScrapBtnLbl = _surfScrapBtn.GetComponentInChildren<Text>();
            if (_surfScrapBtnLbl != null) _surfScrapBtnLbl.fontSize = 9;
            WatchRig(_surfScrapBtn, "surface:scrap");

            _surfaceReadingsText = CreateTxt(card.transform, "WASD or Left-Click terrain to drive Rig 1.\n1) Click SCAN 9 FIELDS  2) Drive near beacon & SOUND  3) CORE / DRILL!", 12, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.84f, 0.92f, 0.98f));
            _surfaceReadingsText.supportRichText = true;
            SetRect(_surfaceReadingsText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(12f, 10f), new Vector2(-12f, -236f));

            var actionBar = CreatePanel(_surfaceHudRoot.transform, "SurfaceRoverActions", new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(452f, 16f), new Vector2(-16f, 66f), new Color(0.05f, 0.09f, 0.13f, 0.94f));
            var aHlg = actionBar.AddComponent<HorizontalLayoutGroup>();
            aHlg.spacing = 5f; aHlg.padding = new RectOffset(8, 8, 6, 6);
            aHlg.childControlWidth = true; aHlg.childControlHeight = true; aHlg.childForceExpandWidth = true;

            CreateStancePill(actionBar.transform, "Surface Rig", new Color(0.10f, 0.50f, 0.36f, 0.96f), new Color(0.92f, 1f, 0.96f));
            _surfScanBtnBg = RegisterOverlayActionSlot(actionBar.transform, _surfaceSlotActions, _surfaceSlotLabels, 1, "SCAN 9 FIELDS", new Color(0.14f, 0.44f, 0.54f), () => OnCommandRequested?.Invoke("surface:scan")).GetComponent<Image>();
            _surfSoundBtnBg = RegisterOverlayActionSlot(actionBar.transform, _surfaceSlotActions, _surfaceSlotLabels, 2, "SOUND POCKETS", new Color(0.52f, 0.36f, 0.12f), () => OnCommandRequested?.Invoke("surface:sound")).GetComponent<Image>();
            _surfMineBtn = RegisterOverlayActionSlot(actionBar.transform, _surfaceSlotActions, _surfaceSlotLabels, 3, "CORE / DRILL", new Color(0.14f, 0.52f, 0.34f), () => OnCommandRequested?.Invoke(DrillOrder));
            _surfMineBtnBg = _surfMineBtn.GetComponent<Image>();
            _surfMineBtnLbl = _surfMineBtn.GetComponentInChildren<Text>();
            RegisterOverlayActionSlot(actionBar.transform, _surfaceSlotActions, _surfaceSlotLabels, 4, "STAKE CLAIM", new Color(0.32f, 0.42f, 0.18f), () => OnClaimsRequested?.Invoke());
            _surfUnloadBtnBg = RegisterOverlayActionSlot(actionBar.transform, _surfaceSlotActions, _surfaceSlotLabels, 5, "UNLOAD HOPPER", new Color(0.22f, 0.40f, 0.48f), () => OnCommandRequested?.Invoke("surface:unload")).GetComponent<Image>();
            _surfRecoverBtnBg = RegisterOverlayActionSlot(actionBar.transform, _surfaceSlotActions, _surfaceSlotLabels, 6, "RECOVER RAMP", new Color(0.28f, 0.28f, 0.44f), () => OnCommandRequested?.Invoke("surface:recover")).GetComponent<Image>();
            _surfReturnPortBtn = CreateBtn(actionBar.transform, "RETURN: CERES", new Color(0.18f, 0.54f, 0.32f), () =>
            {
                if (!string.IsNullOrEmpty(_surfReturnPortId))
                    OnCommandRequested?.Invoke(TacSimPassages.Command(_tradeState, "+ship/plan", _surfReturnPortId));
            });
            AttachSlotKeycapBadge(_surfReturnPortBtn, 7, new Color(0.42f, 0.98f, 0.70f, 0.98f));
            _surfReturnPortBtnLbl = _surfReturnPortBtn.GetComponentInChildren<Text>();
            _surfReturnPortBtnLbl.rectTransform.offsetMax = new Vector2(-4f, -11f);
            _surfReturnPortBtn.gameObject.SetActive(false);
            RegisterOverlayActionSlot(actionBar.transform, _surfaceSlotActions, _surfaceSlotLabels, 7, "PLANET CHART [G]", new Color(0.14f, 0.38f, 0.44f), () => OnOpenGroundChartRequested?.Invoke());
            CreateBtn(actionBar.transform, "CAB / CHASE CAM", new Color(0.24f, 0.32f, 0.42f), () => OnToggleVehicleCameraViewRequested?.Invoke());
            var toBay = RegisterOverlayActionSlot(actionBar.transform, _surfaceSlotActions, _surfaceSlotLabels, 8, "RETURN TO BAY", new Color(0.48f, 0.18f, 0.20f), () =>
            {
                OnExitSurfaceExcursionRequested?.Invoke();
            });
            foreach (var (one, order) in new[]
            {
                (_surfScanBtnBg.GetComponent<Button>(), "surface:scan"), (_surfSoundBtnBg.GetComponent<Button>(), "surface:sound"), (_surfMineBtn, Drill),
                (_surfUnloadBtnBg.GetComponent<Button>(), "surface:unload"), (_surfRecoverBtnBg.GetComponent<Button>(), "surface:recover"),
            }) WatchRig(one, order);
            // Without a rig on the ground it only closes this view.
            WatchRig(toBay, "surface:recover", () => _surface != null && _surface.RigOnGround);

            _surfaceHudRoot.SetActive(false);
        }

        /// <summary>Stands for a drive to whatever place.</summary>
        private const string AnyDrive = "drive here go";

        /// <summary>A button with an order for the rig that the player works. It is off while the server would refuse that.</summary>
        private void WatchRig(Button button, string word, Func<bool> orders = null)
        {
            var rigs = GetComponent<TacSimRigProgress>();
            if (rigs == null) return;
            rigs.Watch(button, () => orders != null && !orders() ? string.Empty
                : word == AnyDrive ? $"+tv/{(_surface != null ? _surface.AddressedRigSlot : 1)} {word}" : SurfaceLine(word));
        }

        /// <summary>Whether the button can be pressed when the rig is not in its way.</summary>
        private void SetRigButton(Button button, bool on)
        {
            var rigs = GetComponent<TacSimRigProgress>();
            if (rigs != null) rigs.SetOn(button, on);
            else button.interactable = on;
        }

        /// <summary>What a button of the rig sends to the server.</summary>
        internal string SurfaceLine(string word)
        {
            string order = word == Drill ? DrillOrder : word;
            return order.StartsWith("+", StringComparison.Ordinal) ? order : TacSim.Core.TacSimGameCoordinator.ResolveSurfaceCommand(order, _surface != null ? _surface.AddressedRigSlot : 1);
        }

        private const string Drill = "surface:mine";

        private TacSimRigBoard.Rig RigOf(int slot) => _tradeState?.Rigs.Rigs.FirstOrDefault(rig => rig.Slot == slot);
        /// <summary>What the drill of the rig on this card asks, or null.</summary>
        private TacSimCoreAsk CoreAsk => _surface != null ? RigOf(_surface.AddressedRigSlot)?.Ask : null;

        /// <summary>
        /// What the drill button gives: the next core of the same hole, or the ore of the quest where this pocket has it, or
        /// else what the server picks, which is the ore with the most tonnes left.
        /// </summary>
        private string DrillOrder
        {
            get
            {
                string yes = CoreAsk?.Yes ?? string.Empty;
                if (yes.Length > 0) return yes;
                bool isForQuest = _surface != null && _questJournal != null
                    && _questJournal.TryGetActiveSurfaceMiningStatus(out var quest) && quest.HasMineStep && !quest.MineDone
                    && _surface.QuestReadings() is TacSimSiteReadings site && site.Slot == _surface.AddressedRigSlot && site.NearestPocket?.IsHere == true;
                return isForQuest ? $"surface:mine_targeted:{_surface.QuestTargetFamily}:" : Drill;
            }
        }

        /// <summary>What the drill found and asks, and what is in the hopper of this rig.</summary>
        private void TellOfTheCore(StringBuilder sb)
        {
            var rig = RigOf(_surface.AddressedRigSlot);
            // First, since a long story runs off the card.
            if (rig?.Ask != null) sb.AppendLine($"<color=#FFCC66><b>{MushProtocol.EscapeUnityRichText(rig.Ask.Text)}</b></color>");
            if (rig?.Find != null)
            {
                sb.AppendLine($"<color=#FFDD66><b>{MushProtocol.EscapeUnityRichText(rig.Find.Title)}</b></color>");
                foreach (string line in rig.Find.Lines) sb.AppendLine(MushProtocol.EscapeUnityRichText(line));
            }
            if (rig?.Contents != null && rig.Contents.Count > 0 && _surface.HopperLoadedTonnes > 0)
                sb.AppendLine($"<color=#FFEE88><b>HOPPER ~{rig.HopperWorth}cr:</b></color> {MushProtocol.EscapeUnityRichText(TacSimHopperRow.Line(rig.Contents))}");
        }

        private void HandleSurfaceDumpClick()
        {
            if (_surface == null || !_surface.RigOnGround || _surface.HopperLoadedTonnes <= 0)
                return;
            if (_twice.Press(SurfaceLine("surface:dump"), SurfaceDumpNames, _ => RefreshSurfaceDumpButton()))
                OnCommandRequested?.Invoke("surface:dump");
        }

        private void RefreshSurfaceDumpButton()
        {
            if (_surface == null) return;
            bool armed = IsSurfaceDumpArmed;
            if (_surfDumpBtnLbl != null)
                _surfDumpBtnLbl.text = $"{(armed ? "CONFIRM DUMP" : "DUMP SPOIL")} ({_surface.HopperLoadedTonnes}t)";
            if (_surfDumpBtnImg != null)
                _surfDumpBtnImg.color = armed ? new Color(0.76f, 0.16f, 0.16f) : new Color(0.52f, 0.28f, 0.14f);
            TacSimKitLook.Dress(_surfDumpBtn, armed, false, () => _twice.TimeLeft);
        }

        public void RefreshSurfaceHud()
        {
            if (_surfaceHudRoot == null) return;
            bool show = _surface != null && _surface.IsExcursionActive && (_arena == null || !_arena.IsArenaActive) && !IsGroundQuiet;
            _surfaceHudRoot.SetActive(show);
            if (!show) return;
            RefreshSurfacePostureLabel();

            bool isHopperFull = _surface.HopperCapacityTonnes > 0 && _surface.HopperLoadedTonnes >= _surface.HopperCapacityTonnes;
            bool isLowBattery = _surface.ChargePct <= 25;
            string gaugeAlertTag = isLowBattery && isHopperFull
                ? "   [HOPPER FULL · LOW BATTERY]"
                : (isHopperFull ? "   [HOPPER FULL]" : (isLowBattery ? "   [LOW BATTERY]" : string.Empty));
            _surfaceHeaderText.text = $"{_surface.ActiveSiteTitle.ToUpperInvariant()} — RIG {_surface.AddressedRigSlot} [{_surface.ActiveOreFamily.ToUpperInvariant()}]";
            _surfaceGaugesText.text = $"HOPPER: {_surface.HopperLoadedTonnes} / {_surface.HopperCapacityTonnes} t   |   BATTERY: {_surface.ChargeWords}%   |   HOLD FREE: {(_surface.HoldUnreservedTonnes is { } holdRoom ? $"{holdRoom} t" : "unknown")}{gaugeAlertTag}";
            _surfaceGaugesText.color = isLowBattery
                ? new Color(1.0f, 0.48f, 0.42f)
                : (isHopperFull ? new Color(1.0f, 0.80f, 0.32f) : new Color(0.55f, 0.95f, 0.78f));

            bool hasBestBeacon = _surface.TryFindBestOreBeacon(out var bestBeacon, out int bestBeaconDistM, out string bestBeaconDir);
            if (_surfDriveNearestBtn != null)
            {
                _surfDriveNearestBtn.gameObject.SetActive(hasBestBeacon);
                if (hasBestBeacon && _surfDriveNearestBtnLbl != null)
                {
                    string tag = bestBeacon.IsQuestTarget ? "QUEST POCKET" : bestBeacon.Echo != null ? $"{bestBeacon.Echo.Word} ECHO".ToUpperInvariant() : (bestBeacon.IsRich ? "RICH POCKET" : "POCKET");
                    string distClause = bestBeaconDistM <= 0 ? "HERE" : $"{bestBeaconDistM}m {bestBeaconDir}";
                    _surfDriveNearestBtnLbl.text = bestBeaconDistM <= 0
                        ? $"AT {tag} ({distClause})"
                        : $"DRIVE {tag} ({distClause})";
                    var dImg = _surfDriveNearestBtn.GetComponent<Image>();
                    if (dImg != null)
                        dImg.color = bestBeacon.IsQuestTarget
                            ? new Color(0.64f, 0.48f, 0.12f)
                            : (bestBeacon.IsRich ? new Color(0.14f, 0.52f, 0.36f) : new Color(0.14f, 0.44f, 0.56f));
                }
            }
            // Wave MU + MW: Automated Fill-Plan Builder, Active Drill Run Stop, Bay Launch & Guarded Spoil Dump Controls
            bool isRigAway = _surface.AddressedRigIsAway;
            bool isRigInBay = _surface.AddressedRigIsInBay;
            bool isRigElsewhere = !_surface.RigOnGround && _surface.OwnedRigs != null && _surface.OwnedRigs.Count > 0;
            bool isBatteryDead = _surface.ChargePct <= 0;
            SurfaceBayStatusSnapshot = isRigAway
                ? $"AWAY — RIG {_surface.AddressedRigSlot} ON ANOTHER SITE"
                : isRigInBay ? $"IN BAY — LAUNCH RIG {_surface.AddressedRigSlot}"
                : isRigElsewhere ? $"WHERE RIG {_surface.AddressedRigSlot} IS: UNKNOWN" : "ON GROUND";
            if (_surfLaunchBtn != null)
            {
                _surfLaunchBtn.gameObject.SetActive(isRigInBay);
                SetRigButton(_surfLaunchBtn, isRigInBay);
                if (_surfLaunchBtnLbl != null && isRigInBay)
                    _surfLaunchBtnLbl.text = $"LAUNCH RIG {_surface.AddressedRigSlot}";
            }
            bool showDump = !isRigElsewhere && _surface.HopperLoadedTonnes > 0;
            if (_surfDumpBtn != null)
            {
                _surfDumpBtn.gameObject.SetActive(showDump);
                SetRigButton(_surfDumpBtn, showDump);
                if (showDump) RefreshSurfaceDumpButton();
            }

            _surfAutoPlanCmd = string.Empty;
            SurfaceAutomationStatusSnapshot = string.Empty;
            var autoParts = new List<string>(2);
            bool showAutoPlan = false;
            bool autoPlanInteractable = false;
            if (_surface.HasActivePlan)
            {
                showAutoPlan = true;
                autoPlanInteractable = true;
                _surfAutoPlanCmd = "surface:plan_clear";
                string pState = string.IsNullOrEmpty(_surface.ActivePlanState) ? "live" : _surface.ActivePlanState;
                string prog = _surface.ActivePlanSteps > 0 ? $" ({_surface.ActivePlanStep}/{_surface.ActivePlanSteps})" : string.Empty;
                autoParts.Add($"PLAN {pState.ToUpperInvariant()}{prog}");
                if (_surfAutoPlanBtnLbl != null)
                    _surfAutoPlanBtnLbl.text = string.Equals(pState, "ended", StringComparison.OrdinalIgnoreCase)
                        ? $"STRIKE PLAN{prog}"
                        : $"CLEAR PLAN{prog}";
                if (_surfAutoPlanBtnImg != null)
                    _surfAutoPlanBtnImg.color = new Color(0.58f, 0.30f, 0.14f);
            }
            else if (!isRigElsewhere && _surface.SoundedPocketTargets != null && _surface.SoundedPocketTargets.Count > 0)
            {
                showAutoPlan = true;
                // Review B-144: Server has no 25% charge floor for fill plans; only disable at 0% dead battery.
                autoPlanInteractable = !isBatteryDead;
                string targetsCsv = string.Join(",", _surface.SoundedPocketTargets);
                string canonFam = TacSim.Surface.SurfaceMiningController.NormalizeCanonicalOreFamilyToken(_surface.ActiveOreFamily);
                _surfAutoPlanCmd = string.IsNullOrEmpty(canonFam)
                    ? $"surface:plan:{targetsCsv}"
                    : $"surface:plan:{targetsCsv}:{canonFam}";
                autoParts.Add($"AUTO-FILL READY: {targetsCsv}");
                if (_surfAutoPlanBtnLbl != null)
                    _surfAutoPlanBtnLbl.text = isBatteryDead
                        ? "0% BAT — PLAN"
                        : (isLowBattery
                            ? $"LOW BAT ({_surface.ChargeWords}%) — PLAN"
                            : _surface.HasEchoes ? "PLAN (PLAIN ORE)" : $"AUTO-FILL ({targetsCsv})");
                if (_surfAutoPlanBtnImg != null)
                    _surfAutoPlanBtnImg.color = !autoPlanInteractable
                        ? new Color(0.24f, 0.24f, 0.28f)
                        : (isLowBattery ? new Color(0.54f, 0.34f, 0.12f) : _surface.HasEchoes ? new Color(0.16f, 0.28f, 0.36f) : new Color(0.14f, 0.50f, 0.36f));
            }
            if (_surfAutoPlanBtn != null)
            {
                _surfAutoPlanBtn.gameObject.SetActive(showAutoPlan);
                _surfAutoPlanBtn.interactable = autoPlanInteractable;
            }

            bool showStopRun = _surface.HasActiveRun;
            bool stopRunInteractable = showStopRun && !_surface.ActiveRunStopping;
            if (showStopRun)
            {
                string rProg = _surface.ActiveRunCyclesTotal > 0 ? $" ({_surface.ActiveRunCyclesDone}/{_surface.ActiveRunCyclesTotal})" : string.Empty;
                autoParts.Add(_surface.ActiveRunStopping ? $"RUN STOPPING{rProg}" : $"RUN ACTIVE{rProg}");
                if (_surfStopRunBtnLbl != null)
                    _surfStopRunBtnLbl.text = _surface.ActiveRunStopping ? $"STOPPING...{rProg}" : $"STOP RUN{rProg}";
                if (_surfStopRunBtnImg != null)
                    _surfStopRunBtnImg.color = stopRunInteractable
                        ? new Color(0.60f, 0.18f, 0.18f)
                        : new Color(0.32f, 0.22f, 0.22f);
            }
            if (_surfStopRunBtn != null)
            {
                _surfStopRunBtn.gameObject.SetActive(showStopRun);
                SetRigButton(_surfStopRunBtn, stopRunInteractable);
            }
            // Wave NC: Multi-Rig Fleet Triage Posture & Priority Action (Recover Low-Bat > Unload Full > Launch Bay)
            SurfaceFleetTriageSnapshot = string.Empty;
            _surfFleetTriageSlot = -1;
            _surfFleetTriageCmd = string.Empty;
            bool showFleetTriage = false;
            if (_surface.OwnedRigs != null && _surface.OwnedRigs.Count >= 2)
            {
                var fleet = _surface.OwnedRigs;
                int onGroundCnt = 0;
                int inBayCnt = 0;
                int drillingCnt = 0;
                int fullCnt = 0;
                int lowBatCnt = 0;
                TacSim.Surface.SurfaceRigSummary lowBatPick = null;
                TacSim.Surface.SurfaceRigSummary fullPick = null;
                TacSim.Surface.SurfaceRigSummary bayUnloadPick = null;
                TacSim.Surface.SurfaceRigSummary bayPick = null;

                for (int fi = 0; fi < fleet.Count; fi++)
                {
                    var fr = fleet[fi];
                    if (fr == null) continue;
                    if (fr.OnGround) onGroundCnt++;
                    else if (fr.IsInBay) inBayCnt++;
                    bool isLivePlan = fr.HasActivePlan && string.Equals(fr.PlanState, "live", StringComparison.OrdinalIgnoreCase);
                    bool isBusy = fr.HasActiveRun || isLivePlan || !string.IsNullOrEmpty(fr.QueuedText) || _tradeState?.Rigs.Rigs.Any(rig => rig.Slot == fr.Slot && rig.AtWork) == true;
                    if (fr.HasActiveRun || isLivePlan)
                        drillingCnt++;
                    if (fr.OnGround && fr.IsHopperFull)
                    {
                        fullCnt++;
                        // Review B-95: Skip busy rigs (`RIG_BUSY`); full rigs on the ground must recover first (`UNLOAD_OUT`).
                        if (!isBusy && fullPick == null) fullPick = fr;
                    }
                    if (fr.OnGround && fr.IsLowBattery)
                    {
                        lowBatCnt++;
                        if (!isBusy && (lowBatPick == null || fr.ChargePct < lowBatPick.ChargePct))
                            lowBatPick = fr;
                    }
                    if (fr.IsInBay && !isBusy)
                    {
                        if (fr.HopperLoadedTonnes > 0 && bayUnloadPick == null)
                            bayUnloadPick = fr;
                        else if (fr.HopperLoadedTonnes == 0 && bayPick == null)
                            bayPick = fr;
                    }
                }

                var fParts = new List<string>(5) { $"{onGroundCnt} ON GROUND" };
                if (inBayCnt > 0) fParts.Add($"{inBayCnt} IN BAY");
                if (drillingCnt > 0) fParts.Add($"{drillingCnt} DRILLING");
                if (fullCnt > 0) fParts.Add($"{fullCnt} FULL");
                if (lowBatCnt > 0) fParts.Add($"{lowBatCnt} LOW BAT");
                if (lowBatPick == null && fullPick == null && bayUnloadPick == null && bayPick == null)
                    fParts.Add("ALL CLEAR");
                SurfaceFleetTriageSnapshot = $"FLEET ({fleet.Count}): {string.Join(" · ", fParts)}";

                if (lowBatPick != null)
                {
                    showFleetTriage = true;
                    _surfFleetTriageSlot = lowBatPick.Slot;
                    _surfFleetTriageCmd = $"+tv/{lowBatPick.Slot} recover go";
                    if (_surfFleetTriageBtnLbl != null)
                        _surfFleetTriageBtnLbl.text = $"RECOVER RIG #{lowBatPick.Slot} ({lowBatPick.ChargeWords}%)";
                    if (_surfFleetTriageBtnImg != null)
                        _surfFleetTriageBtnImg.color = new Color(0.70f, 0.18f, 0.16f);
                }
                else if (fullPick != null)
                {
                    showFleetTriage = true;
                    _surfFleetTriageSlot = fullPick.Slot;
                    _surfFleetTriageCmd = $"+tv/{fullPick.Slot} recover go";
                    if (_surfFleetTriageBtnLbl != null)
                        _surfFleetTriageBtnLbl.text = $"RECOVER RIG #{fullPick.Slot} ({fullPick.HopperLoadedTonnes}t)";
                    if (_surfFleetTriageBtnImg != null)
                        _surfFleetTriageBtnImg.color = new Color(0.64f, 0.40f, 0.10f);
                }
                else if (bayUnloadPick != null)
                {
                    showFleetTriage = true;
                    _surfFleetTriageSlot = bayUnloadPick.Slot;
                    _surfFleetTriageCmd = $"+tv/{bayUnloadPick.Slot} unload go";
                    if (_surfFleetTriageBtnLbl != null)
                        _surfFleetTriageBtnLbl.text = $"UNLOAD RIG #{bayUnloadPick.Slot} ({bayUnloadPick.HopperLoadedTonnes}t)";
                    if (_surfFleetTriageBtnImg != null)
                        _surfFleetTriageBtnImg.color = new Color(0.64f, 0.40f, 0.10f);
                }
                else if (bayPick != null)
                {
                    showFleetTriage = true;
                    _surfFleetTriageSlot = bayPick.Slot;
                    _surfFleetTriageCmd = $"+tv/{bayPick.Slot} launch go";
                    if (_surfFleetTriageBtnLbl != null)
                        _surfFleetTriageBtnLbl.text = $"LAUNCH RIG #{bayPick.Slot} (BAY)";
                    if (_surfFleetTriageBtnImg != null)
                        _surfFleetTriageBtnImg.color = new Color(0.14f, 0.54f, 0.36f);
                }
            }
            if (_surfFleetTriageBtn != null)
            {
                _surfFleetTriageBtn.gameObject.SetActive(showFleetTriage);
                _surfFleetTriageBtn.interactable = showFleetTriage;
            }

            // Wave NH: Pocket Yield Portfolio Summary & Rich/Fair Filter Toggle
            var portfolio = _surface.ReadingPortfolio;
            SurfaceReadingPortfolioSnapshot = string.Empty;
            bool showReadingFilter = portfolio.TotalCount >= 2 && (portfolio.RichCount > 0 || portfolio.FairCount > 0);
            if (portfolio.TotalCount > 0)
            {
                string filterSuffix = _surface.ReadingFilterMode == TacSim.Surface.SurfaceReadingFilterMode.RichOnly
                    ? $" [FILTER: RICH {portfolio.FilteredCount}/{portfolio.TotalCount}]"
                    : (_surface.ReadingFilterMode == TacSim.Surface.SurfaceReadingFilterMode.RichAndFair
                        ? $" [FILTER: RICH+ {portfolio.FilteredCount}/{portfolio.TotalCount}]"
                        : string.Empty);
                SurfaceReadingPortfolioSnapshot = portfolio.SummaryText + filterSuffix;
            }
            if (_surfReadingFilterBtn != null)
            {
                _surfReadingFilterBtn.gameObject.SetActive(showReadingFilter);
                _surfReadingFilterBtn.interactable = showReadingFilter;
                if (showReadingFilter)
                {
                    if (_surfReadingFilterBtnLbl != null)
                    {
                        _surfReadingFilterBtnLbl.text = _surface.ReadingFilterMode switch
                        {
                            TacSim.Surface.SurfaceReadingFilterMode.RichAndFair => $"RICH+ ({portfolio.FilteredCount}/{portfolio.TotalCount})",
                            TacSim.Surface.SurfaceReadingFilterMode.RichOnly => $"RICH ({portfolio.FilteredCount}/{portfolio.TotalCount})",
                            _ => $"ALL POCKETS ({portfolio.TotalCount})"
                        };
                    }
                    if (_surfReadingFilterBtnImg != null)
                    {
                        _surfReadingFilterBtnImg.color = _surface.ReadingFilterMode switch
                        {
                            TacSim.Surface.SurfaceReadingFilterMode.RichOnly => new Color(0.62f, 0.44f, 0.10f),
                            TacSim.Surface.SurfaceReadingFilterMode.RichAndFair => new Color(0.14f, 0.48f, 0.36f),
                            _ => new Color(0.16f, 0.34f, 0.46f)
                        };
                    }
                }
            }

            bool showAutoRow = showAutoPlan || showStopRun || isRigInBay || showDump || showFleetTriage || showReadingFilter;
            if (_surfAutoOpsRow != null)
            {
                _surfAutoOpsRow.SetActive(showAutoRow);
                float autoTop = hasBestBeacon ? -180f : -152f;
                SetRect(_surfAutoOpsRow.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, autoTop - 24f), new Vector2(-10f, autoTop));
            }
            if (autoParts.Count > 0)
                SurfaceAutomationStatusSnapshot = string.Join(" · ", autoParts);

            if (_surfaceReadingsText != null)
            {
                // Below the row that begins at -208, whether the rows above it show or not.
                const float readingsTop = -236f;
                SetRect(_surfaceReadingsText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(12f, 10f), new Vector2(-12f, readingsTop));
            }

            float hopperFrac = _surface.HopperCapacityTonnes > 0
                ? Mathf.Clamp01(_surface.HopperLoadedTonnes / (float)_surface.HopperCapacityTonnes)
                : 0f;
            SetOverlaySlotStatus("Surface Rig", 2, $"{_surface.ChargeWords}%", 1f - Mathf.Clamp01((_surface.ChargePct ?? 100) / 100f), new Color(0.45f, 0.98f, 0.72f, 0.95f));
            SetOverlaySlotStatus("Surface Rig", 4, _surface.HopperLoadedTonnes > 0 ? $"{_surface.HopperLoadedTonnes}t" : "Empty", hopperFrac, new Color(0.55f, 0.90f, 1f, 0.95f));

            SurfaceRigButtonLabelsSnapshot = string.Empty;
            InactiveRigAlertCountForTests = 0;
            var inactiveRigAlerts = new List<string>(3);
            if (_surfaceRigRow != null)
            {
                var rigs = _surface.OwnedRigs;
                bool multiRig = rigs != null && rigs.Count >= 2;
                _surfaceRigRow.SetActive(multiRig);
                if (multiRig)
                {
                    var rigBtnSb = new StringBuilder(160);
                    for (int i = 0; i < _surfaceRigBtnImages.Count; i++)
                    {
                        if (i < rigs.Count)
                        {
                            var r = rigs[i];
                            _surfaceRigBtnSlots[i] = r.Slot;
                            bool sel = r.Slot == _surface.AddressedRigSlot;
                            Color rigBtnCol;
                            if (sel)
                                rigBtnCol = new Color(0.20f, 0.60f, 0.78f, 1f);
                            else if (r.IsLowBattery)
                                rigBtnCol = new Color(0.62f, 0.18f, 0.16f, 0.96f);
                            else if (r.IsHopperFull)
                                rigBtnCol = new Color(0.60f, 0.38f, 0.10f, 0.96f);
                            else
                                rigBtnCol = new Color(0.12f, 0.22f, 0.32f, 0.94f);
                            _surfaceRigBtnImages[i].color = rigBtnCol;

                            string hopSuffix = r.HopperCapacityTonnes > 0
                                ? $" · {r.HopperLoadedTonnes}/{r.HopperCapacityTonnes}t"
                                : string.Empty;
                            string alertTag = r.IsHopperFull && r.IsLowBattery
                                ? " FULL/LOW"
                                : (r.IsHopperFull ? " FULL" : (r.IsLowBattery ? " LOW" : string.Empty));
                            string bayTag = r.IsAway ? " AWAY" : r.IsInBay ? " BAY" : string.Empty;
                            string btnTxt = $"RIG {r.Slot} ({r.ChargeWords}%{hopSuffix}{alertTag}{bayTag})";
                            if (_surfaceRigBtnLabels[i] != null)
                                _surfaceRigBtnLabels[i].text = btnTxt;
                            if (rigBtnSb.Length > 0) rigBtnSb.Append(" | ");
                            rigBtnSb.Append(btnTxt);
                            _surfaceRigBtnImages[i].gameObject.SetActive(true);

                            if (!sel && r.NeedsAttention)
                            {
                                InactiveRigAlertCountForTests++;
                                string reason = r.IsHopperFull && r.IsLowBattery
                                    ? "HOPPER FULL · LOW BATTERY"
                                    : (r.IsHopperFull ? "HOPPER FULL" : $"LOW BATTERY ({r.ChargeWords}%)");
                                inactiveRigAlerts.Add($"<color=#FFAA44><b>[RIG {r.Slot} ALERT: {reason}]</b></color> Switch to Rig {r.Slot} to unload or recover.");
                            }
                        }
                        else
                        {
                            _surfaceRigBtnSlots[i] = 0;
                            _surfaceRigBtnImages[i].gameObject.SetActive(false);
                        }
                    }
                    SurfaceRigButtonLabelsSnapshot = rigBtnSb.ToString();
                }
            }

            var sb = new StringBuilder(384);
            HasSurfaceQuestChecklist = false;
            HighlightedSurfaceQuestStepForTests = string.Empty;
            _surfReturnPortId = string.Empty;
            if (_surfScanBtnBg != null) _surfScanBtnBg.color = new Color(0.14f, 0.44f, 0.54f);
            if (_surfSoundBtnBg != null) _surfSoundBtnBg.color = new Color(0.52f, 0.36f, 0.12f);
            var coreAsk = CoreAsk;
            // Without an order in it the rig has no room for the next core.
            bool canDrill = !isRigElsewhere && !isHopperFull && !isBatteryDead && coreAsk?.Yes.Length != 0;
            // Review B-144: Server has no 25% charge floor for core/drill; only disable when in bay, away, hopper full, or 0% dead battery.
            if (_surfMineBtn != null) SetRigButton(_surfMineBtn, canDrill);
            _surfaceSlotLabels[2] = coreAsk?.Label ?? "CORE / DRILL";
            if (_surfMineBtnLbl != null) _surfMineBtnLbl.text = _surfaceSlotLabels[2];
            if (_surfMineBtnBg != null) _surfMineBtnBg.color = !canDrill ? new Color(0.24f, 0.24f, 0.28f) : (isLowBattery ? new Color(0.52f, 0.34f, 0.12f) : new Color(0.14f, 0.52f, 0.34f));
            if (_surfUnloadBtnBg != null) _surfUnloadBtnBg.color = isHopperFull ? new Color(0.76f, 0.44f, 0.12f) : new Color(0.22f, 0.40f, 0.48f);
            if (_surfRecoverBtnBg != null) _surfRecoverBtnBg.color = isLowBattery ? new Color(0.76f, 0.22f, 0.18f) : new Color(0.28f, 0.28f, 0.44f);
            if (_surfReturnPortBtn != null) _surfReturnPortBtn.gameObject.SetActive(false);
            if (_tradeState?.Rigs.Field is { } field)
                sb.AppendLine($"<color=#FF7766><b>{MushProtocol.EscapeUnityRichText(field.Line)}</b></color>");
            TellOfTheCore(sb);
            if (isRigInBay)
                sb.AppendLine($"<color=#77FFBB><b>[IN VEHICLE BAY — LAUNCH RIG {_surface.AddressedRigSlot}]</b></color> Click LAUNCH RIG to drive down the ramp onto the site.");
            if (isHopperFull)
                sb.AppendLine($"<color=#FFCC55><b>[HOPPER FULL — UNLOAD/RECOVER]</b></color> Hopper at {_surface.HopperLoadedTonnes}/{_surface.HopperCapacityTonnes}t — unload at pad or recover rig.");
            if (isLowBattery)
                sb.AppendLine($"<color=#FF7766><b>[LOW BATTERY — RETURN TO PAD]</b></color> Rig charge at {_surface.ChargeWords}% — recover rig to recharge.");
            for (int a = 0; a < inactiveRigAlerts.Count; a++)
                sb.AppendLine(inactiveRigAlerts[a]);
            if (!string.IsNullOrEmpty(SurfaceFleetTriageSnapshot))
                sb.AppendLine($"<color=#77DDFF><b>{MushProtocol.EscapeUnityRichText(SurfaceFleetTriageSnapshot)}</b></color>");
            if (!string.IsNullOrEmpty(_surface.ActiveRunSummary))
            {
                string runProg = _surface.ActiveRunCyclesTotal > 0 ? $" [{_surface.ActiveRunCyclesDone}/{_surface.ActiveRunCyclesTotal}]" : string.Empty;
                string stopTag = _surface.ActiveRunStopping ? " (STOPPING)" : string.Empty;
                sb.AppendLine($"<color=#66DDFF><b>ACTIVE RUN{runProg}{stopTag}:</b></color> {MushProtocol.EscapeUnityRichText(_surface.ActiveRunSummary)}");
            }
            if (!string.IsNullOrEmpty(_surface.ActivePlanSummary))
            {
                string planProg = _surface.ActivePlanSteps > 0 ? $" [{_surface.ActivePlanStep}/{_surface.ActivePlanSteps}]" : string.Empty;
                sb.AppendLine($"<color=#88CCEE><b>FILL PLAN{planProg}:</b></color> {MushProtocol.EscapeUnityRichText(_surface.ActivePlanSummary)}");
            }
            SurfaceOreMarketSnapshot = string.Empty;
            SurfaceFleetExtractionSnapshot = string.Empty;
            long siteBestBidMinor = 0;
            int siteWantedT = 0;
            if (_tradeState != null && _tradeState.TryResolveWashFamilyOreMarket(_surface.ActiveOreFamily, out var siteOreQ))
            {
                siteBestBidMinor = siteOreQ.BestBidMinor;
                siteWantedT = siteOreQ.BestBidQty;
                long crPerT = (long)Math.Round(siteOreQ.BestBidMinor / 100.0);
                string hopperClause = string.Empty;
                // A hopper of many minerals is not worth so much of one ore, and the hold will not fill with one either.
                bool isMixed = _surface.HasEchoes || RigOf(_surface.AddressedRigSlot)?.Contents != null;
                if (!isMixed && _surface.HopperLoadedTonnes > 0)
                {
                    long hopCr = (long)Math.Round(siteOreQ.BestBidMinor * Math.Min(_surface.HopperLoadedTonnes, siteWantedT) / 100.0);
                    hopperClause = $" · Hopper ({_surface.HopperLoadedTonnes}t): ~{hopCr:0}cr";
                }
                else if (!isMixed && _surface.HopperCapacityTonnes > 0)
                {
                    long capCr = (long)Math.Round(siteOreQ.BestBidMinor * Math.Min(_surface.HopperCapacityTonnes, siteWantedT) / 100.0);
                    hopperClause = $" · Full {_surface.HopperCapacityTonnes}t Hopper: ~{capCr:0}cr";
                }
                string holdClause = !isMixed && siteOreQ.EstFullHoldMinor > 0
                    ? $" · Free Hold ({siteOreQ.FreeHoldTonnes}t): ~{Math.Round(siteOreQ.EstFullHoldMinor / 100.0):0}cr"
                    : string.Empty;
                SurfaceOreMarketSnapshot = $"SITE ORE MARKET: {siteOreQ.OreLabel} {crPerT:0}cr/t @ {siteOreQ.BestPortLabel}{hopperClause}{holdClause}";
                sb.AppendLine($"<color=#66EECC><b>SITE ORE MARKET:</b></color> {MushProtocol.EscapeUnityRichText(siteOreQ.OreLabel)} <b>{crPerT:0}cr/t</b> @ {MushProtocol.EscapeUnityRichText(siteOreQ.BestPortLabel)}{MushProtocol.EscapeUnityRichText(hopperClause)}{MushProtocol.EscapeUnityRichText(holdClause)}");
            }
            // Wave MS: Fleet-wide hopper extraction estimator & remaining loads to fill ship hold
            int fleetLoadedT = 0;
            int fleetCapT = 0;
            if (_surface.OwnedRigs != null && _surface.OwnedRigs.Count > 0)
            {
                for (int ri = 0; ri < _surface.OwnedRigs.Count; ri++)
                {
                    fleetLoadedT += Math.Max(0, _surface.OwnedRigs[ri].HopperLoadedTonnes);
                    fleetCapT += Math.Max(0, _surface.OwnedRigs[ri].HopperCapacityTonnes);
                }
            }
            else
            {
                fleetLoadedT = Math.Max(0, _surface.HopperLoadedTonnes);
                fleetCapT = Math.Max(0, _surface.HopperCapacityTonnes);
            }
            int freeHoldEstT = _surface.HoldUnreservedTonnes > 0
                ? _surface.HoldUnreservedTonnes.Value
                : (_tradeState != null && _tradeState.HoldMassLimitTonnes > 0
                    ? Math.Max(0, _tradeState.HoldMassLimitTonnes - _tradeState.HoldMassTonnes)
                    : 0);
            int unitCapT = _surface.HopperCapacityTonnes > 0 ? _surface.HopperCapacityTonnes : fleetCapT;
            if (fleetCapT > 0)
            {
                int remToFillT = Math.Max(0, freeHoldEstT - fleetLoadedT);
                int estLoads = (remToFillT > 0 && unitCapT > 0)
                    ? (int)Math.Ceiling(remToFillT / (double)unitCapT)
                    : 0;
                var told = _surface.OwnedRigs?.Select(rig => RigOf(rig.Slot)).Where(rig => rig?.Contents != null).ToList();
                string fleetValPart = _surface.HasEchoes || told?.Count > 0
                    ? (told?.Sum(rig => rig.HopperWorth) is long worth && worth > 0 ? $" (~{worth}cr)" : string.Empty)
                    : (fleetLoadedT > 0 && siteBestBidMinor > 0)
                    ? $" (~{Math.Round(siteBestBidMinor * Math.Min(fleetLoadedT, siteWantedT) / 100.0):0}cr)"
                    : string.Empty;
                string loadsPart = freeHoldEstT > 0
                    ? (estLoads > 0
                        ? $" · ~{estLoads} {(estLoads == 1 ? "load" : "loads")} to fill {freeHoldEstT}t hold"
                        : $" · Hold fill ready ({freeHoldEstT}t free)")
                    : string.Empty;
                SurfaceFleetExtractionSnapshot = $"FLEET HOPPERS: {fleetLoadedT}/{fleetCapT}t{fleetValPart}{loadsPart}";
                sb.AppendLine($"<color=#99DDFF><b>FLEET HOPPERS:</b></color> {fleetLoadedT}/{fleetCapT}t{MushProtocol.EscapeUnityRichText(fleetValPart)}{MushProtocol.EscapeUnityRichText(loadsPart)}");
            }
            if (!string.IsNullOrEmpty(SurfaceReadingPortfolioSnapshot))
            {
                sb.AppendLine($"<color=#FFDD77><b>{MushProtocol.EscapeUnityRichText(SurfaceReadingPortfolioSnapshot)}</b></color>");
            }
            string recommendedFam = string.Empty;
            QuestSurfaceMiningStatus activeQuestMine = default;
            bool hasIncompleteQuestMine = false;
            if (_questJournal != null && _questJournal.TryGetActiveSurfaceMiningStatus(out var qMine))
            {
                activeQuestMine = qMine;
                hasIncompleteQuestMine = !qMine.MineDone;
                HasSurfaceQuestChecklist = true;
                Color questGold = new Color(0.72f, 0.54f, 0.12f);
                bool hasStowage = _tradeState != null && !string.IsNullOrEmpty(_tradeState.ShipHullId);
                int holdOre = _tradeState != null ? _tradeState.GetHoldCommodityQuantity(qMine.TargetOreSlug) : 0;
                bool oreStowedInHold = qMine.MineDone && holdOre > 0 && _surface.HopperLoadedTonnes <= 0;
                bool needsRigRecovery = qMine.MineDone && !oreStowedInHold && (hasStowage || _surface.HopperLoadedTonnes > 0);
                if (_questJournal.TryGetPadAct(out var padAct) && padAct.Step == TacSimPadStep.Drive)
                {
                    HighlightedSurfaceQuestStepForTests = "drive";
                }
                else if (!qMine.ScanDone)
                {
                    HighlightedSurfaceQuestStepForTests = "scan";
                    if (_surfScanBtnBg != null) _surfScanBtnBg.color = questGold;
                }
                else if (!qMine.SoundDone)
                {
                    HighlightedSurfaceQuestStepForTests = "sound";
                    if (_surfSoundBtnBg != null) _surfSoundBtnBg.color = questGold;
                }
                else if (!qMine.MineDone)
                {
                    HighlightedSurfaceQuestStepForTests = "mine";
                    if (_surfMineBtnBg != null) _surfMineBtnBg.color = questGold;
                }
                else if (oreStowedInHold)
                {
                    HighlightedSurfaceQuestStepForTests = "return";
                }
                else
                {
                    HighlightedSurfaceQuestStepForTests = "recover";
                    if (_surfRecoverBtnBg != null)
                        _surfRecoverBtnBg.color = needsRigRecovery
                            ? new Color(0.76f, 0.22f, 0.18f)
                            : questGold;
                }
                if (!qMine.MineDone)
                    recommendedFam = qMine.RecommendedFamily ?? string.Empty;

                string scanMark = qMine.ScanDone ? "<color=#55EE99>[✓]</color>" : "<color=#99BBCC>[ ]</color>";
                string soundMark = qMine.SoundDone ? "<color=#55EE99>[✓]</color>" : "<color=#99BBCC>[ ]</color>";
                string mineMark = qMine.MineDone ? "<color=#55EE99>[✓]</color>" : "<color=#99BBCC>[ ]</color>";
                var trackedMine = _questJournal.GetTrackedActiveQuest();
                int stepNo = TacSimQuestJournal.GuidedStepNumber(trackedMine?.Key);
                string stepTag = TacSimQuestJournal.StepSuffix(stepNo);
                string oreName = (qMine.TargetOreSlug ?? string.Empty).Replace('_', ' ');
                string holdStatusBadge = qMine.MineDone
                    ? (oreStowedInHold
                        ? "   <color=#55EE99><b>[ORE HOLD READY]</b></color>"
                        : "   <color=#FF7766><b>[RECOVER RIG FIRST]</b></color>")
                    : string.Empty;
                sb.AppendLine($"<color=#FFDD44><b>[QUEST]{stepTag} {MushProtocol.EscapeUnityRichText(qMine.QuestTitle)}</b></color>");
                sb.AppendLine($"{scanMark} Scan Site   {soundMark} Sound Pocket   {mineMark} Mine {MushProtocol.EscapeUnityRichText(qMine.TargetOreSlug)}");
                sb.AppendLine($"<color=#FFEE88>Hold: {holdOre}t {MushProtocol.EscapeUnityRichText(oreName)}   |   Hopper: {_surface.HopperLoadedTonnes}t</color>{holdStatusBadge}");
                string runOre = RigOf(_surface.AddressedRigSlot)?.Doing?.RunOre ?? string.Empty;
                if (qMine.HasMineStep && !qMine.MineDone && runOre.Length > 0 && oreName.Length > 0 && runOre != oreName)
                    sb.AppendLine($"<color=#FFAA55><b>THIS RUN DRILLS {MushProtocol.EscapeUnityRichText(runOre.ToUpperInvariant())}.</b> The quest needs {MushProtocol.EscapeUnityRichText(oreName)}.</color>");
                if (!oreStowedInHold)
                    sb.AppendLine($"<color=#77DDFF>{MushProtocol.EscapeUnityRichText(_questJournal.PrepLine(qMine))}</color>");
                if (!needsRigRecovery && TryResolvePostMineReturnPort(qMine, out string retPortId, out string retPortLabel))
                {
                    bool surfHullWrecked = _space != null && _space.IsHullWrecked;
                    bool surfDocking = _space != null && _space.IsDockingActive;
                    bool canReturnPlan = !surfHullWrecked && !surfDocking;
                    _surfReturnPortId = retPortId;
                    if (_surfReturnPortBtnLbl != null)
                        _surfReturnPortBtnLbl.text = surfHullWrecked
                            ? "HULL WRECKED"
                            : (surfDocking ? "DOCKING" : $"RETURN: {retPortId.ToUpperInvariant()}");
                    if (_surfReturnPortBtn != null)
                    {
                        _surfReturnPortBtn.gameObject.SetActive(true);
                        _surfReturnPortBtn.interactable = canReturnPlan;
                        var retImg = _surfReturnPortBtn.GetComponent<Image>();
                        if (retImg != null)
                            retImg.color = !canReturnPlan
                                ? new Color(0.28f, 0.16f, 0.18f)
                                : (oreStowedInHold ? questGold : new Color(0.18f, 0.56f, 0.34f));
                    }
                    sb.AppendLine($"<color=#66FFAA><b>Return:</b> {MushProtocol.EscapeUnityRichText(retPortLabel)} (+ship/plan {MushProtocol.EscapeUnityRichText(retPortId)})</color>");
                    if (oreStowedInHold && hasStowage)
                    {
                        sb.AppendLine(TacSimQuestJournal.DepartureMarkup(_tradeState, retPortId));
                    }
                }
            }
            else if (_tradeState != null && !string.IsNullOrEmpty(_tradeState.ShipHullId))
            {
                // Wave 189: Sandbox prospector live ship return vitals, ore payout, & hopper recovery guard
                int tankT = Mathf.Max(0, _tradeState.TankTonnes);
                int tankMaxT = Mathf.Max(0, _tradeState.TankLimitTonnes);
                int storesD = Mathf.Max(0, _tradeState.StoresCrewDays);
                int holdT = Mathf.Max(0, _tradeState.HoldMassTonnes);
                int holdMaxT = Mathf.Max(0, _tradeState.HoldMassLimitTonnes);
                sb.AppendLine($"Fuel {tankT}/{tankMaxT}t | Stores {storesD}d | Hold {holdT}/{holdMaxT}t");

                bool hasPayout = _tradeState.TryEstimateBestDestinationCargoPayout(out string bestPortId, out var bestPay);
                string retPortId = hasPayout ? bestPortId : "ceres";
                string retPortLabel = hasPayout ? bestPay.DestinationLabel : "Ceres Freeport";
                if (hasPayout)
                {
                    sb.AppendLine($"<color=#66FFAA><b>Stowed Cargo:</b> {MushProtocol.EscapeUnityRichText(bestPay.ItemSummary)} · Est. ~{bestPay.EstimatedGrossMinor / 100}cr at {MushProtocol.EscapeUnityRichText(bestPay.DestinationLabel)}</color>");
                }

                if (_surface.HopperLoadedTonnes > 0)
                {
                    if (_surfRecoverBtnBg != null)
                        _surfRecoverBtnBg.color = new Color(0.76f, 0.42f, 0.14f);
                    sb.AppendLine($"<color=#FFCC66><b>Rig Hopper:</b> {_surface.HopperLoadedTonnes}t — recover rig (+tv/{_surface.AddressedRigSlot} recover go) before undocking</color>");
                }
                else if (holdT > 0 || hasPayout)
                {
                    bool surfHullWrecked = _space != null && _space.IsHullWrecked;
                    bool surfDocking = _space != null && _space.IsDockingActive;
                    bool canReturnPlan = !surfHullWrecked && !surfDocking;
                    _surfReturnPortId = retPortId;
                    if (_surfReturnPortBtnLbl != null)
                        _surfReturnPortBtnLbl.text = surfHullWrecked
                            ? "HULL WRECKED"
                            : (surfDocking ? "DOCKING" : $"Return: {retPortId.ToUpperInvariant()}");
                    if (_surfReturnPortBtn != null)
                    {
                        _surfReturnPortBtn.gameObject.SetActive(true);
                        _surfReturnPortBtn.interactable = canReturnPlan;
                        var retImg = _surfReturnPortBtn.GetComponent<Image>();
                        if (retImg != null)
                            retImg.color = !canReturnPlan
                                ? new Color(0.28f, 0.16f, 0.18f)
                                : new Color(0.18f, 0.56f, 0.34f);
                    }
                    sb.AppendLine($"<color=#66FFAA><b>Return:</b> {MushProtocol.EscapeUnityRichText(retPortLabel)} (+ship/plan {MushProtocol.EscapeUnityRichText(retPortId)})</color>");
                }
            }
            for (int i = 0; i < _familyBtnLabels.Count && i < SurfaceFamilyNames.Length; i++)
            {
                if (_familyBtnLabels[i] == null) continue;
                string famUp = SurfaceFamilyNames[i].ToUpperInvariant();
                bool isQuestFam = !string.IsNullOrEmpty(recommendedFam) &&
                                  string.Equals(SurfaceFamilyNames[i], recommendedFam, StringComparison.OrdinalIgnoreCase);
                _familyBtnLabels[i].text = isQuestFam ? $"[Q] {famUp}" : famUp;
            }

            // Key 7 is the button for the port as long as there is one.
            _surfaceSlotChrome[6].Number.gameObject.SetActive(!IsSurfaceReturnPortButtonVisible);
            RefreshSurfacePipelineStrip(HasSurfaceQuestChecklist ? activeQuestMine : (QuestSurfaceMiningStatus?)null);
            if (_surface.StatusSummaryLine.Length > 0) sb.AppendLine($"<color=#FFEE77>{MushProtocol.EscapeUnityRichText(_surface.StatusSummaryLine)}</color>");
            if (!string.IsNullOrEmpty(_surface.ActiveRunSummary))
                sb.AppendLine($"<color=#66FFAA>[RUN] {MushProtocol.EscapeUnityRichText(_surface.ActiveRunSummary)}</color>");
            if (!string.IsNullOrEmpty(_surface.ActivePlanSummary))
                sb.AppendLine($"<color=#77DDFF>[PLAN] {MushProtocol.EscapeUnityRichText(_surface.ActivePlanSummary)}</color>");
            if (!string.IsNullOrEmpty(_surface.ActiveQueuedSummary))
                sb.AppendLine($"<color=#FFCC66>[QUEUED] {MushProtocol.EscapeUnityRichText(_surface.ActiveQueuedSummary)}</color>");
            if (!string.IsNullOrEmpty(_surface.PresenceLine))
                sb.AppendLine($"<color=#FFAA88>{MushProtocol.EscapeUnityRichText(_surface.PresenceLine)}</color>");
            var lines = _surface.RecentSiteLines;
            if (hasIncompleteQuestMine && lines.Count > 0)
            {
                string slug = (activeQuestMine.TargetOreSlug ?? string.Empty).ToLowerInvariant();
                string spaced = slug.Replace('_', ' ');
                string fam = (activeQuestMine.RecommendedFamily ?? string.Empty).ToLowerInvariant();
                var matchedIdx = new List<int>(3);
                for (int i = lines.Count - 1; i >= 0 && matchedIdx.Count < 3; i--)
                {
                    string low = (lines[i] ?? string.Empty).ToLowerInvariant();
                    if ((!string.IsNullOrEmpty(slug) && low.Contains(slug, StringComparison.Ordinal)) ||
                        (!string.IsNullOrEmpty(spaced) && low.Contains(spaced, StringComparison.Ordinal)) ||
                        (!string.IsNullOrEmpty(fam) && low.Contains(fam, StringComparison.Ordinal)))
                    {
                        matchedIdx.Add(i);
                    }
                }
                matchedIdx.Reverse();
                for (int m = 0; m < matchedIdx.Count; m++)
                {
                    sb.AppendLine("<color=#FFDD44><b>[QUEST]</b></color> " + MushProtocol.EscapeUnityRichText(lines[matchedIdx[m]]));
                }
                int remaining = 3 - matchedIdx.Count;
                if (remaining > 0)
                {
                    var otherIdx = new List<int>(remaining);
                    for (int i = lines.Count - 1; i >= 0 && otherIdx.Count < remaining; i--)
                    {
                        if (!matchedIdx.Contains(i))
                            otherIdx.Add(i);
                    }
                    otherIdx.Reverse();
                    for (int k = 0; k < otherIdx.Count; k++)
                        sb.AppendLine("• " + MushProtocol.EscapeUnityRichText(lines[otherIdx[k]]));
                }
            }
            else
            {
                for (int i = Mathf.Max(0, lines.Count - 3); i < lines.Count; i++)
                    sb.AppendLine("• " + MushProtocol.EscapeUnityRichText(lines[i]));
            }
            sb.Append("<color=#88CCFF>[WASD / LMB Terrain] Drive   [RMB + Scroll] Orbit   [G] Ground Chart</color>");
            _surfaceReadingsText.text = sb.ToString();
        }

        public bool TriggerSurfacePipelineNextStage()
        {
            if (_surfaceHudRoot == null || !_surfaceHudRoot.activeSelf) return false;
            if (_questJournal != null && _questJournal.TryGetPadAct(out var padAct))
            {
                if (padAct.Command.Length > 0) OnCommandRequested?.Invoke(padAct.Command);
                return padAct.Command.Length > 0;
            }
            if (SurfacePipelineStageIndex == 2) return DriveToPocket();
            string cmd = SurfacePipelineStageIndex switch
            {
                0 => "surface:scan",
                1 => "surface:sound",
                3 => DrillOrder,
                4 => "surface:recover",
                _ => !string.IsNullOrEmpty(_surfReturnPortId) ? TacSimPassages.Command(_tradeState, "+ship/plan", _surfReturnPortId) : string.Empty
            };
            if (string.IsNullOrEmpty(cmd)) return false;
            OnCommandRequested?.Invoke(cmd);
            return true;
        }

        private bool KnowsWhereToDrive =>
            (_questJournal != null && _questJournal.TryGetPadAct(out var act) && act.Step == TacSimPadStep.Drive) || _surface.TryFindBestOreBeacon(out _, out _, out _);

        /// <summary>To the pocket of the quest, or else to the best one that is known.</summary>
        private bool DriveToPocket()
        {
            if (_questJournal == null || !_questJournal.TryGetPadAct(out var act) || act.Step != TacSimPadStep.Drive)
                return _surface != null && _surface.DriveToBestOreBeacon();
            OnCommandRequested?.Invoke(act.Command);
            return true;
        }

        private void RefreshSurfacePipelineStrip(QuestSurfaceMiningStatus? qMine)
        {
            if (_surfPipeBtnImages.Count < 5 || _surface == null)
                return;

            bool scanDone;
            bool soundDone;
            bool driveDone;
            bool drillDone;
            bool recoverDone;

            if (qMine.HasValue)
            {
                var q = qMine.Value;
                scanDone = q.ScanDone;
                soundDone = q.SoundDone;
                drillDone = q.MineDone;
                int holdOre = _tradeState != null ? _tradeState.GetHoldCommodityQuantity(q.TargetOreSlug) : 0;
                recoverDone = q.MineDone && holdOre > 0 && _surface.HopperLoadedTonnes <= 0;
            }
            else
            {
                bool hasReadings = _surface.ReadingPortfolio.TotalCount > 0;
                bool hasSounded = _surface.HasSoundedPocket;
                bool hopperHasOre = _surface.HopperLoadedTonnes > 0;
                scanDone = hasReadings || hopperHasOre;
                soundDone = hasSounded || hopperHasOre;
                drillDone = hopperHasOre;
                recoverDone = false;
            }

            // While the drill asks, its hole is not done.
            bool isAsked = CoreAsk?.Yes.Length > 0;
            drillDone &= !isAsked;
            // Without a map nobody can say that a pocket is far.
            driveDone = drillDone || isAsked || (soundDone && !(_surface.PocketMetres() > TacSimSiteReading.PocketMetres));
            int nextStage = !scanDone ? 0 : (!soundDone ? 1 : (!driveDone ? 2 : (!drillDone ? 3 : (!recoverDone ? 4 : 5))));
            if (_questJournal != null && _questJournal.TryGetPadAct(out var padAct))
            {
                switch (padAct.Step)
                {
                    case TacSimPadStep.Scan: nextStage = 0; break;
                    case TacSimPadStep.Sound: nextStage = 1; break;
                    case TacSimPadStep.Drive: nextStage = 2; break;
                    case TacSimPadStep.Mine: nextStage = 3; break;
                    case TacSimPadStep.Recover: nextStage = 4; break;
                }
            }
            SurfacePipelineStageIndex = nextStage;

            string[] baseLabels = { "1. SCAN", "2. SOUND", "3. DRIVE", CoreAsk == null ? "4. DRILL" : "4. DEEPER", "5. RECOVER" };
            bool[] doneFlags = { scanDone, soundDone, driveDone, drillDone, recoverDone };
            Color colDone = new Color(0.12f, 0.46f, 0.30f, 0.96f);
            Color colActive = new Color(0.74f, 0.52f, 0.10f, 0.98f);
            Color colRecoverUrgent = new Color(0.76f, 0.24f, 0.18f, 0.98f);
            Color colPending = new Color(0.10f, 0.18f, 0.26f, 0.90f);

            var snapParts = new List<string>(5);
            for (int i = 0; i < 5; i++)
            {
                bool isNext = i == nextStage;
                bool isDone = doneFlags[i] && !isNext;
                string prefix = isDone ? "✓ " : (isNext ? "▸ " : "");
                string txt = prefix + baseLabels[i];
                if (_surfPipeBtnLabels[i] != null)
                    _surfPipeBtnLabels[i].text = txt;
                if (i == 2) SetRigButton(_surfPipeBtnImages[i].GetComponent<Button>(), KnowsWhereToDrive);
                if (i == 3) SetRigButton(_surfPipeBtnImages[i].GetComponent<Button>(), CoreAsk?.Yes.Length != 0);
                if (_surfPipeBtnImages[i] != null)
                {
                    _surfPipeBtnImages[i].color = isDone
                        ? colDone
                        : (isNext
                            ? (i == 4 ? colRecoverUrgent : colActive)
                            : colPending);
                }
                snapParts.Add(txt);
            }
            SurfacePipelineSnapshot = string.Join(" -> ", snapParts);
        }
    }
}
