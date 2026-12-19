// Interactive procedural UGUI 2D multi-deck Station Layout & Storefront Blueprint
// view embedded inside TacSimContentStudioModal's Stations tab (Content Studio PR 3).
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using TacSim.Core;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    public sealed class TacSimStationLayoutView
    {
        private const int MaxDeckButtons = 8;
        private const int MaxRoomTiles = 32;

        private readonly GameObject _root;
        private readonly Font _font;
        private readonly Action<JsonNode, string> _onCommitDoc;
        private readonly Action<string> _onRoomSelected;

        private Text _headerText;
        private Text _diagText;
        private Text _roomDetailText;
        private InputField _roomNameInput;
        private InputField _roomShortInput;
        private Button _connectModeBtn;
        private Text _connectModeLabel;

        private Transform _deckStrip;
        private Transform _canvasArea;
        private readonly List<Button> _deckButtons = new List<Button>();
        private readonly List<Text> _deckLabels = new List<Text>();
        private readonly List<int> _deckIndices = new List<int>();

        private readonly List<Button> _roomTiles = new List<Button>();
        private readonly List<Image> _roomTileImages = new List<Image>();
        private readonly List<Text> _roomTileLabels = new List<Text>();
        private readonly List<string> _roomTileIds = new List<string>();

        private JsonNode _doc;
        private ContentStudioCatalog _catalog;
        private StationBlueprint _blueprint;

        public GameObject Root => _root;
        public int ActiveDeckIndex { get; private set; } = 1;
        public string SelectedRoomId { get; private set; } = string.Empty;
        public bool ConnectExitMode { get; private set; }
        public string ConnectSourceRoomId { get; private set; } = string.Empty;
        public StationBlueprint CurrentBlueprint => _blueprint;
        public StudioStationWalkabilityReport LastWalkabilityReport { get; private set; }
        public StudioStationProseLintReport LastProseLintReport { get; private set; }
        public StudioStationOccupancyReport LastOccupancyReport { get; private set; }
        public StudioStationDetailAuditReport LastDetailAuditReport { get; private set; }
        public StudioStationPortBindingReport LastPortBindingReport { get; private set; }
        public bool OccupancyHeatmapMode { get; set; }
        public bool WalkabilityOverlayMode { get; set; }
        public bool HasFocusedInput =>
            _root != null && _root.activeSelf && (
                (_roomNameInput != null && _roomNameInput.isFocused) ||
                (_roomShortInput != null && _roomShortInput.isFocused));

        public TacSimStationLayoutView(
            Transform parent,
            Font font,
            Action<JsonNode, string> onCommitDoc,
            Action<string> onRoomSelected)
        {
            _font = font;
            _onCommitDoc = onCommitDoc;
            _onRoomSelected = onRoomSelected;

            _root = CreatePanel(parent, "StationBlueprintView", Vector2.zero, Vector2.one, new Vector2(8f, 8f), new Vector2(-8f, -8f), Color.clear);
            BuildUi();
            _root.SetActive(false);
        }

        public void SetVisible(bool visible)
        {
            if (_root != null) _root.SetActive(visible);
        }

        public void Refresh(JsonNode doc, ContentStudioCatalog catalog, string preferredRoomId = "")
        {
            _doc = doc;
            _catalog = catalog;
            _blueprint = TacSimStationLayoutModel.ParseBlueprint(doc);
            if (_blueprint == null)
            {
                if (_headerText != null) _headerText.text = "Select a station neighborhood pack to visualize its decks.";
                if (_diagText != null) _diagText.text = string.Empty;
                HideAllTiles();
                return;
            }

            if (!string.IsNullOrEmpty(preferredRoomId))
            {
                var preferredRoom = FindRoom(preferredRoomId);
                if (preferredRoom != null)
                {
                    SelectedRoomId = preferredRoom.Id;
                    ActiveDeckIndex = preferredRoom.FloorIndex;
                }
            }
            // Ensure active deck exists
            bool hasActiveDeck = false;
            for (int i = 0; i < _blueprint.Decks.Count; i++)
            {
                if (_blueprint.Decks[i].Index == ActiveDeckIndex)
                {
                    hasActiveDeck = true;
                    break;
                }
            }
            if (!hasActiveDeck && _blueprint.Decks.Count > 0)
            {
                ActiveDeckIndex = _blueprint.Decks.Count > 1 ? _blueprint.Decks[1].Index : _blueprint.Decks[0].Index;
            }
            if (string.IsNullOrEmpty(SelectedRoomId) || FindRoom(SelectedRoomId) == null)
            {
                SelectedRoomId = string.Empty;
                for (int i = 0; i < _blueprint.Rooms.Count; i++)
                {
                    if (_blueprint.Rooms[i].FloorIndex == ActiveDeckIndex)
                    {
                        SelectedRoomId = _blueprint.Rooms[i].Id;
                        break;
                    }
                }
                if (string.IsNullOrEmpty(SelectedRoomId) && _blueprint.Rooms.Count > 0)
                    SelectedRoomId = _blueprint.Rooms[0].Id;
            }

            LastWalkabilityReport = TacSimStationWalkabilityModel.Analyze(_blueprint);
            LastOccupancyReport = TacSimStationOccupancyModel.Analyze(_blueprint, _catalog);
            RenderDecks();
            RenderFloorplanTiles();
            RenderDiagnosticsAndInspector();
        }

        public void ToggleOccupancyHeatmap()
        {
            OccupancyHeatmapMode = !OccupancyHeatmapMode;
            if (OccupancyHeatmapMode) WalkabilityOverlayMode = false;
            if (_blueprint != null) RenderFloorplanTiles();
        }

        public void ToggleWalkabilityOverlay()
        {
            WalkabilityOverlayMode = !WalkabilityOverlayMode;
            if (WalkabilityOverlayMode) OccupancyHeatmapMode = false;
            if (_blueprint != null) RenderFloorplanTiles();
        }

        public int TriggerSeedMissingDetails()
        {
            if (_doc == null || _blueprint == null) return 0;
            var updated = TacSimStationDetailAuditModel.SeedMissingDetails(_doc, _blueprint, out int seededRooms, out int addedDetails);
            if (seededRooms > 0)
                _onCommitDoc?.Invoke(updated, $"Seeded {addedDetails} starter detail(s) across {seededRooms} room(s).");
            return seededRooms;
        }

        public Color GetTileColorForRoom(string roomId)
        {
            for (int i = 0; i < _roomTileIds.Count; i++)
            {
                if (string.Equals(_roomTileIds[i], roomId, StringComparison.Ordinal) && i < _roomTileImages.Count)
                    return _roomTileImages[i].color;
            }
            return Color.clear;
        }

        public void SelectDeck(int deckIndex)
        {
            ActiveDeckIndex = deckIndex;
            RenderDecks();
            RenderFloorplanTiles();
            RenderDiagnosticsAndInspector();
        }

        public void NudgeSelectedRoom(float dx, float dy, float dw = 0f, float dh = 0f)
        {
            var rm = FindRoom(SelectedRoomId);
            if (_doc == null || rm == null) return;
            var updated = TacSimStationLayoutModel.UpdateRoomRect(
                _doc,
                rm.Id,
                rm.X0 + dx,
                rm.Y0 + dy,
                Math.Max(rm.X0 + dx + 5f, rm.X1 + dx + dw),
                Math.Max(rm.Y0 + dy + 5f, rm.Y1 + dy + dh));
            _onCommitDoc?.Invoke(updated, $"Updated geometry for {rm.Id}.");
        }

        public void TriggerAddDeck()
        {
            if (_doc == null || _blueprint == null) return;
            int nextIdx = _blueprint.Decks.Count;
            var updated = TacSimStationLayoutModel.AddDeck(_doc, "Deck " + nextIdx.ToString(CultureInfo.InvariantCulture));
            _onCommitDoc?.Invoke(updated, $"Added Deck {nextIdx} to {_blueprint.Name}.");
        }

        public bool TriggerRenameActiveDeck(string newName)
        {
            if (_doc == null || string.IsNullOrWhiteSpace(newName)) return false;
            var updated = TacSimStationLayoutModel.RenameDeck(_doc, ActiveDeckIndex, newName);
            if (ReferenceEquals(updated, _doc)) return false;
            _onCommitDoc?.Invoke(updated, $"Renamed Deck {ActiveDeckIndex} to {newName.Trim()}.");
            return true;
        }

        public bool TriggerRemoveActiveDeck(out string error)
        {
            error = string.Empty;
            if (_doc == null || _blueprint == null)
            {
                error = "No station document loaded.";
                return false;
            }
            var updated = TacSimStationLayoutModel.RemoveDeck(_doc, ActiveDeckIndex, out error);
            if (!string.IsNullOrEmpty(error) || ReferenceEquals(updated, _doc)) return false;
            int removedDeck = ActiveDeckIndex;
            for (int i = 0; i < _blueprint.Decks.Count; i++)
            {
                if (_blueprint.Decks[i].Index != removedDeck)
                {
                    ActiveDeckIndex = _blueprint.Decks[i].Index;
                    break;
                }
            }
            _onCommitDoc?.Invoke(updated, $"Removed empty Deck {removedDeck}.");
            return true;
        }

        public string TriggerDuplicateSelectedRoom()
        {
            if (_doc == null || string.IsNullOrEmpty(SelectedRoomId)) return string.Empty;
            var updated = TacSimStationLayoutModel.DuplicateRoom(_doc, SelectedRoomId, out string newRoomId);
            if (string.IsNullOrEmpty(newRoomId)) return string.Empty;
            SelectedRoomId = newRoomId;
            _onCommitDoc?.Invoke(updated, $"Duplicated room -> {newRoomId}.");
            return newRoomId;
        }

        public bool TriggerUpdateExit(string exitId, string mode, string lockKind = null, string visibility = null)
        {
            if (_doc == null || string.IsNullOrEmpty(exitId)) return false;
            var updated = TacSimStationLayoutModel.UpdateExit(_doc, exitId, mode, lockKind, visibility);
            if (ReferenceEquals(updated, _doc)) return false;
            _onCommitDoc?.Invoke(updated, $"Updated exit {exitId}.");
            return true;
        }

        public bool TriggerRemoveExit(string exitId)
        {
            if (_doc == null || string.IsNullOrEmpty(exitId)) return false;
            var updated = TacSimStationLayoutModel.RemoveExit(_doc, exitId);
            if (ReferenceEquals(updated, _doc)) return false;
            _onCommitDoc?.Invoke(updated, $"Removed exit {exitId}.");
            return true;
        }

        public bool TriggerRemoveFeature(string featureId)
        {
            if (_doc == null || string.IsNullOrEmpty(featureId)) return false;
            var updated = TacSimStationLayoutModel.RemoveFeature(_doc, featureId);
            if (ReferenceEquals(updated, _doc)) return false;
            _onCommitDoc?.Invoke(updated, $"Removed feature {featureId}.");
            return true;
        }

        public bool TriggerUpdateStorefrontItem(string itemId, string name = null, string desc = null, string roomId = null)
        {
            if (_doc == null || string.IsNullOrEmpty(itemId)) return false;
            var updated = TacSimStationLayoutModel.UpdateStorefrontItem(_doc, itemId, name, desc, roomId);
            if (ReferenceEquals(updated, _doc)) return false;
            _onCommitDoc?.Invoke(updated, $"Updated storefront manifold {itemId}.");
            return true;
        }

        public bool TriggerRemoveStorefrontItem(string itemId)
        {
            if (_doc == null || string.IsNullOrEmpty(itemId)) return false;
            var updated = TacSimStationLayoutModel.RemoveStorefrontItem(_doc, itemId);
            if (ReferenceEquals(updated, _doc)) return false;
            _onCommitDoc?.Invoke(updated, $"Removed storefront manifold {itemId}.");
            return true;
        }

        public void TriggerAddRoom()
        {
            if (_doc == null || _blueprint == null) return;
            float baseX = _blueprint.MinX + 20f;
            float baseY = _blueprint.MinY + 20f;
            var sel = FindRoom(SelectedRoomId);
            if (sel != null)
            {
                baseX = sel.X1;
                baseY = sel.Y0;
            }
            var updated = TacSimStationLayoutModel.AddRoom(
                _doc,
                "Room " + (_blueprint.Rooms.Count + 1).ToString(CultureInfo.InvariantCulture),
                ActiveDeckIndex,
                baseX,
                baseY,
                baseX + 25f,
                baseY + 20f,
                out string roomId);
            SelectedRoomId = roomId;
            _onCommitDoc?.Invoke(updated, $"Added {roomId} on Deck {ActiveDeckIndex}.");
        }

        public void TriggerAddFeature(string featureKind)
        {
            var rm = FindRoom(SelectedRoomId);
            if (_doc == null || rm == null) return;
            float midY = (rm.Y0 + rm.Y1) * 0.5f;
            var updated = TacSimStationLayoutModel.AddFeature(
                _doc,
                featureKind,
                featureKind == "counter" ? rm.Id : string.Empty,
                rm.FloorIndex,
                rm.X0 + 2f,
                featureKind == "wall" ? rm.Y1 : midY,
                rm.X1 - 2f,
                featureKind == "wall" ? rm.Y1 : midY,
                out string featId);
            _onCommitDoc?.Invoke(updated, $"Added {featureKind} {featId} on Deck {rm.FloorIndex}.");
        }

        public void TriggerAddStorefrontManifold()
        {
            var rm = FindRoom(SelectedRoomId);
            if (_doc == null || rm == null) return;
            var updated = TacSimStationLayoutModel.AddStorefrontItem(
                _doc,
                rm.Name + " Manifold",
                "Cargo stock manifold feeding the station Exchange board.",
                rm.Id,
                out string itemId);
            _onCommitDoc?.Invoke(updated, $"Added storefront manifold {itemId} in {rm.Name}.");
        }

        public void TriggerToggleDockMarker()
        {
            var rm = FindRoom(SelectedRoomId);
            if (_doc == null || rm == null) return;
            var updated = TacSimStationLayoutModel.ToggleRoomMarker(_doc, rm.Id, "port.dock");
            _onCommitDoc?.Invoke(updated, $"Toggled port.dock marker on {rm.Id}.");
        }

        public void TriggerDeleteSelectedRoom()
        {
            var rm = FindRoom(SelectedRoomId);
            if (_doc == null || rm == null) return;
            string removed = rm.Id;
            SelectedRoomId = string.Empty;
            var updated = TacSimStationLayoutModel.RemoveRoom(_doc, removed);
            _onCommitDoc?.Invoke(updated, $"Removed room {removed} and its connected exits.");
        }

        public void ToggleConnectExitMode()
        {
            ConnectExitMode = !ConnectExitMode;
            ConnectSourceRoomId = ConnectExitMode ? SelectedRoomId : string.Empty;
            if (_connectModeLabel != null)
                _connectModeLabel.text = ConnectExitMode ? "Pick Dest Room..." : "Connect Exit";
        }

        private void BuildUi()
        {
            // Header + deck tabs
            _headerText = CreateText(_root.transform, "Station Blueprint Visualizer", 13, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.88f, 0.94f, 1f));
            SetRect(_headerText.rectTransform, new Vector2(0f, 1f), new Vector2(0.55f, 1f), new Vector2(0f, -24f), Vector2.zero);

            var addDeckBtn = CreateButton(_root.transform, "Add Deck", new Color(0.14f, 0.28f, 0.42f), TriggerAddDeck);
            SetRect(addDeckBtn.GetComponent<RectTransform>(), new Vector2(0.56f, 1f), new Vector2(0.69f, 1f), new Vector2(0f, -24f), Vector2.zero);
            var addRoomBtn = CreateButton(_root.transform, "Add Room", new Color(0.14f, 0.34f, 0.24f), TriggerAddRoom);
            SetRect(addRoomBtn.GetComponent<RectTransform>(), new Vector2(0.70f, 1f), new Vector2(0.83f, 1f), new Vector2(0f, -24f), Vector2.zero);
            _connectModeBtn = CreateButton(_root.transform, "Connect Exit", new Color(0.24f, 0.22f, 0.42f), ToggleConnectExitMode);
            SetRect(_connectModeBtn.GetComponent<RectTransform>(), new Vector2(0.84f, 1f), new Vector2(1f, 1f), new Vector2(0f, -24f), Vector2.zero);
            _connectModeLabel = _connectModeBtn.GetComponentInChildren<Text>();

            _deckStrip = CreatePanel(_root.transform, "DeckStrip", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -52f), new Vector2(0f, -28f), Color.clear).transform;

            // Diagnostics bar
            var diagBg = CreatePanel(_root.transform, "DiagBar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -76f), new Vector2(0f, -54f), new Color(0.06f, 0.09f, 0.14f, 0.94f), TacSimUiTheme.ChromeKind.Input);
            _diagText = CreateText(diagBg.transform, "Layout clean.", 11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.68f, 0.94f, 0.76f));
            SetRect(_diagText.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 0f), new Vector2(-6f, 0f));

            // 2D proportional blueprint viewport
            var canvasFrame = CreatePanel(_root.transform, "BlueprintViewport", new Vector2(0f, 0.34f), new Vector2(1f, 1f), new Vector2(0f, 4f), new Vector2(0f, -80f), new Color(0.02f, 0.05f, 0.10f, 0.98f), TacSimUiTheme.ChromeKind.Card);
            _canvasArea = CreatePanel(canvasFrame.transform, "BlueprintInner", Vector2.zero, Vector2.one, new Vector2(8f, 8f), new Vector2(-8f, -8f), Color.clear).transform;

            // Bottom inspector & geometry controls
            var bottomPane = CreatePanel(_root.transform, "StationControls", new Vector2(0f, 0f), new Vector2(1f, 0.33f), Vector2.zero, Vector2.zero, new Color(0.04f, 0.07f, 0.12f, 0.95f), TacSimUiTheme.ChromeKind.Input);
            _roomDetailText = CreateText(bottomPane.transform, "Select a room tile above.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.80f, 0.88f, 0.96f));
            SetRect(_roomDetailText.rectTransform, new Vector2(0f, 0.56f), new Vector2(1f, 1f), new Vector2(8f, 2f), new Vector2(-8f, -4f));

            _roomNameInput = CreateInputField(bottomPane.transform, "RoomNameInput", "Room name...");
            SetRect(_roomNameInput.GetComponent<RectTransform>(), new Vector2(0f, 0.30f), new Vector2(0.36f, 0.52f), new Vector2(8f, 0f), Vector2.zero);
            _roomShortInput = CreateInputField(bottomPane.transform, "RoomShortInput", "Short desc...");
            SetRect(_roomShortInput.GetComponent<RectTransform>(), new Vector2(0.37f, 0.30f), new Vector2(0.80f, 0.52f), Vector2.zero, Vector2.zero);
            var applyMetaBtn = CreateButton(bottomPane.transform, "Apply Room", new Color(0.16f, 0.36f, 0.48f), ApplyRoomInlineMeta);
            SetRect(applyMetaBtn.GetComponent<RectTransform>(), new Vector2(0.81f, 0.30f), new Vector2(1f, 0.52f), Vector2.zero, new Vector2(-8f, 0f));

            // Nudge / resize / quick features row
            AddActionChip(bottomPane.transform, "N", 0.01f, 0.07f, () => NudgeSelectedRoom(0f, 5f));
            AddActionChip(bottomPane.transform, "S", 0.075f, 0.135f, () => NudgeSelectedRoom(0f, -5f));
            AddActionChip(bottomPane.transform, "W", 0.14f, 0.20f, () => NudgeSelectedRoom(-5f, 0f));
            AddActionChip(bottomPane.transform, "E", 0.205f, 0.265f, () => NudgeSelectedRoom(5f, 0f));
            AddActionChip(bottomPane.transform, "W+", 0.275f, 0.34f, () => NudgeSelectedRoom(0f, 0f, 5f, 0f));
            AddActionChip(bottomPane.transform, "H+", 0.345f, 0.41f, () => NudgeSelectedRoom(0f, 0f, 0f, 5f));
            AddActionChip(bottomPane.transform, "Counter", 0.42f, 0.53f, () => TriggerAddFeature("counter"));
            AddActionChip(bottomPane.transform, "Wall", 0.535f, 0.625f, () => TriggerAddFeature("wall"));
            AddActionChip(bottomPane.transform, "Manifold", 0.63f, 0.75f, TriggerAddStorefrontManifold);
            AddActionChip(bottomPane.transform, "Dock", 0.755f, 0.855f, TriggerToggleDockMarker);
            AddActionChip(bottomPane.transform, "Delete", 0.86f, 0.99f, TriggerDeleteSelectedRoom, new Color(0.45f, 0.14f, 0.18f));
        }

        private void ApplyRoomInlineMeta()
        {
            var rm = FindRoom(SelectedRoomId);
            if (_doc == null || rm == null) return;
            var updated = TacSimStationLayoutModel.UpdateRoomMeta(
                _doc,
                rm.Id,
                _roomNameInput != null ? _roomNameInput.text : rm.Name,
                _roomShortInput != null ? _roomShortInput.text : rm.ShortDesc,
                rm.Desc);
            _onCommitDoc?.Invoke(updated, $"Updated room metadata for {rm.Id}.");
        }

        private void RenderDecks()
        {
            int count = Math.Min(_blueprint.Decks.Count, MaxDeckButtons);
            while (_deckButtons.Count < count)
            {
                int captured = _deckButtons.Count;
                var btn = CreateButton(_deckStrip, string.Empty, new Color(0.10f, 0.15f, 0.22f), () => OnDeckClicked(captured));
                _deckButtons.Add(btn);
                _deckLabels.Add(btn.GetComponentInChildren<Text>());
                _deckIndices.Add(0);
            }
            float slotW = count > 0 ? 1f / count : 1f;
            for (int i = 0; i < _deckButtons.Count; i++)
            {
                bool active = i < count;
                _deckButtons[i].gameObject.SetActive(active);
                if (!active) continue;
                var deck = _blueprint.Decks[i];
                _deckIndices[i] = deck.Index;
                bool selected = deck.Index == ActiveDeckIndex;
                _deckLabels[i].text = $"Deck {deck.Index}: {deck.Name} ({deck.ZOffsetM:+0.#;-0.#;0}m)";
                _deckButtons[i].GetComponent<Image>().color = selected
                    ? new Color(0.16f, 0.44f, 0.62f)
                    : new Color(0.10f, 0.15f, 0.22f);
                SetRect(_deckButtons[i].GetComponent<RectTransform>(), new Vector2(i * slotW, 0f), new Vector2((i + 1) * slotW, 1f), new Vector2(2f, 0f), new Vector2(-2f, 0f));
            }
        }

        private void RenderFloorplanTiles()
        {
            var deckRooms = new List<StationRoomInfo>();
            for (int i = 0; i < _blueprint.Rooms.Count; i++)
            {
                if (_blueprint.Rooms[i].FloorIndex == ActiveDeckIndex)
                    deckRooms.Add(_blueprint.Rooms[i]);
            }

            int count = Math.Min(deckRooms.Count, MaxRoomTiles);
            while (_roomTiles.Count < count)
            {
                int captured = _roomTiles.Count;
                var btn = CreateButton(_canvasArea, string.Empty, new Color(0.12f, 0.24f, 0.36f), () => OnRoomTileClicked(captured));
                var lbl = btn.GetComponentInChildren<Text>();
                lbl.fontSize = 10;
                lbl.alignment = TextAnchor.MiddleCenter;
                _roomTiles.Add(btn);
                _roomTileImages.Add(btn.GetComponent<Image>());
                _roomTileLabels.Add(lbl);
                _roomTileIds.Add(string.Empty);
            }

            float spanX = Math.Max(10f, _blueprint.MaxX - _blueprint.MinX);
            float spanY = Math.Max(10f, _blueprint.MaxY - _blueprint.MinY);

            for (int i = 0; i < _roomTiles.Count; i++)
            {
                bool active = i < count;
                _roomTiles[i].gameObject.SetActive(active);
                if (!active) continue;

                var rm = deckRooms[i];
                _roomTileIds[i] = rm.Id;

                float ax0 = Mathf.Clamp01((rm.X0 - _blueprint.MinX) / spanX);
                float ax1 = Mathf.Clamp01((rm.X1 - _blueprint.MinX) / spanX);
                float ay0 = Mathf.Clamp01((rm.Y0 - _blueprint.MinY) / spanY);
                float ay1 = Mathf.Clamp01((rm.Y1 - _blueprint.MinY) / spanY);
                if (ax1 - ax0 < 0.08f) ax1 = Math.Min(1f, ax0 + 0.08f);
                if (ay1 - ay0 < 0.08f) ay1 = Math.Min(1f, ay0 + 0.08f);

                SetRect(_roomTiles[i].GetComponent<RectTransform>(), new Vector2(ax0, ay0), new Vector2(ax1, ay1), new Vector2(2f, 2f), new Vector2(-2f, -2f));

                int npcCount = CountNpcsInRoom(rm.Id);
                int itemCount = CountItemsInRoom(rm.Id);
                bool selected = string.Equals(rm.Id, SelectedRoomId, StringComparison.Ordinal);

                Color fill = new Color(0.12f, 0.25f, 0.38f, 0.90f);
                if (OccupancyHeatmapMode && LastOccupancyReport != null)
                {
                    var tier = OccupancyHeatTier.Empty;
                    for (int oi = 0; oi < LastOccupancyReport.Rooms.Count; oi++)
                    {
                        if (string.Equals(LastOccupancyReport.Rooms[oi].RoomId, rm.Id, StringComparison.Ordinal))
                        {
                            tier = LastOccupancyReport.Rooms[oi].HeatTier;
                            break;
                        }
                    }
                    if (tier == OccupancyHeatTier.Crowded) fill = new Color(0.68f, 0.16f, 0.28f, 0.94f);
                    else if (tier == OccupancyHeatTier.Lively) fill = new Color(0.12f, 0.48f, 0.34f, 0.92f);
                    else if (tier == OccupancyHeatTier.Quiet) fill = new Color(0.14f, 0.34f, 0.50f, 0.90f);
                    else fill = new Color(0.20f, 0.24f, 0.30f, 0.85f);
                }
                else if (WalkabilityOverlayMode && LastWalkabilityReport != null)
                {
                    if (LastWalkabilityReport.UnreachableRoomIds.Contains(rm.Id))
                        fill = new Color(0.68f, 0.16f, 0.26f, 0.94f);
                    else if (LastWalkabilityReport.OneWayTrapRoomIds.Contains(rm.Id))
                        fill = new Color(0.68f, 0.44f, 0.10f, 0.94f);
                    else
                        fill = new Color(0.12f, 0.48f, 0.34f, 0.92f);
                }
                else if (rm.Markers.Contains("port.dock")) fill = new Color(0.10f, 0.38f, 0.36f, 0.92f);
                else if (rm.Access == "staff" || rm.Access == "restricted") fill = new Color(0.38f, 0.14f, 0.20f, 0.92f);
                else if (itemCount > 0) fill = new Color(0.40f, 0.28f, 0.10f, 0.92f);
                if (selected) fill = Color.Lerp(fill, new Color(0.95f, 0.72f, 0.20f, 1f), 0.38f);

                _roomTileImages[i].color = fill;
                string badges = string.Empty;
                if (npcCount > 0) badges += $" [NPC:{npcCount}]";
                if (itemCount > 0) badges += $" [Shop:{itemCount}]";
                _roomTileLabels[i].text = $"{rm.Name}\n{(rm.X1 - rm.X0):0}x{(rm.Y1 - rm.Y0):0}m{badges}";
            }
        }

        private void RenderDiagnosticsAndInspector()
        {
            if (_headerText != null)
            {
                string catTag = string.Equals(_blueprint.Category, "relay_compound", StringComparison.Ordinal)
                    ? " [Relay Compound]"
                    : (string.Equals(_blueprint.Category, "surface_site", StringComparison.Ordinal) ? " [Surface Site]" : " [Hub Station]");
                string crossTag = _blueprint.CrossPackExitCount > 0
                    ? $", {_blueprint.CrossPackExitCount} cross-pack portal(s)"
                    : string.Empty;
                _headerText.text = $"{_blueprint.Name}{catTag} — {_blueprint.Rooms.Count} rooms, {_blueprint.Exits.Count} exits, {_blueprint.Items.Count} manifolds{crossTag}";
            }

            var issues = TacSimStationLayoutModel.Validate(_blueprint);
            if (LastWalkabilityReport == null) LastWalkabilityReport = TacSimStationWalkabilityModel.Analyze(_blueprint);
            LastProseLintReport = TacSimStationProseLinterModel.LintStationProse(_blueprint);
            LastDetailAuditReport = TacSimStationDetailAuditModel.Audit(_blueprint);
            LastPortBindingReport = TacSimStationPortBindingAuditModel.Audit(_blueprint, _catalog);
            if (_diagText != null)
            {
                if (LastOccupancyReport == null) LastOccupancyReport = TacSimStationOccupancyModel.Analyze(_blueprint, _catalog);
                string portPart = !string.IsNullOrEmpty(LastPortBindingReport.MatchedPortId)
                    ? $"  |  Port Roles {LastPortBindingReport.BindingScore}% ({LastPortBindingReport.BoundRoles}/{LastPortBindingReport.TotalRoles})"
                    : string.Empty;
                string walkSummary = $"Walkability {LastWalkabilityReport.WalkabilityScore}% ({LastWalkabilityReport.ReachableCount}/{LastWalkabilityReport.TotalRooms} reachable, {LastWalkabilityReport.OverlappingPairs.Count} overlaps, {LastWalkabilityReport.OneWayTrapRoomIds.Count} traps)  |  Prose {LastProseLintReport.ProseScore}% ({LastProseLintReport.Findings.Count} issues)  |  Details {LastDetailAuditReport.CoveragePct}% ({LastDetailAuditReport.TotalDetails} kw)  |  Occupancy {LastOccupancyReport.LivelinessScore}% ({LastOccupancyReport.TotalNpcs} cast, {LastOccupancyReport.Findings.Count} alerts){portPart}";
                if (issues.Count == 0 && LastWalkabilityReport.WalkabilityScore >= 90)
                {
                    _diagText.color = new Color(0.68f, 0.94f, 0.76f);
                    _diagText.text = walkSummary + "  |  Geometry & Connectivity: OK";
                }
                else
                {
                    _diagText.color = (issues.Count > 0 && issues[0].IsError) ? new Color(1f, 0.52f, 0.48f) : new Color(1f, 0.80f, 0.40f);
                    _diagText.text = issues.Count > 0
                        ? $"{walkSummary}  |  [{issues[0].Code}] {issues[0].Message}"
                        : walkSummary;
                }
            }

            var rm = FindRoom(SelectedRoomId);
            if (rm == null)
            {
                if (_roomDetailText != null) _roomDetailText.text = "Click a room tile on the blueprint to inspect or move it.";
                return;
            }
            var sb = new StringBuilder();
            sb.Append($"{rm.Id} [{rm.Kind}");
            if (!string.IsNullOrEmpty(rm.Access)) sb.Append("/" + rm.Access);
            sb.Append($"] Rect [{rm.X0:0},{rm.Y0:0} -> {rm.X1:0},{rm.Y1:0}]");
            if (rm.Markers.Count > 0) sb.Append("  Markers: " + string.Join(", ", rm.Markers));
            sb.AppendLine();
            sb.Append($"NPCs here: {CountNpcsInRoom(rm.Id)}  |  Storefront manifolds: {CountItemsInRoom(rm.Id)}  |  Look details: {rm.Details.Count}");
            if (_roomDetailText != null) _roomDetailText.text = sb.ToString();
            if (_roomNameInput != null) _roomNameInput.SetTextWithoutNotify(rm.Name);
            if (_roomShortInput != null) _roomShortInput.SetTextWithoutNotify(rm.ShortDesc);
        }

        public bool TriggerRepairFirstOneWayExit()
        {
            if (_doc == null || LastWalkabilityReport == null || LastWalkabilityReport.AsymmetricExits.Count == 0)
                return false;
            var asym = LastWalkabilityReport.AsymmetricExits[0];
            var updated = TacSimStationWalkabilityModel.RepairMissingReturnExit(_doc, asym.FromRoomId, asym.ToRoomId, out string exitId, asym.SuggestedReturnName);
            _onCommitDoc?.Invoke(updated, $"Added missing return exit {exitId} ({asym.ToRoomId} -> {asym.FromRoomId}).");
            return true;
        }

        public int TriggerRepairAllWalkability()
        {
            if (_doc == null) return 0;
            string startId = LastWalkabilityReport != null ? LastWalkabilityReport.StartRoomId : string.Empty;
            var updated = TacSimStationWalkabilityModel.RepairAllWalkabilityIssues(_doc, out int fixedCount, startId);
            if (fixedCount > 0)
                _onCommitDoc?.Invoke(updated, $"Healed station walkability ({fixedCount} fix(es)).");
            return fixedCount;
        }

        public int TriggerAutoArrangeActiveDeck()
        {
            if (_doc == null) return 0;
            var updated = TacSimStationAutoLayoutModel.AutoArrangeDeck(_doc, ActiveDeckIndex, out int moved);
            if (moved > 0)
                _onCommitDoc?.Invoke(updated, $"Auto-arranged {moved} room(s) on Deck {ActiveDeckIndex}.");
            return moved;
        }

        public int TriggerRepairPortBindings()
        {
            if (_doc == null || _blueprint == null) return 0;
            var updated = TacSimStationPortBindingAuditModel.Repair(_doc, _blueprint, _catalog, out int fixedCount);
            if (fixedCount > 0)
                _onCommitDoc?.Invoke(updated, $"Repaired {fixedCount} port role / berth gallery binding(s).");
            return fixedCount;
        }

        public StudioWingStampResult TriggerStampWing(string kind = "market_wing")
        {
            if (_doc == null) return null;
            var res = TacSimStationAutoLayoutModel.StampWingTemplate(_doc, ActiveDeckIndex, kind, SelectedRoomId);
            if (res.CreatedRoomIds.Count > 0)
            {
                SelectedRoomId = res.CreatedRoomIds[0];
                _onCommitDoc?.Invoke(res.Doc, $"Stamped {kind} ({res.CreatedRoomIds.Count} rooms) on Deck {ActiveDeckIndex}.");
            }
            return res;
        }

        public string ExportActiveDeckSvg()
        {
            return TacSimStationAutoLayoutModel.RenderDeckBlueprintSvg(_blueprint, ActiveDeckIndex);
        }

        private void OnDeckClicked(int idx)
        {
            if (idx < 0 || idx >= _deckIndices.Count) return;
            SelectDeck(_deckIndices[idx]);
        }

        private void OnRoomTileClicked(int idx)
        {
            if (idx < 0 || idx >= _roomTileIds.Count) return;
            string roomId = _roomTileIds[idx];
            if (ConnectExitMode && _doc != null)
            {
                if (string.IsNullOrEmpty(ConnectSourceRoomId))
                {
                    ConnectSourceRoomId = roomId;
                    return;
                }
                if (ConnectSourceRoomId != roomId)
                {
                    var updated = TacSimStationLayoutModel.AddExit(_doc, ConnectSourceRoomId, roomId, out string exitId);
                    ConnectExitMode = false;
                    ConnectSourceRoomId = string.Empty;
                    if (_connectModeLabel != null) _connectModeLabel.text = "Connect Exit";
                    SelectedRoomId = roomId;
                    _onCommitDoc?.Invoke(updated, $"Connected exit {exitId}.");
                    return;
                }
            }
            SelectedRoomId = roomId;
            RenderFloorplanTiles();
            RenderDiagnosticsAndInspector();
            _onRoomSelected?.Invoke(roomId);
        }

        private StationRoomInfo FindRoom(string id)
        {
            if (_blueprint == null || string.IsNullOrEmpty(id)) return null;
            for (int i = 0; i < _blueprint.Rooms.Count; i++)
            {
                if (string.Equals(_blueprint.Rooms[i].Id, id, StringComparison.Ordinal))
                    return _blueprint.Rooms[i];
            }
            return null;
        }

        private int CountNpcsInRoom(string roomId)
        {
            if (_catalog == null || _blueprint == null) return 0;
            int n = 0;
            for (int i = 0; i < _catalog.Npcs.Count; i++)
            {
                if (string.Equals(_catalog.Npcs[i].RoomPack, _blueprint.PackId, StringComparison.Ordinal) &&
                    string.Equals(_catalog.Npcs[i].Room, roomId, StringComparison.Ordinal))
                {
                    n++;
                }
            }
            return n;
        }

        private int CountItemsInRoom(string roomId)
        {
            if (_blueprint == null) return 0;
            int n = 0;
            for (int i = 0; i < _blueprint.Items.Count; i++)
            {
                if (string.Equals(_blueprint.Items[i].Room, roomId, StringComparison.Ordinal))
                    n++;
            }
            return n;
        }

        private void HideAllTiles()
        {
            for (int i = 0; i < _roomTiles.Count; i++)
                _roomTiles[i].gameObject.SetActive(false);
        }

        private void AddActionChip(Transform parent, string label, float x0, float x1, Action onClick, Color? bg = null)
        {
            var btn = CreateButton(parent, label, bg ?? new Color(0.14f, 0.22f, 0.34f), onClick);
            SetRect(btn.GetComponent<RectTransform>(), new Vector2(x0, 0.05f), new Vector2(x1, 0.26f), Vector2.zero, Vector2.zero);
        }

        private GameObject CreatePanel(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, Color color, TacSimUiTheme.ChromeKind chrome = TacSimUiTheme.ChromeKind.Panel)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            SetRect(go.GetComponent<RectTransform>(), anchorMin, anchorMax, offsetMin, offsetMax);
            if (color.a > 0f)
            {
                var img = go.AddComponent<Image>();
                TacSimUiTheme.ApplyPanelChrome(img, color, chrome);
            }
            return go;
        }

        private Text CreateText(Transform parent, string content, int fontSize, FontStyle style, TextAnchor align, Color color)
        {
            var go = new GameObject("Text", typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<Text>();
            t.font = _font;
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.alignment = align;
            t.color = color;
            t.text = content;
            return t;
        }

        private Button CreateButton(Transform parent, string label, Color bg, Action onClick)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(img, bg, TacSimUiTheme.ChromeKind.Button);
            var btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            if (onClick != null) btn.onClick.AddListener(() => onClick());
            var txt = CreateText(go.transform, label, 11, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.92f, 0.96f, 1f));
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(3f, 0f), new Vector2(-3f, 0f));
            return btn;
        }

        private InputField CreateInputField(Transform parent, string name, string placeholder)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var img = go.AddComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(img, new Color(0.06f, 0.09f, 0.14f, 0.98f), TacSimUiTheme.ChromeKind.Input);
            var input = go.AddComponent<InputField>();
            var ph = CreateText(go.transform, placeholder, 11, FontStyle.Italic, TextAnchor.MiddleLeft, new Color(0.50f, 0.60f, 0.72f));
            SetRect(ph.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 2f), new Vector2(-6f, -2f));
            var txt = CreateText(go.transform, string.Empty, 11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.92f, 0.96f, 1f));
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 2f), new Vector2(-6f, -2f));
            input.placeholder = ph;
            input.textComponent = txt;
            return input;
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
