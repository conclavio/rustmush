using System;
using System.Collections.Generic;
using TacSim.Arena;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.Surface;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    public enum TacticalOverviewFilter
    {
        All = 0,
        Primary = 1,   // Space: Ships | Surface: Rich Ore | Arena: Hostiles
        Secondary = 2, // Space: Rocks | Surface: All Readings | Arena: Friendlies
        Hostiles = 3   // Space only: Hostile ships only (parity with Web orbital Hostiles filter)
    }

    public readonly struct OverviewRowEntry
    {
        public readonly string Id;
        public readonly string DisplayName;
        public readonly string DistanceText;
        public readonly float SortDistance;
        public readonly string Badge;
        public readonly Color AccentColor;
        public readonly bool IsLocked;
        public readonly bool IsRock;
        public readonly bool IsDerelict;
        public readonly bool IsFriendly;
        public readonly bool IsNeutral;
        public readonly bool IsQuestTarget;
        public readonly int SurfaceCellX;
        public readonly int SurfaceCellY;
        public readonly int SpectatorRosterIndex;

        public OverviewRowEntry(
            string id,
            string displayName,
            string distanceText,
            float sortDistance,
            string badge,
            Color accentColor,
            bool isLocked = false,
            bool isRock = false,
            int surfaceCellX = -1,
            int surfaceCellY = -1,
            bool isQuestTarget = false,
            bool isDerelict = false,
            int spectatorRosterIndex = -1,
            bool isFriendly = false,
            bool isNeutral = false)
        {
            Id = id ?? string.Empty;
            DisplayName = displayName ?? string.Empty;
            DistanceText = distanceText ?? string.Empty;
            SortDistance = sortDistance;
            Badge = badge ?? string.Empty;
            AccentColor = accentColor;
            IsLocked = isLocked;
            IsRock = isRock;
            IsDerelict = isDerelict;
            IsFriendly = isFriendly;
            IsNeutral = isNeutral;
            IsQuestTarget = isQuestTarget;
            SurfaceCellX = surfaceCellX;
            SurfaceCellY = surfaceCellY;
            SpectatorRosterIndex = spectatorRosterIndex;
        }
    }

    /// <summary>
    /// EVE Online / Homeworld-style `[T]` Live Sortable Tactical Overview Drawer.
    /// Docks cleanly on the left edge beneath `UnitFrames` (`y = -428..-172`) with zero overlap
    /// against Minimap, CommsDrawer, SpaceFireCard, or Docking HUD.
    /// - Orbital Space: nearest-sorted Ships, Hostiles, Asteroids &amp; Torpedoes with 1-click Lock / Approach.
    /// - Planetary Surface: nearest-sorted Scanned Ore Pockets with 1-click Rover Drive-To (`+tv/drive`).
    /// - OOC Arena: nearest-sorted Enemy/Friendly Vehicles with Hit % and 1-click Lock.
    /// </summary>
    public sealed class TacSimTacticalOverview : MonoBehaviour
    {
        public event Action<string, bool> OnSpaceRowClicked;       // (id, isRock)
        public event Action<string, bool> OnSpaceRowSecondaryAct;  // (id, isRock -> match vel / beam)
        public event Action<string> OnSpaceDerelictTowClicked;     // (derelictId -> +helm/tow)
        public event Action<string> OnSpaceFriendlyHailClicked;    // (friendlyId -> +tac/hail)
        public event Action<int, int> OnSurfaceBeaconDriveClicked; // (siteX, siteY)
        public event Action<string> OnArenaContactLockClicked;     // (designator)
        public event Action<string> OnArenaContactScanClicked;     // (designator)
        public event Action<int> OnArenaSpectatorUnitSelected;     // (rosterIndex -> SelectReplayFocusUnit)

        private const int MaxVisibleRows = 7;

        private sealed class PooledRow
        {
            public GameObject Root;
            public Image Bg;
            public Button RowBtn;
            public Text Label;
            public Button ActBtn;
            public Text ActLabel;
            public OverviewRowEntry BoundEntry;
        }

        private Font _font;
        private GameObject _root;
        private RectTransform _rootRect;
        private GameObject _body;
        private Text _headerText;
        private Text _collapseBtnLabel;
        private Text _sortBtnLabel;
        private Button _lockBestBtn;
        private Image _lockBestBtnImg;
        private readonly Button[] _filterButtons = new Button[4];
        private readonly Image[] _filterImages = new Image[4];
        private readonly Text[] _filterLabels = new Text[4];
        private readonly List<PooledRow> _rowPool = new List<PooledRow>(MaxVisibleRows);
        private readonly List<OverviewRowEntry> _entries = new List<OverviewRowEntry>(32);
        private Text _emptyLabel;

        private SpaceFlightController _space;
        private SurfaceMiningController _surface;
        private OocArenaController _arena;
        private TacSimActiveStage _activeStage = TacSimActiveStage.StationWalk;
        private bool _userEnabled = true;
        private bool _collapsed;
        private bool _avoidMidLeftMinimap;
        private bool _sortArenaByOdds;
        private float _nextSyncAt;

        public TacticalOverviewFilter ActiveFilter { get; private set; } = TacticalOverviewFilter.All;
        public bool IsVisible => _root != null && _root.activeSelf;
        public bool IsUserEnabled => _userEnabled;
        public bool IsCollapsed => _collapsed;
        public bool IsAvoidingMidLeftMinimap => _avoidMidLeftMinimap;
        public bool SortArenaByOdds => _sortArenaByOdds;
        public int VisibleRowCount { get; private set; }
        public int TotalEntryCount => _entries.Count;
        public int QuestEntryCount { get; private set; }
        public string FirstRowId => _entries.Count > 0 ? _entries[0].Id : string.Empty;
        public string FirstRowDisplayName => _entries.Count > 0 ? _entries[0].DisplayName : string.Empty;
        public string FirstRowBadge => _entries.Count > 0 ? _entries[0].Badge : string.Empty;
        public string FirstRowDistanceText => _entries.Count > 0 ? _entries[0].DistanceText : string.Empty;
        public string FirstRowActionLabelForTests => VisibleRowCount > 0 && _rowPool.Count > 0 && _rowPool[0].ActLabel != null ? (_rowPool[0].ActLabel.text ?? string.Empty) : string.Empty;
        public string GetRowActionLabelForTests(int index) =>
            index >= 0 && index < VisibleRowCount && index < _rowPool.Count && _rowPool[index].ActLabel != null
                ? (_rowPool[index].ActLabel.text ?? string.Empty)
                : string.Empty;
        public bool IsRowPrimaryInteractableForTests(int index) =>
            index >= 0 && index < VisibleRowCount && index < _rowPool.Count && _rowPool[index].RowBtn != null && _rowPool[index].RowBtn.interactable;
        public bool IsRowSecondaryInteractableForTests(int index) =>
            index >= 0 && index < VisibleRowCount && index < _rowPool.Count && _rowPool[index].ActBtn != null && _rowPool[index].ActBtn.interactable;
        public string SortButtonLabelForTests => _sortBtnLabel != null ? (_sortBtnLabel.text ?? string.Empty) : string.Empty;
        public bool IsLockBestInteractable => _lockBestBtn != null && _lockBestBtn.interactable;
        public bool IsLockBestAlreadyLockedSnapshot { get; private set; }

        public void BuildDrawer(Transform hudRoot, Font sharedFont)
        {
            _font = sharedFont != null ? sharedFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _rowPool.Clear();

            // Left edge below UnitFrames (compact 224px height so 125-150% UI scale keeps clear breathing room above CommsDrawer)
            _root = CreatePanel(
                hudRoot,
                "TacticalOverviewDrawer",
                new Vector2(0f, 1f),
                new Vector2(0f, 1f),
                new Vector2(16f, -396f),
                new Vector2(316f, -172f),
                new Color(0.03f, 0.06f, 0.10f, 0.90f));
            _rootRect = _root.GetComponent<RectTransform>();

            var hdr = CreatePanel(_root.transform, "OverviewHeader", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -24f), Vector2.zero, new Color(0.06f, 0.13f, 0.21f, 0.96f));
            _headerText = CreateText(hdr.transform, "TACTICAL OVERVIEW [T]", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.48f, 0.92f, 1f));
            SetRect(_headerText.rectTransform, Vector2.zero, Vector2.one, new Vector2(8f, 0f), new Vector2(-120f, 0f));

            _lockBestBtn = CreateSmallButton(hdr.transform, "BEST", new Color(0.56f, 0.20f, 0.16f), () => LockBestTargetForStage(), out _);
            _lockBestBtnImg = _lockBestBtn.GetComponent<Image>();
            SetRect(_lockBestBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-116f, 2f), new Vector2(-76f, -2f));
            _lockBestBtn.gameObject.SetActive(false);

            var sortBtn = CreateSmallButton(hdr.transform, "DIST", new Color(0.14f, 0.28f, 0.42f), ToggleSortMode, out _sortBtnLabel);
            SetRect(sortBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-72f, 2f), new Vector2(-30f, -2f));

            var colBtn = CreateSmallButton(hdr.transform, "—", new Color(0.16f, 0.28f, 0.40f), ToggleCollapsed, out _collapseBtnLabel);
            SetRect(colBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-26f, 2f), new Vector2(-2f, -2f));

            _body = CreatePanel(_root.transform, "OverviewBody", Vector2.zero, Vector2.one, Vector2.zero, new Vector2(0f, -24f), Color.clear);

            // Filter bar
            var fBar = CreatePanel(_body.transform, "FilterBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(6f, -24f), new Vector2(-6f, -3f), Color.clear);
            var hlg = fBar.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 4f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;

            string[] defFilters = { "ALL", "SHIPS", "ROCKS", "FOES" };
            for (int i = 0; i < 4; i++)
            {
                var captured = (TacticalOverviewFilter)i;
                var fb = CreateSmallButton(fBar.transform, defFilters[i], new Color(0.11f, 0.20f, 0.30f), () => SetFilter(captured), out _filterLabels[i]);
                _filterButtons[i] = fb;
                _filterImages[i] = fb.GetComponent<Image>();
                if (i == 3) fb.gameObject.SetActive(false);
            }

            // Rows container
            var rowsBox = CreatePanel(_body.transform, "OverviewRows", Vector2.zero, Vector2.one, new Vector2(6f, 6f), new Vector2(-6f, -28f), new Color(0.02f, 0.04f, 0.08f, 0.85f));
            var vlg = rowsBox.AddComponent<VerticalLayoutGroup>();
            vlg.spacing = 3f;
            vlg.padding = new RectOffset(4, 4, 4, 4);
            vlg.childControlWidth = true;
            vlg.childControlHeight = false;
            vlg.childForceExpandWidth = true;
            vlg.childForceExpandHeight = false;

            for (int i = 0; i < MaxVisibleRows; i++)
            {
                var rowGo = CreatePanel(rowsBox.transform, $"OvRow_{i}", new Vector2(0f, 1f), new Vector2(1f, 1f), Vector2.zero, new Vector2(0f, 25f), new Color(0.06f, 0.11f, 0.18f, 0.92f));
                rowGo.GetComponent<RectTransform>().sizeDelta = new Vector2(0f, 25f);
                var img = rowGo.GetComponent<Image>();
                img.raycastTarget = true;
                var rowBtn = rowGo.AddComponent<Button>();
                rowBtn.targetGraphic = img;

                var lbl = CreateText(rowGo.transform, string.Empty, 10, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                lbl.supportRichText = true;
                SetRect(lbl.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 0f), new Vector2(-56f, 0f));

                var row = new PooledRow { Root = rowGo, Bg = img, RowBtn = rowBtn, Label = lbl };
                rowBtn.onClick.AddListener(() => HandlePrimaryRowClick(row.BoundEntry));

                row.ActBtn = CreateSmallButton(rowGo.transform, "ACT", new Color(0.16f, 0.42f, 0.54f), () => HandleSecondaryRowClick(row.BoundEntry), out row.ActLabel);
                SetRect(row.ActBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-52f, 2f), new Vector2(-3f, -2f));

                rowGo.SetActive(false);
                _rowPool.Add(row);
            }

            _emptyLabel = CreateText(rowsBox.transform, "No contacts / readings in sensor range.", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.60f, 0.74f, 0.86f));
            SetRect(_emptyLabel.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 6f), new Vector2(-6f, -6f));

            RefreshFilterVisuals();
            _root.SetActive(false);
        }

        public void BindControllers(SpaceFlightController space, SurfaceMiningController surface, OocArenaController arena)
        {
            _space = space;
            _surface = surface;
            _arena = arena;
        }

        public void ResetSessionState()
        {
            _entries.Clear();
            VisibleRowCount = 0;
            ActiveFilter = TacticalOverviewFilter.All;
            _userEnabled = true;
            _collapsed = false;
            _avoidMidLeftMinimap = false;
            _sortArenaByOdds = false;
            if (_sortBtnLabel != null) _sortBtnLabel.text = "DIST";
            ApplyDrawerBounds();
            if (_root != null) _root.SetActive(false);
        }

        public void ToggleVisible()
        {
            _userEnabled = !_userEnabled;
            SyncOverview(_activeStage, forceImmediate: true);
        }

        public void SetFilter(TacticalOverviewFilter filter)
        {
            ActiveFilter = filter;
            RefreshFilterVisuals();
            SyncOverview(_activeStage, forceImmediate: true);
        }

        public void ToggleSortMode()
        {
            _sortArenaByOdds = !_sortArenaByOdds;
            if (_sortBtnLabel != null)
                _sortBtnLabel.text = _sortArenaByOdds
                    ? (_activeStage == TacSimActiveStage.ShipHelmSeated ? "THRT" : "ODDS")
                    : "DIST";
            SyncOverview(_activeStage, forceImmediate: true);
        }

        public void SetAvoidMidLeftMinimap(bool avoid)
        {
            if (_avoidMidLeftMinimap == avoid) return;
            _avoidMidLeftMinimap = avoid;
            ApplyDrawerBounds();
        }

        public void ToggleCollapsed()
        {
            _collapsed = !_collapsed;
            if (_body != null) _body.SetActive(!_collapsed);
            if (_collapseBtnLabel != null) _collapseBtnLabel.text = _collapsed ? "+" : "—";
            ApplyDrawerBounds();
        }

        private void ApplyDrawerBounds()
        {
            if (_rootRect == null) return;
            float xLeft = _avoidMidLeftMinimap ? 242f : 16f;
            float xRight = xLeft + 300f;
            float yBot = _collapsed ? -196f : -412f;
            SetRect(_rootRect, new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(xLeft, yBot), new Vector2(xRight, -172f));
        }

        public void SyncOverview(TacSimActiveStage stage, bool hideForOverlay = false, bool forceImmediate = false)
        {
            _activeStage = stage;
            if (_root == null) return;

            bool stageEligible =
                (stage == TacSimActiveStage.ShipHelmSeated && (_space == null || !_space.IsDockingActive)) ||
                stage == TacSimActiveStage.PlanetarySurface ||
                stage == TacSimActiveStage.SimulatorArena;

            bool shouldShow = _userEnabled && stageEligible && !hideForOverlay;
            if (_root.activeSelf != shouldShow)
                _root.SetActive(shouldShow);
            if (!shouldShow)
            {
                VisibleRowCount = 0;
                if (_lockBestBtn != null)
                    _lockBestBtn.interactable = false;
                return;
            }

            if (!forceImmediate && Application.isPlaying && Time.unscaledTime < _nextSyncAt)
                return;
            _nextSyncAt = Time.unscaledTime + 0.22f;

            if (stage != TacSimActiveStage.ShipHelmSeated && ActiveFilter == TacticalOverviewFilter.Hostiles)
            {
                ActiveFilter = TacticalOverviewFilter.All;
                RefreshFilterVisuals();
            }

            RebuildEntriesForStage(stage);
            RefreshStageFilterLabels(stage);
            RenderRows(stage);
        }

        public bool ClickRowByIndex(int index)
        {
            if (index < 0 || index >= VisibleRowCount || index >= _rowPool.Count) return false;
            HandlePrimaryRowClick(_rowPool[index].BoundEntry);
            return true;
        }

        public bool ClickRowSecondaryByIndex(int index)
        {
            if (index < 0 || index >= VisibleRowCount || index >= _rowPool.Count) return false;
            HandleSecondaryRowClick(_rowPool[index].BoundEntry);
            return true;
        }

        public string GetFilterTabLabelForTests(int index) =>
            (index >= 0 && index < _filterLabels.Length && _filterLabels[index] != null)
                ? (_filterLabels[index].text ?? string.Empty)
                : string.Empty;
        public bool GetRowPrimaryInteractableForTests(int index) =>
            index >= 0 && index < VisibleRowCount && index < _rowPool.Count && _rowPool[index].RowBtn != null && _rowPool[index].RowBtn.interactable;
        public bool GetRowSecondaryInteractableForTests(int index) =>
            index >= 0 && index < VisibleRowCount && index < _rowPool.Count && _rowPool[index].ActBtn != null && _rowPool[index].ActBtn.interactable;
        public string HeaderTextSnapshot => _headerText != null ? (_headerText.text ?? string.Empty) : string.Empty;
        public string GetRowLabelSnapshotForTests(int index) =>
            index >= 0 && index < VisibleRowCount && index < _rowPool.Count && _rowPool[index].Label != null ? (_rowPool[index].Label.text ?? string.Empty) : string.Empty;
        public string GetRowBadgeSnapshotForTests(int index) =>
            index >= 0 && index < _entries.Count ? (_entries[index].Badge ?? string.Empty) : string.Empty;
        public string GetRowSecondaryLabelSnapshotForTests(int index) =>
            index >= 0 && index < VisibleRowCount && index < _rowPool.Count && _rowPool[index].ActLabel != null ? (_rowPool[index].ActLabel.text ?? string.Empty) : string.Empty;
        public Color GetRowBgColorForTests(int index) =>
            index >= 0 && index < VisibleRowCount && index < _rowPool.Count && _rowPool[index].Bg != null ? _rowPool[index].Bg.color : Color.clear;

        public bool LockBestTargetForStage()
        {
            if (_activeStage == TacSimActiveStage.ShipHelmSeated)
                return LockBestSpaceTarget();
            return LockBestArenaTarget();
        }

        public bool LockBestSpaceTarget()
        {
            if (_space == null || _space.IsDockingActive || (_space.HasHullVitals && _space.HullIntegrityPct <= 0)) return false;
            string bestId = TacSimSpaceCombatTactics.PickBestSpaceTarget(_space.RadarBlips);
            if (string.IsNullOrEmpty(bestId)) return false;
            OnSpaceRowClicked?.Invoke(bestId, false);
            return true;
        }

        private string PickBestArenaDesignator()
        {
            var st = _arena?.State;
            if (st == null || st.IsWreck || st.Contacts == null || st.Contacts.Count == 0) return string.Empty;
            ArenaContactState best = null;
            for (int i = 0; i < st.Contacts.Count; i++)
            {
                var ct = st.Contacts[i];
                if (ct == null || ct.IsWreck || TacSimGroundCombatTactics.IsFriendlyContact(ct) ||
                    TacSimGroundCombatTactics.IsNeutralContact(ct) ||
                    string.IsNullOrEmpty(ct.Designator)) continue;
                if (best == null ||
                    ct.HitOddsPct > best.HitOddsPct ||
                    (ct.HitOddsPct == best.HitOddsPct && ct.RangeM < best.RangeM))
                {
                    best = ct;
                }
            }
            return best != null ? best.Designator : string.Empty;
        }

        public bool LockBestArenaTarget()
        {
            string bestDesig = PickBestArenaDesignator();
            if (string.IsNullOrEmpty(bestDesig)) return false;
            OnArenaContactLockClicked?.Invoke(bestDesig);
            return true;
        }

        private void RebuildEntriesForStage(TacSimActiveStage stage)
        {
            _entries.Clear();
            switch (stage)
            {
                case TacSimActiveStage.ShipHelmSeated:
                {
                    if (_space == null) break;
                    string liveSpaceLockId = ResolveEffectiveSpaceLockId(_space);
                    bool hasLiveSpaceLockId = !string.IsNullOrEmpty(liveSpaceLockId);
                    var blips = _space.RadarBlips;
                    for (int i = 0; i < blips.Count; i++)
                    {
                        var b = blips[i];
                        if (b.IsTorpedo || string.IsNullOrEmpty(b.Id)) continue;
                        if (ActiveFilter == TacticalOverviewFilter.Primary && b.IsRock) continue;
                        if (ActiveFilter == TacticalOverviewFilter.Secondary && !b.IsRock) continue;
                        if (ActiveFilter == TacticalOverviewFilter.Hostiles && (b.IsRock || b.IsDerelict || !b.IsHostile)) continue;

                        bool blipLocked = hasLiveSpaceLockId
                            ? string.Equals(b.Id, liveSpaceLockId, StringComparison.OrdinalIgnoreCase)
                            : b.IsLocked;
                        string distStr = b.RangeKm >= 1.0 ? $"{b.RangeKm:0.0}km" : $"{b.RangeKm * 1000.0:0}m";
                        if (!b.IsRock && b.HasBearingPitch)
                        {
                            string pitTag = b.PitchDeg != 0 ? $" {(b.PitchDeg > 0 ? "+" : "")}{b.PitchDeg}°" : string.Empty;
                            distStr = $"{distStr} {b.BearingDeg:000}°{pitTag}";
                        }
                        if (!b.IsRock && b.HasClosingSpeed && b.ClosingMps != 0)
                        {
                            distStr = b.ClosingMps > 0 ? $"{distStr} +{b.ClosingMps}m/s" : $"{distStr} {b.ClosingMps}m/s";
                            if (b.ClosingMps > 5)
                            {
                                string eta = TacSimSpaceCombatTactics.FormatClosureEtaCompact(b.RangeKm * 1000.0, b.ClosingMps);
                                if (!string.IsNullOrEmpty(eta))
                                    distStr = $"{distStr} {eta}";
                            }
                        }
                        if (!b.IsRock && b.AccelMps2 >= 0.5f)
                            distStr = $"{distStr} {TacSimSpaceCombatTactics.FormatContactBurnCompact(b.AccelMps2)}";
                        if (!b.IsRock)
                        {
                            string altTag = TacSimSpaceCombatTactics.FormatAltitudeDeltaCompact(b.OffsetZKm);
                            if (!string.IsNullOrEmpty(altTag))
                                distStr = $"{distStr} {altTag}";
                        }
                        if (!_space.IsHullWrecked && blipLocked && !b.IsDerelict && !b.IsFriendly && _space.ActiveLock != null && !string.IsNullOrEmpty(_space.ActiveLock.Facet) &&
                            string.Equals(_space.ActiveLock.ShipId, b.Id, StringComparison.OrdinalIgnoreCase))
                        {
                            var band = TacSimSpaceCombatTactics.DescribeStrikeBand(_space.ActiveLock.Facet);
                            if (!string.IsNullOrEmpty(band.ShortCode))
                                distStr = $"{distStr} [{band.ShortCode}]";
                        }
                        if (!_space.IsHullWrecked && !b.IsRock && !b.IsDerelict && b.IsHostile && _space.PdcRangeKm > 0.05 && b.RangeKm <= _space.PdcRangeKm)
                            distStr = $"{distStr} [PDC]";
                        Color col = b.IsRock
                            ? new Color(1.0f, 0.80f, 0.30f)
                            : (b.IsDerelict
                                ? new Color(0.28f, 0.96f, 0.74f)
                                : (b.IsFriendly
                                    ? new Color(0.36f, 0.90f, 1.0f)
                                    : (blipLocked
                                        ? new Color(1.0f, 0.34f, 0.24f)
                                        : (b.IsHostile ? new Color(1.0f, 0.44f, 0.36f) : new Color(0.36f, 0.90f, 1.0f)))));
                        string badge = blipLocked
                            ? (b.IsDerelict ? "LOCK HULK" : (b.IsFriendly ? "LOCK ALLY" : "LOCK"))
                            : (b.IsRock ? "ORE" : (b.IsDerelict ? "HULK" : (b.IsHostile ? "HOST" : (b.IsFriendly ? "ALLY" : "SHIP"))));
                        string rawDisp = string.IsNullOrEmpty(b.Label) ? b.Id : b.Label;
                        bool isTowedHulk = b.IsDerelict && IsIdMatchingTowTarget(b.Id, _space.ActiveTowTargetId);
                        if (isTowedHulk)
                            rawDisp = $"{rawDisp} [TOWED]";
                        float sortKey;
                        if (_sortArenaByOdds)
                        {
                            float tier = b.IsRock ? 200000f : (b.IsHostile && !b.IsDerelict ? 0f : 100000f);
                            int clampedClosing = b.HasClosingSpeed ? Math.Max(-20000, Math.Min(20000, b.ClosingMps)) : -20000;
                            sortKey = tier + (25000f - clampedClosing) + (float)b.RangeKm * 0.01f;
                        }
                        else
                        {
                            sortKey = (float)b.RangeKm;
                        }
                        _entries.Add(new OverviewRowEntry(
                            b.Id,
                            rawDisp,
                            distStr,
                            sortKey,
                            badge,
                            col,
                            blipLocked,
                            b.IsRock,
                            isDerelict: b.IsDerelict,
                            isFriendly: b.IsFriendly));
                    }
                    break;
                }
                case TacSimActiveStage.PlanetarySurface:
                {
                    if (_surface == null) break;
                    Vector3 roverPos = _surface.RoverTransform != null ? _surface.RoverTransform.position : Vector3.zero;
                    var beacons = _surface.OreBeacons;
                    for (int i = 0; i < beacons.Count; i++)
                    {
                        var bc = beacons[i];
                        bool isQuest = bc.IsQuestTarget;
                        if (ActiveFilter == TacticalOverviewFilter.Primary && !bc.IsRich && !isQuest) continue;
                        if (ActiveFilter == TacticalOverviewFilter.Secondary && bc.IsRich) continue;

                        float distM = Vector3.Distance(roverPos, bc.WorldPos);
                        string badge = isQuest ? "Q-ORE" : (bc.IsRich ? "RICH" : "ORE");
                        Color col = isQuest
                            ? new Color(1.0f, 0.86f, 0.24f)
                            : (bc.IsRich ? new Color(0.28f, 1.0f, 0.58f) : new Color(0.40f, 0.88f, 1.0f));
                        _entries.Add(new OverviewRowEntry(
                            $"{bc.SiteCellX},{bc.SiteCellY}",
                            string.IsNullOrEmpty(bc.Label) ? $"Cell ({bc.SiteCellX},{bc.SiteCellY})" : bc.Label,
                            $"{distM:0}m",
                            distM,
                            badge,
                            col,
                            isLocked: false,
                            isRock: true,
                            surfaceCellX: bc.SiteCellX,
                            surfaceCellY: bc.SiteCellY,
                            isQuestTarget: isQuest));
                    }
                    break;
                }
                case TacSimActiveStage.SimulatorArena:
                {
                    if (_arena != null && _arena.IsSpectatorTheaterActive && _arena.ActiveReplayDoc != null)
                    {
                        var doc = _arena.ActiveReplayDoc;
                        var frame = _arena.LatestReplayFrame;
                        int nRoster = doc.Roster.Count;
                        int[] unitShots = null;
                        int[] unitHits = null;
                        int[] unitKills = null;
                        if (!_arena.IsLiveObserverActive && nRoster > 0)
                        {
                            unitShots = new int[nRoster];
                            unitHits = new int[nRoster];
                            unitKills = new int[nRoster];
                            float curMs = _arena.ReplayCursorMs;
                            for (int si = 0; si < doc.Shots.Count; si++)
                            {
                                var shObj = doc.Shots[si];
                                if (shObj.TimeMs > curMs) continue;
                                if (shObj.ShooterIndex >= 0 && shObj.ShooterIndex < nRoster)
                                {
                                    unitShots[shObj.ShooterIndex]++;
                                    if (string.Equals(shObj.Outcome, "hit", StringComparison.OrdinalIgnoreCase))
                                        unitHits[shObj.ShooterIndex]++;
                                }
                            }
                            for (int wi = 0; wi < doc.Destroyed.Count; wi++)
                            {
                                var wObj = doc.Destroyed[wi];
                                if (wObj.TimeMs > curMs) continue;
                                int killer = -1;
                                long bestHitMs = -1;
                                for (int si = 0; si < doc.Shots.Count; si++)
                                {
                                    var shObj = doc.Shots[si];
                                    if (shObj.TimeMs > wObj.TimeMs) continue;
                                    if (shObj.TargetIndex == wObj.RosterIndex &&
                                        string.Equals(shObj.Outcome, "hit", StringComparison.OrdinalIgnoreCase) &&
                                        shObj.ShooterIndex >= 0 && shObj.ShooterIndex < nRoster &&
                                        shObj.TimeMs >= bestHitMs)
                                    {
                                        bestHitMs = shObj.TimeMs;
                                        killer = shObj.ShooterIndex;
                                    }
                                }
                                if (killer >= 0) unitKills[killer]++;
                            }
                        }

                        for (int i = 0; i < nRoster; i++)
                        {
                            var unit = doc.Roster[i];
                            if (ActiveFilter == TacticalOverviewFilter.Primary && unit.IsBlue) continue;
                            if (ActiveFilter == TacticalOverviewFilter.Secondary && !unit.IsBlue) continue;

                            bool focused = i == _arena.ReplayFocusUnitIndex;
                            bool wrecked = frame != null && i < frame.IsWrecked.Length && frame.IsWrecked[i];
                            Color col = focused
                                ? new Color(1.0f, 0.86f, 0.24f)
                                : (wrecked
                                    ? new Color(0.56f, 0.54f, 0.58f)
                                    : (unit.IsBlue ? new Color(0.32f, 0.72f, 1.0f) : new Color(1.0f, 0.36f, 0.30f)));
                            string badge = focused ? "CAM" : (wrecked ? "WRK" : (unit.IsBlue ? "BLU" : "RED"));
                            string statsText;
                            if (unitShots != null)
                            {
                                int sCnt = unitShots[i];
                                int hCnt = unitHits[i];
                                int kCnt = unitKills[i];
                                statsText = sCnt > 0 || kCnt > 0
                                    ? (kCnt > 0 ? $"{hCnt}H/{sCnt}S {kCnt}K" : $"{hCnt}H/{sCnt}S")
                                    : (wrecked ? "WRECK" : "READY");
                            }
                            else
                            {
                                statsText = wrecked ? "WRECK" : "LIVE";
                            }
                            string label = wrecked ? $"{unit.Callsign} (WRECK)" : unit.Callsign;
                            _entries.Add(new OverviewRowEntry(
                                unit.Callsign,
                                label,
                                statsText,
                                i,
                                badge,
                                col,
                                isLocked: focused,
                                spectatorRosterIndex: i));
                        }
                        break;
                    }

                    var st = _arena?.State;
                    if (st == null) break;
                    bool arenaUnarmed = _arena != null && _arena.IsUnarmedHull;
                    bool arenaAllDry = _arena != null && _arena.AreAllArenaWeaponsDry();
                    bool arenaWeaponsUnavailable = st.IsWreck || _arena.IsPowerNotOnline || arenaUnarmed || arenaAllDry;
                    for (int i = 0; i < st.Contacts.Count; i++)
                    {
                        var ct = st.Contacts[i];
                        if (ct.IsWreck || string.IsNullOrEmpty(ct.Designator)) continue;
                        string cRel = (ct.Relation ?? string.Empty).Trim().ToLowerInvariant();
                        bool isFriendly = TacSimGroundCombatTactics.IsFriendlyContact(ct);
                        bool isNeutral = !isFriendly && TacSimGroundCombatTactics.IsNeutralContact(ct);
                        bool isNonHostile = isFriendly || isNeutral;
                        if (ActiveFilter == TacticalOverviewFilter.Primary && isNonHostile) continue;
                        if (ActiveFilter == TacticalOverviewFilter.Secondary && !isFriendly) continue;

                        bool isLocked = string.Equals(ct.Designator, st.LockedDesignator, StringComparison.OrdinalIgnoreCase);
                        bool isUnknown = !isNonHostile && cRel == "unknown";
                        Color col = isFriendly
                            ? (isLocked ? new Color(0.36f, 0.86f, 1.0f) : new Color(0.30f, 0.90f, 0.68f))
                            : (isNeutral
                                ? (isLocked ? new Color(0.68f, 0.84f, 0.94f) : new Color(0.58f, 0.74f, 0.86f))
                                : (isLocked
                                    ? new Color(1.0f, 0.30f, 0.22f)
                                    : (isUnknown ? new Color(0.98f, 0.78f, 0.30f) : new Color(1.0f, 0.56f, 0.24f))));
                        string oddsTag = !isNonHostile && !arenaWeaponsUnavailable && ct.HitOddsPct > 0 ? $"{ct.HitOddsPct}%" : (isFriendly ? "ALLY" : (isNeutral ? "NEUT" : (isUnknown ? "UNID" : "FOE")));
                        string aspectTag = !isNonHostile && !string.IsNullOrEmpty(ct.Aspect) && !string.Equals(ct.Aspect, "front", StringComparison.OrdinalIgnoreCase)
                            ? $" [{ct.Aspect.ToUpperInvariant()}]"
                            : string.Empty;
                        string dmgTag = !isNonHostile
                            ? (string.Equals(ct.HealthWord, "crippled", StringComparison.OrdinalIgnoreCase)
                                ? " CRIT"
                                : (string.Equals(ct.HealthWord, "scarred", StringComparison.OrdinalIgnoreCase) ? " SCAR" : string.Empty))
                            : string.Empty;
                        string moveDot = ct.Moving ? " •" : string.Empty;
                        string arcWord = TacSimGroundCombatTactics.FormatRelativeArcBadge(ct.BearingDeg, st.HeadingDeg);
                        string arcTag = !string.IsNullOrEmpty(arcWord) && !string.Equals(arcWord, "AHEAD", StringComparison.Ordinal)
                            ? $" [{arcWord}]"
                            : string.Empty;
                        string staleTag = !isNonHostile && ct.AgeMs >= 10000 ? $" [STALE {ct.AgeMs / 1000}s]" : string.Empty;
                        float sortKey = _sortArenaByOdds
                            ? (isNonHostile ? 10000f + ct.RangeM : (1000f - ct.HitOddsPct * 10f) + ct.RangeM * 0.001f)
                            : ct.RangeM;
                        _entries.Add(new OverviewRowEntry(
                            ct.Designator,
                            $"{ct.Designator} {(string.IsNullOrEmpty(ct.ClassLabel) ? ct.Party : ct.ClassLabel)}{arcTag}{aspectTag}{dmgTag}{moveDot}{staleTag}",
                            $"{ct.RangeM:0}m",
                            sortKey,
                            isLocked && !isNonHostile ? "LOCK" : oddsTag,
                            col,
                            isLocked: isLocked,
                            isFriendly: isFriendly,
                            isNeutral: isNeutral));
                    }
                    break;
                }
            }

            int questCount = 0;
            for (int i = 0; i < _entries.Count; i++)
            {
                if (_entries[i].IsQuestTarget) questCount++;
            }
            QuestEntryCount = questCount;

            _entries.Sort((a, b) =>
            {
                if (a.IsQuestTarget != b.IsQuestTarget)
                    return a.IsQuestTarget ? -1 : 1;
                return a.SortDistance.CompareTo(b.SortDistance);
            });
        }

        private void RefreshStageFilterLabels(TacSimActiveStage stage)
        {
            bool isArena = stage == TacSimActiveStage.SimulatorArena;
            bool isSpectator = isArena && _arena != null && _arena.IsSpectatorTheaterActive && _arena.ActiveReplayDoc != null;
            bool isSpace = stage == TacSimActiveStage.ShipHelmSeated;
            bool showBest = (isArena && !isSpectator) || isSpace;
            if (_lockBestBtn != null && _lockBestBtn.gameObject.activeSelf != showBest)
                _lockBestBtn.gameObject.SetActive(showBest);
            bool bestAvailable = false;
            bool bestAlreadyLocked = false;
            if (isSpace && _space != null)
            {
                bool spaceHullWrecked = _space.HasHullVitals && _space.HullIntegrityPct <= 0;
                string bestSpaceId = TacSimSpaceCombatTactics.PickBestSpaceTarget(_space.RadarBlips);
                bestAvailable = !string.IsNullOrEmpty(bestSpaceId) && !_space.IsDockingActive && !spaceHullWrecked;
                string liveSpaceLockId = ResolveEffectiveSpaceLockId(_space);
                bestAlreadyLocked = !spaceHullWrecked &&
                    !string.IsNullOrEmpty(bestSpaceId) &&
                    !string.IsNullOrEmpty(liveSpaceLockId) &&
                    string.Equals(bestSpaceId, liveSpaceLockId, StringComparison.OrdinalIgnoreCase);
            }
            else if (isArena && !isSpectator && _arena?.State != null)
            {
                string bestArenaDesig = PickBestArenaDesignator();
                bestAvailable = !string.IsNullOrEmpty(bestArenaDesig);
                bestAlreadyLocked = bestAvailable &&
                    !string.IsNullOrEmpty(_arena.State.LockedDesignator) &&
                    string.Equals(bestArenaDesig, _arena.State.LockedDesignator, StringComparison.OrdinalIgnoreCase);
            }
            IsLockBestAlreadyLockedSnapshot = bestAlreadyLocked;
            if (_lockBestBtn != null)
                _lockBestBtn.interactable = showBest && bestAvailable;
            if (_lockBestBtnImg != null)
                _lockBestBtnImg.color = bestAlreadyLocked
                    ? new Color(0.14f, 0.56f, 0.42f)
                    : (bestAvailable ? new Color(0.56f, 0.20f, 0.16f) : new Color(0.20f, 0.24f, 0.30f));

            if (_headerText != null)
            {
                bool spaceWreckHdr = isSpace && _space != null && _space.HasHullVitals && _space.HullIntegrityPct <= 0;
                bool spaceDryHdr = isSpace && _space != null && _space.HasDeltaV && _space.DeltaVMps <= 0;
                bool arenaUnarmedHdr = isArena && _arena != null && _arena.IsUnarmedHull;
                bool arenaDryHdr = isArena && _arena != null && _arena.AreAllArenaWeaponsDry();
                string arenaStateTag = isArena && _arena?.State != null
                    ? (_arena.State.IsWreck
                        ? " [WRECK]"
                        : (string.Equals(_arena.State.Power, "off", StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(_arena.State.Power, "offline", StringComparison.OrdinalIgnoreCase)
                            ? " [COLD]"
                            : (string.Equals(_arena.State.Power, "starting", StringComparison.OrdinalIgnoreCase)
                                ? " [BOOT]"
                                : (arenaUnarmedHdr
                                    ? " [UNARM]"
                                    : (arenaDryHdr
                                        ? " [DRY]"
                                        : (_arena.State.Immobile ? " [IMMOB]" : string.Empty))))))
                    : string.Empty;
                _headerText.text = stage == TacSimActiveStage.PlanetarySurface
                    ? (QuestEntryCount > 0
                        ? $"ORE SCANNER ({_entries.Count} · {QuestEntryCount} Q) [T]"
                        : $"ORE SCANNER ({_entries.Count}) [T]")
                    : (isSpectator
                        ? (_arena.IsLiveObserverActive
                            ? $"LIVE ROSTER ({_entries.Count}) [T]"
                            : $"REPLAY ROSTER ({_entries.Count}) [T]")
                        : (isArena
                            ? $"ARENA TARGETS ({_entries.Count}){arenaStateTag} [T]"
                            : (spaceWreckHdr
                                ? $"ORBITAL OVERVIEW ({_entries.Count}) [WRECK] [T]"
                                : (spaceDryHdr
                                    ? $"ORBITAL OVERVIEW ({_entries.Count}) [0 dV] [T]"
                                    : $"ORBITAL OVERVIEW ({_entries.Count}) [T]"))));
            }

            if (_sortBtnLabel != null)
                _sortBtnLabel.text = _sortArenaByOdds ? (isSpace ? "THRT" : "ODDS") : "DIST";

            if (_filterButtons[3] != null && _filterButtons[3].gameObject.activeSelf != isSpace)
                _filterButtons[3].gameObject.SetActive(isSpace);

            if (isSpectator)
            {
                int totalUnits = _arena.ActiveReplayDoc.Roster.Count;
                int redUnits = 0, blueUnits = 0;
                for (int i = 0; i < totalUnits; i++)
                {
                    if (_arena.ActiveReplayDoc.Roster[i].IsBlue) blueUnits++;
                    else redUnits++;
                }
                if (_filterLabels[0] != null) _filterLabels[0].text = $"ALL ({totalUnits})";
                if (_filterLabels[1] != null) _filterLabels[1].text = $"RED ({redUnits})";
                if (_filterLabels[2] != null) _filterLabels[2].text = $"BLUE ({blueUnits})";
            }
            else if (isArena && _arena?.State?.Contacts != null)
            {
                int totalLive = 0, hostileLive = 0, allyLive = 0;
                var contacts = _arena.State.Contacts;
                for (int i = 0; i < contacts.Count; i++)
                {
                    var ct = contacts[i];
                    if (ct == null || ct.IsWreck || string.IsNullOrEmpty(ct.Designator)) continue;
                    bool isFriendly = TacSimGroundCombatTactics.IsFriendlyContact(ct);
                    bool isNeutral = !isFriendly && TacSimGroundCombatTactics.IsNeutralContact(ct);
                    totalLive++;
                    if (isFriendly) allyLive++;
                    else if (!isNeutral) hostileLive++;
                }
                if (_filterLabels[0] != null) _filterLabels[0].text = $"ALL ({totalLive})";
                if (_filterLabels[1] != null) _filterLabels[1].text = $"FOES ({hostileLive})";
                if (_filterLabels[2] != null) _filterLabels[2].text = $"ALLY ({allyLive})";
            }
            else if (isSpace && _space != null)
            {
                int totalSpace = 0, shipCount = 0, rockCount = 0, hostileCount = 0;
                var blips = _space.RadarBlips;
                for (int i = 0; i < blips.Count; i++)
                {
                    var b = blips[i];
                    if (b.IsTorpedo || string.IsNullOrEmpty(b.Id)) continue;
                    totalSpace++;
                    if (b.IsRock) rockCount++;
                    else
                    {
                        shipCount++;
                        if (b.IsHostile && !b.IsDerelict) hostileCount++;
                    }
                }
                if (_filterLabels[0] != null) _filterLabels[0].text = $"ALL ({totalSpace})";
                if (_filterLabels[1] != null) _filterLabels[1].text = $"SHIPS ({shipCount})";
                if (_filterLabels[2] != null) _filterLabels[2].text = $"ROCKS ({rockCount})";
                if (_filterLabels[3] != null) _filterLabels[3].text = $"FOES ({hostileCount})";
            }
            else if (stage == TacSimActiveStage.PlanetarySurface && _surface != null)
            {
                int totalOre = 0, richOre = 0, stdOre = 0;
                var beacons = _surface.OreBeacons;
                if (beacons != null)
                {
                    for (int i = 0; i < beacons.Count; i++)
                    {
                        totalOre++;
                        if (beacons[i].IsRich || beacons[i].IsQuestTarget) richOre++;
                        if (!beacons[i].IsRich) stdOre++;
                    }
                }
                if (_filterLabels[0] != null) _filterLabels[0].text = $"ALL ({totalOre})";
                if (_filterLabels[1] != null) _filterLabels[1].text = $"RICH ({richOre})";
                if (_filterLabels[2] != null) _filterLabels[2].text = $"STD ({stdOre})";
            }
            else
            {
                if (_filterLabels[0] != null) _filterLabels[0].text = "ALL";
                if (_filterLabels[1] != null)
                    _filterLabels[1].text = stage == TacSimActiveStage.PlanetarySurface ? "RICH" : "SHIPS";
                if (_filterLabels[2] != null)
                    _filterLabels[2].text = stage == TacSimActiveStage.PlanetarySurface ? "STD" : "ROCKS";
            }
        }

        private void RenderRows(TacSimActiveStage stage)
        {
            int shown = Mathf.Min(MaxVisibleRows, _entries.Count);
            VisibleRowCount = shown;
            if (_emptyLabel != null) _emptyLabel.gameObject.SetActive(shown == 0);

            bool isSpectator = stage == TacSimActiveStage.SimulatorArena && _arena != null && _arena.IsSpectatorTheaterActive && _arena.ActiveReplayDoc != null;
            bool arenaWreck = !isSpectator && stage == TacSimActiveStage.SimulatorArena && _arena?.State?.IsWreck == true;
            bool spaceWrecked = stage == TacSimActiveStage.ShipHelmSeated && _space != null && _space.HasHullVitals && _space.HullIntegrityPct <= 0;
            bool spaceDocking = stage == TacSimActiveStage.ShipHelmSeated && _space != null && _space.IsDockingActive;
            bool spaceDryDv = stage == TacSimActiveStage.ShipHelmSeated && _space != null && _space.HasDeltaV && _space.DeltaVMps <= 0;
            bool spaceBeamBlocked = stage == TacSimActiveStage.ShipHelmSeated && _space != null &&
                TacSimSpaceCombatTactics.SummarizeBeamReadiness(_space.FireMounts).IsBlocked;
            string activeTowId = stage == TacSimActiveStage.ShipHelmSeated && _space != null ? (_space.ActiveTowTargetId ?? string.Empty) : string.Empty;
            bool spaceHasActiveTow = !string.IsNullOrEmpty(activeTowId);

            for (int i = 0; i < _rowPool.Count; i++)
            {
                var row = _rowPool[i];
                if (i < shown)
                {
                    var e = _entries[i];
                    row.BoundEntry = e;
                    row.Bg.color = e.IsLocked
                        ? (e.IsDerelict
                            ? new Color(0.08f, 0.28f, 0.22f, 0.96f)
                            : (e.IsFriendly
                                ? new Color(0.08f, 0.24f, 0.36f, 0.96f)
                                : (e.IsNeutral
                                    ? new Color(0.18f, 0.30f, 0.38f, 0.96f)
                                    : new Color(0.32f, 0.14f, 0.14f, 0.96f))))
                        : (e.IsQuestTarget
                            ? new Color(0.24f, 0.19f, 0.06f, 0.96f)
                            : new Color(0.06f, 0.12f, 0.19f, 0.92f));
                    string hex = ToHexRgb(e.AccentColor);
                    row.Label.text = $"<color=#{hex}>[{e.Badge}]</color> {MushProtocol.EscapeUnityRichText(e.DisplayName)}  <color=#88BBDD>{e.DistanceText}</color>";
                    if (row.RowBtn != null)
                        row.RowBtn.interactable = !arenaWreck && !spaceWrecked && !spaceDocking &&
                            !(stage == TacSimActiveStage.SimulatorArena && !isSpectator && (e.IsFriendly || e.IsNeutral)) &&
                            !(stage == TacSimActiveStage.ShipHelmSeated && e.IsRock && spaceDryDv);
                    if (row.ActBtn != null)
                    {
                        bool secOk = !arenaWreck && !spaceWrecked && !spaceDocking;
                        if (secOk && stage == TacSimActiveStage.ShipHelmSeated)
                        {
                            if (e.IsRock) secOk = !spaceDryDv;
                            else if (e.IsDerelict) secOk = !spaceHasActiveTow;
                            else if (!e.IsFriendly) secOk = !spaceBeamBlocked;
                        }
                        row.ActBtn.interactable = secOk;
                    }
                    if (row.ActLabel != null)
                    {
                        row.ActLabel.text = stage == TacSimActiveStage.PlanetarySurface
                            ? "DRIVE"
                            : (stage == TacSimActiveStage.SimulatorArena
                                ? (isSpectator ? "FOLLOW" : "SCAN")
                                : (e.IsRock
                                    ? "MATCH"
                                    : (e.IsDerelict
                                        ? (IsIdMatchingTowTarget(e.Id, activeTowId) ? "TOWED" : "TOW")
                                        : (e.IsFriendly ? "HAIL" : "BEAM"))));
                    }
                    row.Root.SetActive(true);
                }
                else
                {
                    row.Root.SetActive(false);
                }
            }
        }

        private void HandlePrimaryRowClick(OverviewRowEntry e)
        {
            if (string.IsNullOrEmpty(e.Id)) return;
            if (_activeStage == TacSimActiveStage.PlanetarySurface)
            {
                if (e.SurfaceCellX >= 0 && e.SurfaceCellY >= 0)
                    OnSurfaceBeaconDriveClicked?.Invoke(e.SurfaceCellX, e.SurfaceCellY);
            }
            else if (_activeStage == TacSimActiveStage.SimulatorArena)
            {
                if (e.SpectatorRosterIndex >= 0)
                {
                    OnArenaSpectatorUnitSelected?.Invoke(e.SpectatorRosterIndex);
                    return;
                }
                if (_arena?.State?.IsWreck == true || e.IsFriendly || e.IsNeutral) return;
                OnArenaContactLockClicked?.Invoke(e.Id);
            }
            else if (_activeStage == TacSimActiveStage.ShipHelmSeated)
            {
                if (_space != null && ((_space.HasHullVitals && _space.HullIntegrityPct <= 0) || _space.IsDockingActive))
                    return;
                if (e.IsRock && _space != null && _space.HasDeltaV && _space.DeltaVMps <= 0)
                    return;
                OnSpaceRowClicked?.Invoke(e.Id, e.IsRock);
            }
        }

        private void HandleSecondaryRowClick(OverviewRowEntry e)
        {
            if (string.IsNullOrEmpty(e.Id)) return;
            if (_activeStage == TacSimActiveStage.PlanetarySurface)
            {
                if (e.SurfaceCellX >= 0 && e.SurfaceCellY >= 0)
                    OnSurfaceBeaconDriveClicked?.Invoke(e.SurfaceCellX, e.SurfaceCellY);
            }
            else if (_activeStage == TacSimActiveStage.SimulatorArena)
            {
                if (e.SpectatorRosterIndex >= 0)
                {
                    OnArenaSpectatorUnitSelected?.Invoke(e.SpectatorRosterIndex);
                    return;
                }
                if (_arena?.State?.IsWreck == true) return;
                OnArenaContactScanClicked?.Invoke(e.Id);
            }
            else if (_activeStage == TacSimActiveStage.ShipHelmSeated)
            {
                if (_space != null && ((_space.HasHullVitals && _space.HullIntegrityPct <= 0) || _space.IsDockingActive)) return;
                if (e.IsRock && _space != null && _space.HasDeltaV && _space.DeltaVMps <= 0) return;
                if (e.IsFriendly && !e.IsDerelict)
                {
                    OnSpaceFriendlyHailClicked?.Invoke(e.Id);
                    return;
                }
                if (!e.IsRock && !e.IsDerelict && _space != null && TacSimSpaceCombatTactics.SummarizeBeamReadiness(_space.FireMounts).IsBlocked) return;
                if (e.IsDerelict)
                {
                    if (_space != null && !string.IsNullOrEmpty(_space.ActiveTowTargetId))
                        return;
                    if (OnSpaceDerelictTowClicked != null)
                        OnSpaceDerelictTowClicked.Invoke(e.Id);
                    else
                        OnSpaceRowSecondaryAct?.Invoke(e.Id, false);
                }
                else
                {
                    OnSpaceRowSecondaryAct?.Invoke(e.Id, e.IsRock);
                }
            }
        }

        private static string ResolveEffectiveSpaceLockId(SpaceFlightController space)
        {
            if (space == null) return string.Empty;
            string contactId = space.LockedContactId ?? string.Empty;
            string activeId = space.ActiveLock?.ShipId ?? string.Empty;
            var blips = space.RadarBlips;
            if (blips != null && blips.Count > 0)
            {
                bool contactInBlips = false;
                bool activeInBlips = false;
                for (int i = 0; i < blips.Count; i++)
                {
                    var b = blips[i];
                    if (b.IsTorpedo || string.IsNullOrEmpty(b.Id)) continue;
                    if (!contactInBlips && !string.IsNullOrEmpty(contactId) &&
                        string.Equals(b.Id, contactId, StringComparison.OrdinalIgnoreCase))
                        contactInBlips = true;
                    if (!activeInBlips && !string.IsNullOrEmpty(activeId) &&
                        string.Equals(b.Id, activeId, StringComparison.OrdinalIgnoreCase))
                        activeInBlips = true;
                }
                if (contactInBlips) return contactId;
                if (activeInBlips) return activeId;
                return string.Empty;
            }
            return !string.IsNullOrEmpty(contactId) ? contactId : activeId;
        }

        private static bool IsIdMatchingTowTarget(string contactId, string activeTowId)
        {
            if (string.IsNullOrWhiteSpace(contactId) || string.IsNullOrWhiteSpace(activeTowId))
                return false;
            string a = contactId.Trim().TrimStart('#');
            if (a.StartsWith("ship.", StringComparison.OrdinalIgnoreCase)) a = a.Substring(5);
            string b = activeTowId.Trim().TrimStart('#');
            if (b.StartsWith("ship.", StringComparison.OrdinalIgnoreCase)) b = b.Substring(5);
            return !string.IsNullOrEmpty(a) && string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        private void RefreshFilterVisuals()
        {
            for (int i = 0; i < _filterImages.Length; i++)
            {
                if (_filterImages[i] == null) continue;
                _filterImages[i].color = i == (int)ActiveFilter
                    ? new Color(0.20f, 0.56f, 0.76f, 1f)
                    : new Color(0.10f, 0.19f, 0.28f, 0.94f);
            }
        }

        private GameObject CreatePanel(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color bg)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            SetRect(go.GetComponent<RectTransform>(), aMin, aMax, oMin, oMax);
            var img = go.GetComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(img, bg);
            return go;
        }

        private Text CreateText(Transform parent, string content, int size, FontStyle style, TextAnchor align, Color color)
        {
            var go = new GameObject("Text", typeof(RectTransform), typeof(Text));
            go.transform.SetParent(parent, false);
            var t = go.GetComponent<Text>();
            t.font = _font;
            t.text = content;
            t.fontSize = size;
            t.fontStyle = style;
            t.alignment = align;
            t.color = color;
            t.supportRichText = false;
            t.raycastTarget = false;
            return t;
        }

        private Button CreateSmallButton(Transform parent, string label, Color bg, Action onClick, out Text labelTxt)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            var btn = go.GetComponent<Button>();
            TacSimUiTheme.ApplyButtonChrome(img, btn, bg, tintViaColorBlock: false);
            btn.onClick.AddListener(() => onClick?.Invoke());
            labelTxt = CreateText(go.transform, label, 9, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(labelTxt.rectTransform, Vector2.zero, Vector2.one, new Vector2(2f, 1f), new Vector2(-2f, -1f));
            return btn;
        }

        private static string ToHexRgb(Color c)
        {
            int r = Mathf.Clamp(Mathf.RoundToInt(c.r * 255f), 0, 255);
            int g = Mathf.Clamp(Mathf.RoundToInt(c.g * 255f), 0, 255);
            int b = Mathf.Clamp(Mathf.RoundToInt(c.b * 255f), 0, 255);
            return $"{r:X2}{g:X2}{b:X2}";
        }

        private static void SetRect(RectTransform rt, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax)
        {
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.offsetMin = offsetMin;
            rt.offsetMax = offsetMax;
        }
    }
}
