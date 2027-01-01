using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The keys 1 to 8 of the older helm, and when its bar stands.</summary>
    public sealed partial class TacSimMissionOverlays
    {
        // Wave 191: Unified WoW-style Context-Swapping Bottom Numbered Action Bar (`[1]`–`[8]`) slot tables
        private readonly List<Action> _spaceHelmSlotActions = new List<Action>(8);
        private readonly List<string> _spaceHelmSlotLabels = new List<string>(8);
        private readonly List<OverlaySlotChrome> _spaceHelmSlotChrome = new List<OverlaySlotChrome>(8);

        /// <summary>A row of it can be seen. On a passage and at a berth it stands empty, and the numbers belong to the strip under it.</summary>
        public bool IsSpaceHelmActionBarActive => _seatedAtHelm && _orbitalOpsBar != null && _orbitalOpsBar.activeSelf &&
            _spaceHelmSlotChrome.Exists(slot => slot.Button != null && slot.Button.gameObject.activeInHierarchy);

        public bool TriggerSpaceHelmActionSlot(int slotIndex)
        {
            if (slotIndex < 0 || slotIndex >= _spaceHelmSlotActions.Count) return false;
            var button = slotIndex < _spaceHelmSlotChrome.Count ? _spaceHelmSlotChrome[slotIndex].Button : null;
            if (button != null && !button.gameObject.activeInHierarchy) return false;
            if (button != null && !button.interactable)
            {
                var order = button.GetComponent<TacSimOrderButton>();
                if (order != null) order.Tell();
                return false;
            }
            _spaceHelmSlotActions[slotIndex]?.Invoke();
            return true;
        }

        /// <summary>The quiet helm stands, so nothing of the older one does. Each frame of the cockpit asks for the bar of an encounter again.</summary>
        private bool _isHelmQuiet;

        internal void SetHelmQuiet(bool isQuiet)
        {
            if (_isHelmQuiet == isQuiet) return;
            _isHelmQuiet = isQuiet;
            RefreshOrbitalOpsVisibility();
            RefreshOrbitalQuestStrip();
            RefreshSpaceFireCard();
        }

        /// <summary>
        /// Declutters the Bridge HUD for commercial/new-player flight by hiding the 8-button Zero-G
        /// Mining row and 9-button Naval Combat row when no rocks, weapons, or hostile contacts are
        /// active unless the pilot explicitly opens the OPS / TAC drawer.
        /// </summary>
        public void RefreshOrbitalOpsVisibility()
        {
            bool showHelm = _seatedAtHelm && !_isHelmQuiet &&
                            (_surface == null || !_surface.IsExcursionActive) &&
                            (_arena == null || !_arena.IsArenaActive);
            if (_orbitalOpsBar == null) return;
            _orbitalOpsBar.SetActive(showHelm);
            if (!showHelm) return;

            bool hasRock = false;
            bool hasHostile = false;
            if (_space != null)
            {
                if (_space.HasClusterMiningTelemetry || !string.IsNullOrEmpty(_space.SelectedRockId))
                    hasRock = true;
                var blips = _space.RadarBlips;
                if (blips != null)
                {
                    for (int i = 0; i < blips.Count; i++)
                    {
                        if (blips[i].IsRock) hasRock = true;
                        if (blips[i].IsHostile || blips[i].IsTorpedo) hasHostile = true;
                    }
                }
            }
            bool hasWeaponsOrLock = _space != null &&
                                    ((_space.FireMounts != null && _space.FireMounts.Count > 0) ||
                                     (_space.ActiveLock != null && !string.IsNullOrEmpty(_space.ActiveLock.ShipId)) ||
                                     hasHostile);

            bool showMining = IsOpsDrawerExpanded || hasRock;
            bool showTac = IsOpsDrawerExpanded || hasWeaponsOrLock;

            if (_zeroGMiningRow != null) _zeroGMiningRow.SetActive(showMining);
            if (_navalTacticalRow != null) _navalTacticalRow.SetActive(showTac);

            bool anyOpsRow = showMining || showTac;
            if (_orbitalOpsBarBg != null)
                _orbitalOpsBarBg.color = anyOpsRow ? new Color(0.03f, 0.08f, 0.14f, 0.92f) : Color.clear;
            if (_orbitalOpsBarRt != null)
            {
                // Keep exact horizontal anchor (`452..-16`) cleanly above HelmFlightDeckBar (`96..144`)
                // and collapse vertical height cleanly when docked/unarmed so `_orbitalQuestStrip` docks cleanly above.
                float topY = anyOpsRow ? 228f : 148f;
                _orbitalOpsBarRt.offsetMin = new Vector2(452f, 148f);
                _orbitalOpsBarRt.offsetMax = new Vector2(-16f, topY);
            }
            RefreshOrbitalOpsBarInteractivity();
        }
    }
}
