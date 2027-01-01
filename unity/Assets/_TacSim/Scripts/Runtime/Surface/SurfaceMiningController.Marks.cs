using System;
using System.Collections.Generic;
using TacSim.Core;
using TacSim.World;
using TMPro;
using UnityEngine;

namespace TacSim.Surface
{
    /// <summary>The marks that stand on the ground: what was read there, and the rigs of others.</summary>
    public sealed partial class SurfaceMiningController
    {
        private void RebuildLiveReadingsMarkers(List<JsonNode> readings)
        {
            _lastReadings = readings;
            _oreBeacons.Clear();
            QuestMatchedBeaconCount = 0;
            if (_markersRoot == null || TerrainGrid == null) return;
            for (int i = _markersRoot.childCount - 1; i >= 0; i--)
            {
                var ch = _markersRoot.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(ch);
                else DestroyImmediate(ch);
            }

            if (readings == null) return;
            const int MaxReadingMarkers = 64;
            int spawned = 0;
            for (int i = 0; i < readings.Count && spawned < MaxReadingMarkers; i++)
            {
                var r = readings[i];
                var cell = r["cell"].AsArray();
                if (cell == null || cell.Count < 2) continue;
                int siteCx = cell[0].AsInt(AuthoritativeSiteCellX);
                int siteCy = cell[1].AsInt(AuthoritativeSiteCellY);
                if (!TerrainGrid.IsSiteCellInWindow(siteCx, siteCy))
                    continue;
                // The line of the server ends in the way from the ship. A driver goes by the way from the rig, which the lists add.
                string txt = r.Str("text", r.Str("line", "Ore Reading"));
                string grade = r.Str("grade", string.Empty);
                if (!ReadingPassesFilter(r, ReadingFilterMode))
                    continue;
                var echo = TacSimEcho.Read(r);
                bool isRich = string.Equals(grade, "rich", StringComparison.Ordinal);
                bool isQuest = IsQuestMatchingReading(r);
                if (isQuest) QuestMatchedBeaconCount++;
                Vector3 wp = SurfaceStageOrigin + TerrainGrid.SiteCellToLocalPos(siteCx, siteCy, 2.2f);
                _oreBeacons.Add(new SurfaceOreBeaconPoint(wp, txt, isRich, siteCx, siteCy, isQuest, echo));
                Color beaconCol = isQuest
                    ? new Color(1.0f, 0.86f, 0.24f)
                    : echo?.Color ?? (isRich ? new Color(0.2f, 1f, 0.58f) : new Color(0.32f, 0.85f, 1f));
                string beaconLabel = isQuest ? $"[QUEST] {txt}" : txt;
                if (echo != null) beaconLabel = beaconLabel.Replace(": ", "\n");
                SpawnBeaconPillarAtSiteCell(siteCx, siteCy, beaconLabel, beaconCol, isRich || isQuest || echo?.IsOdd == true || echo?.IsStrong == true);
                spawned++;
            }
        }

        private void RebuildOtherRigsVisuals(List<JsonNode> others)
        {
            if (_otherRigsRoot == null || TerrainGrid == null) return;
            for (int i = _otherRigsRoot.childCount - 1; i >= 0; i--)
            {
                var ch = _otherRigsRoot.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(ch);
                else DestroyImmediate(ch);
            }

            if (others == null) return;
            const int MaxOtherRigs = 32;
            int spawned = 0;
            for (int i = 0; i < others.Count && spawned < MaxOtherRigs; i++)
            {
                var o = others[i];
                var c = o["cell"].AsArray();
                if (c == null || c.Count < 2) continue;
                int siteCx = c[0].AsInt(AuthoritativeSiteCellX);
                int siteCy = c[1].AsInt(AuthoritativeSiteCellY);
                // Omit rigs outside the current drive/site window instead of clamping them to its border!
                if (!TerrainGrid.IsSiteCellInWindow(siteCx, siteCy))
                    continue;
                Vector3 wp = SurfaceStageOrigin + TerrainGrid.SiteCellToLocalPos(siteCx, siteCy, 0f);
                string tag = o.Bool("sounding", false) ? "OTHER RIG [SOUNDING!]" : "OTHER RIG [o]";
                TacSimVehicleVisualFactory.SpawnSurfaceRover(Catalog, _otherRigsRoot, tag, wp, 90f, isEscort: true);
                spawned++;
            }
        }

        private void SpawnBeaconPillarAtSiteCell(int siteCx, int siteCy, string label, Color color, bool isRich = false)
        {
            Vector3 wp = SurfaceStageOrigin + TerrainGrid.SiteCellToLocalPos(siteCx, siteCy, 0f);
            var root = new GameObject($"PocketBeacon_{siteCx}_{siteCy}");
            root.transform.SetParent(_markersRoot, false);
            root.transform.position = wp;

            var halo = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            halo.name = "OreYieldHaloRing";
            halo.transform.SetParent(root.transform, false);
            halo.transform.localPosition = new Vector3(0f, 0.14f, 0f);
            float haloDia = isRich ? 7.8f : 4.8f;
            halo.transform.localScale = new Vector3(haloDia, 0.08f, haloDia);
            var hc = halo.GetComponent<Collider>();
            if (hc != null) { if (Application.isPlaying) Destroy(hc); else DestroyImmediate(hc); }
            string colorKey = $"{Mathf.RoundToInt(Mathf.Clamp01(color.r) * 255f):X2}{Mathf.RoundToInt(Mathf.Clamp01(color.g) * 255f):X2}{Mathf.RoundToInt(Mathf.Clamp01(color.b) * 255f):X2}";
            halo.GetComponent<MeshRenderer>().sharedMaterial =
                UrpMaterialFactory.GetHologramUnlit($"BeaconHalo_{isRich}_{colorKey}", new Color(color.r, color.g, color.b, isRich ? 0.42f : 0.26f));

            var beam = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            beam.transform.SetParent(root.transform, false);
            beam.transform.localPosition = new Vector3(0f, 3.5f, 0f);
            beam.transform.localScale = new Vector3(0.45f, 3.5f, 0.45f);
            var bc = beam.GetComponent<Collider>();
            if (bc != null) { if (Application.isPlaying) Destroy(bc); else DestroyImmediate(bc); }
            beam.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetHologramUnlit($"Beacon_{color}", new Color(color.r, color.g, color.b, 0.62f));

            var tagGo = new GameObject("PocketLabel");
            tagGo.transform.SetParent(root.transform, false);
            tagGo.transform.localPosition = new Vector3(0f, 7.6f, 0f);
            var bb = tagGo.AddComponent<WorldBillboard>();
            var tmpGo = new GameObject("Txt");
            tmpGo.transform.SetParent(tagGo.transform, false);
            var tmp = tmpGo.AddComponent<TextMeshPro>();
            tmp.richText = false;
            tmp.text = label.Replace("<", "‹").Replace(">", "›");
            tmp.fontSize = 4.2f;
            tmp.color = color;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.rectTransform.sizeDelta = new Vector2(18f, 3f);
            bb.NameplateText = tmp;
        }
    }
}
