using System;
using System.Collections.Generic;
using TacSim.Core;
using TacSim.UI;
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
            _labels.Clear();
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
                var row = Ground.Site?.RowOf(r.Str("target", string.Empty));
                SpawnReadingMark(siteCx, siteCy, row == null ? txt : $"{row.Target} {row.Words}", row != null ? TacSimGroundMarks.Of(row) : new TacSimGroundMark(TacSimGroundSign.Pocket), row != null && row.Target == _stepTarget, row?.IsHere == true);
                spawned++;
            }
        }

        /// <summary>A thin ring on the ground where the pointer is: a press there drives to it.</summary>
        private Transform BuildPointerRing()
        {
            const int corners = 32;
            const float radius = 1.7f;
            var ring = new GameObject("SurfaceHoverDriveCursor");
            ring.transform.SetParent(transform, false);
            ring.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            var line = ring.AddComponent<LineRenderer>();
            (line.useWorldSpace, line.loop, line.alignment) = (false, true, LineAlignment.TransformZ);
            line.sharedMaterial = UrpMaterialFactory.GetHologramUnlit("SurfaceHoverCursorMat", new Color(TacSimPalette.Text.r, TacSimPalette.Text.g, TacSimPalette.Text.b, 0.45f));
            line.startWidth = line.endWidth = 0.22f;
            line.positionCount = corners;
            for (int at = 0; at < corners; at++)
            {
                float angle = at * 2f * Mathf.PI / corners;
                line.SetPosition(at, new Vector3(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius, 0f));
            }
            return ring.transform;
        }

        /// <param name="own">The rigs of the player. The picked one is there already, as the one that drives.</param>
        private void RebuildOtherRigsVisuals(List<JsonNode> others, List<JsonNode> own)
        {
            NameRig(ActiveRoverRig, $"Rig {AddressedRigSlot}");
            if (_otherRigsRoot == null || TerrainGrid == null) return;
            for (int i = _otherRigsRoot.childCount - 1; i >= 0; i--)
            {
                var ch = _otherRigsRoot.GetChild(i).gameObject;
                if (Application.isPlaying) Destroy(ch);
                else DestroyImmediate(ch);
            }

            foreach (var rig in own ?? new List<JsonNode>())
                if (rig.Int("slot") != AddressedRigSlot && rig["cell"].AsArray() is { Count: >= 2 } at && TerrainGrid.IsSiteCellInWindow(at[0].AsInt(), at[1].AsInt()))
                    NameRig(TacSimVehicleVisualFactory.SpawnSurfaceRover(Catalog, _otherRigsRoot, $"Rig {rig.Int("slot")}", SurfaceStageOrigin + TerrainGrid.SiteCellToLocalPos(at[0].AsInt(), at[1].AsInt(), 0f), 90f, isEscort: true), $"Rig {rig.Int("slot")}");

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
                string tag = o.Bool("sounding", false) ? "other rig, sounding" : "other rig";
                NameRig(TacSimVehicleVisualFactory.SpawnSurfaceRover(Catalog, _otherRigsRoot, tag, wp, 90f, isEscort: true), tag);
                spawned++;
            }
        }

        /// <summary>The name over a rig, in the ink of every other name: amber is for the quest.</summary>
        private static void NameRig(SpawnedGroundVehicleRig rig, string name)
        {
            if (rig?.Root == null) return;
            foreach (var board in rig.Root.GetComponentsInChildren<WorldBillboard>(true))
                if (board.NameplateText != null) (board.NameplateText.text, board.NameplateText.color) = (name, TacSimPalette.Text);
        }

        private readonly List<Transform> _labels = new List<Transform>();
        /// <summary>From here on a label grows with its distance, so that its words can be read, and not without end, or those far off would lie on each other.</summary>
        private const float LabelNear = 18f, MostOfLabel = 5f;

        private void SizeLabels()
        {
            var camera = Camera.main;
            if (camera == null) return;
            foreach (var label in _labels)
            {
                if (label == null) continue;
                float grown = Mathf.Clamp(Vector3.Distance(camera.transform.position, label.position) / LabelNear, 1f, MostOfLabel);
                label.localScale = Vector3.one * grown;
                label.localPosition = new Vector3(0f, PoleHeight + OverPole * grown, 0f);
            }
        }

        private string _stepTarget;

        /// <summary>The next step of the quest names this reading, or none. Its mark alone is amber.</summary>
        internal void NameStep(string target)
        {
            if (_stepTarget == target) return;
            _stepTarget = target;
            if (_lastReadings != null && TerrainGrid != null) RebuildLiveReadingsMarkers(_lastReadings);
        }

        /// <summary>How large a mark lies on the ground, from its middle to its edge, in meters. It is the same for each, whatever was read there.</summary>
        private const float MarkRadius = 2.6f, MarkLine = 0.3f, MarkOverGround = 0.3f, PoleHeight = 7f, OverPole = 0.6f;

        /// <summary>
        /// A reading in the view: the same mark as in its row and on the map (<see cref="TacSimGroundMarks"/>), flat on the ground, with a thin pole and its
        /// name and words over it. None is larger or brighter for what was read there.
        /// </summary>
        private void SpawnReadingMark(int siteCx, int siteCy, string label, TacSimGroundMark mark, bool isOfStep, bool isUnderTheRig)
        {
            Vector3 wp = SurfaceStageOrigin + TerrainGrid.SiteCellToLocalPos(siteCx, siteCy, 0f);
            var root = new GameObject($"PocketBeacon_{siteCx}_{siteCy}");
            root.transform.SetParent(_markersRoot, false);
            root.transform.position = wp;
            var ink = TacSimGroundMarks.InkOf(mark, isOfStep);
            string key = isOfStep ? "Step" : mark.IsWorkedOut ? "WorkedOut" : "Plain";
            var lines = UrpMaterialFactory.GetHologramUnlit($"ReadingMark_{key}", new Color(ink.r, ink.g, ink.b, 0.9f));

            foreach (var part in TacSimGroundMarks.Parts(mark))
            {
                // A mark counts down and the view counts north, so its upper edge points north.
                Vector3 On(Vector2 point) => new Vector3(point.x * MarkRadius, MarkOverGround, -point.y * MarkRadius);
                float wide = part.Wide > 0f ? part.Wide * MarkRadius : MarkLine;
                if (part.Points.Length == 1) Stroke(On(part.Points[0]) - new Vector3(wide / 2f, 0f, 0f), On(part.Points[0]) + new Vector3(wide / 2f, 0f, 0f));
                else if (!part.HasGaps) Stroke(Array.ConvertAll(part.Points, On));
                else
                    for (int i = 1; i < part.Points.Length; i++)
                        for (int dash = 0; dash < 3; dash++)
                            Stroke(On(Vector2.Lerp(part.Points[i - 1], part.Points[i], dash * 0.4f)), On(Vector2.Lerp(part.Points[i - 1], part.Points[i], dash * 0.4f + 0.2f)));

                void Stroke(params Vector3[] points)
                {
                    var stroke = new GameObject("MarkStroke");
                    stroke.transform.SetParent(root.transform, false);
                    // A line faces along the forward axis of its object, and this one is to lie flat.
                    stroke.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                    var line = stroke.AddComponent<LineRenderer>();
                    line.useWorldSpace = false;
                    line.alignment = LineAlignment.TransformZ;
                    line.sharedMaterial = lines;
                    line.startWidth = line.endWidth = wide;
                    line.positionCount = points.Length;
                    // In the turned object x stays, and its y is the north of the view.
                    for (int at = 0; at < points.Length; at++) line.SetPosition(at, new Vector3(points[at].x, points[at].z, -points[at].y));
                }
            }

            // Through the rig itself no pole goes. The name stands over it.
            if (!isUnderTheRig)
            {
                var pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                pole.name = "MarkPole";
                pole.transform.SetParent(root.transform, false);
                pole.transform.localPosition = new Vector3(0f, PoleHeight / 2f, 0f);
                pole.transform.localScale = new Vector3(0.16f, PoleHeight / 2f, 0.16f);
                var solid = pole.GetComponent<Collider>();
                if (solid != null) { if (Application.isPlaying) Destroy(solid); else DestroyImmediate(solid); }
                pole.GetComponent<MeshRenderer>().sharedMaterial = UrpMaterialFactory.GetHologramUnlit($"ReadingPole_{key}", new Color(ink.r, ink.g, ink.b, 0.4f));
            }

            var tagGo = new GameObject("PocketLabel");
            tagGo.transform.SetParent(root.transform, false);
            tagGo.transform.localPosition = new Vector3(0f, PoleHeight + OverPole, 0f);
            var bb = tagGo.AddComponent<WorldBillboard>();
            var tmpGo = new GameObject("Txt");
            tmpGo.transform.SetParent(tagGo.transform, false);
            var tmp = tmpGo.AddComponent<TextMeshPro>();
            tmp.richText = false;
            tmp.text = label.Replace("<", "‹").Replace(">", "›");
            tmp.fontSize = 4.2f;
            tmp.color = ink;
            tmp.alignment = TextAlignmentOptions.Center;
            tmp.textWrappingMode = TextWrappingModes.NoWrap;
            tmp.rectTransform.sizeDelta = new Vector2(18f, 3f);
            bb.NameplateText = tmp;
            _labels.Add(tagGo.transform);
        }
    }
}
