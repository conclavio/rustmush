using System;
using System.Collections.Generic;
using System.Text;
using TacSim.Core;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// Procedural UGUI 2D Unit Look &amp; Damage Paper-Doll Pixel Painter view mounted inside
    /// `TacSimContentStudioModal` when `ContentStudioTab.Looks` is active.
    /// </summary>
    public sealed class TacSimLookStudioView
    {
        private static readonly Color[] SectionPalette =
        {
            new Color(0.35f, 0.65f, 1.00f, 0.92f),
            new Color(0.25f, 0.72f, 0.31f, 0.92f),
            new Color(0.82f, 0.60f, 0.13f, 0.92f),
            new Color(0.74f, 0.55f, 1.00f, 0.92f),
            new Color(0.97f, 0.47f, 0.73f, 0.92f),
            new Color(0.22f, 0.77f, 0.81f, 0.92f),
            new Color(1.00f, 0.65f, 0.34f, 0.92f),
        };

        private readonly GameObject _root;
        private readonly Font _font;
        private readonly Action<JsonNode, string> _onMutateDoc;
        private readonly Text _headerText;
        private readonly Text _summaryText;
        private readonly Transform _gridContainer;
        private readonly List<GameObject> _cellNodes = new List<GameObject>();

        private JsonNode _activeDoc;
        private ContentStudioCatalog _catalog;
        private StudioUnitLookModel _look;
        private StudioSpriteSheetModel _sheet;
        private int _spriteAnimStep;

        public char ActiveBrushGlyph { get; private set; } = 'F';
        public string ActiveTool { get; private set; } = "paint";
        public bool MirrorHorizontal { get; private set; } = true;
        public StudioUnitLookModel CurrentLook => _look;
        public StudioSpriteSheetModel CurrentSheet => _sheet;
        public int SpriteAnimationStep => _spriteAnimStep;
        public int RenderedCellCount => _cellNodes.Count;
        public string SummaryText => _summaryText != null ? _summaryText.text : string.Empty;
        public StudioLookSilhouetteAuditReport LastSilhouetteAudit { get; private set; }
        public StudioLookUnitBindingAuditReport LastUnitBindingAudit { get; private set; }
        public StudioSpriteMuzzleAuditReport LastSpriteMuzzleAudit { get; private set; }

        public TacSimLookStudioView(Transform parent, Font font, Action<JsonNode, string> onMutateDoc)
        {
            _font = font;
            _onMutateDoc = onMutateDoc;

            _root = new GameObject("LookStudioView");
            _root.transform.SetParent(parent, false);
            var rt = _root.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(10f, 10f);
            rt.offsetMax = new Vector2(-10f, -10f);

            var hdrGo = new GameObject("LookHeader");
            hdrGo.transform.SetParent(_root.transform, false);
            var hdrRt = hdrGo.AddComponent<RectTransform>();
            hdrRt.anchorMin = new Vector2(0f, 1f);
            hdrRt.anchorMax = new Vector2(1f, 1f);
            hdrRt.offsetMin = new Vector2(0f, -26f);
            hdrRt.offsetMax = Vector2.zero;
            _headerText = hdrGo.AddComponent<Text>();
            _headerText.font = _font;
            _headerText.fontSize = 13;
            _headerText.fontStyle = FontStyle.Bold;
            _headerText.color = new Color(0.88f, 0.94f, 1f);
            _headerText.alignment = TextAnchor.MiddleLeft;
            _headerText.text = "Unit Look & Paper-Doll Studio";

            // Action strip
            var barGo = new GameObject("LookToolbar");
            barGo.transform.SetParent(_root.transform, false);
            var barRt = barGo.AddComponent<RectTransform>();
            barRt.anchorMin = new Vector2(0f, 1f);
            barRt.anchorMax = new Vector2(1f, 1f);
            barRt.offsetMin = new Vector2(0f, -56f);
            barRt.offsetMax = new Vector2(0f, -28f);

            AddToolbarButton(barGo.transform, "Top Template", 0.00f, 0.19f, () => ApplyStarterTemplate("top"));
            AddToolbarButton(barGo.transform, "Upright", 0.20f, 0.39f, () => ApplyStarterTemplate("upright"));
            AddToolbarButton(barGo.transform, "Mirror X", 0.40f, 0.59f, ToggleMirrorHorizontal);
            AddToolbarButton(barGo.transform, "Prune Legend", 0.60f, 0.79f, TriggerPruneLegend);
            AddToolbarButton(barGo.transform, "Sync Unit", 0.80f, 1.00f, TriggerSyncLookToBoundUnits);

            // Paper-doll canvas area
            var gridPanel = new GameObject("DollGridCanvas");
            gridPanel.transform.SetParent(_root.transform, false);
            var gridRt = gridPanel.AddComponent<RectTransform>();
            gridRt.anchorMin = new Vector2(0f, 0.34f);
            gridRt.anchorMax = new Vector2(1f, 1f);
            gridRt.offsetMin = new Vector2(0f, 6f);
            gridRt.offsetMax = new Vector2(0f, -62f);
            var gridBg = gridPanel.AddComponent<Image>();
            gridBg.color = new Color(0.03f, 0.05f, 0.08f, 0.94f);
            _gridContainer = gridPanel.transform;

            // Bottom telemetry + model + coverage readout
            var sumPanel = new GameObject("LookSummaryPanel");
            sumPanel.transform.SetParent(_root.transform, false);
            var sumRt = sumPanel.AddComponent<RectTransform>();
            sumRt.anchorMin = new Vector2(0f, 0f);
            sumRt.anchorMax = new Vector2(1f, 0.33f);
            sumRt.offsetMin = Vector2.zero;
            sumRt.offsetMax = Vector2.zero;
            var sumBg = sumPanel.AddComponent<Image>();
            sumBg.color = new Color(0.04f, 0.07f, 0.11f, 0.94f);

            var sumTextGo = new GameObject("SummaryText");
            sumTextGo.transform.SetParent(sumPanel.transform, false);
            var stRt = sumTextGo.AddComponent<RectTransform>();
            stRt.anchorMin = Vector2.zero;
            stRt.anchorMax = Vector2.one;
            stRt.offsetMin = new Vector2(8f, 6f);
            stRt.offsetMax = new Vector2(-8f, -6f);
            _summaryText = sumTextGo.AddComponent<Text>();
            _summaryText.font = _font;
            _summaryText.fontSize = 11;
            _summaryText.color = new Color(0.78f, 0.88f, 0.96f);
            _summaryText.alignment = TextAnchor.UpperLeft;

            _root.SetActive(false);
        }

        public void SetVisible(bool visible)
        {
            if (_root != null) _root.SetActive(visible);
        }

        public void SetActiveBrush(char glyph)
        {
            ActiveBrushGlyph = glyph;
        }

        public void SetActiveTool(string tool)
        {
            if (tool == "fill" || tool == "eyedropper" || tool == "paint")
            {
                ActiveTool = tool;
                RenderSummary();
            }
        }

        public void ToggleMirrorHorizontal()
        {
            MirrorHorizontal = !MirrorHorizontal;
            RenderSummary();
        }

        public void Refresh(JsonNode doc, ContentStudioCatalog catalog)
        {
            _activeDoc = doc;
            _catalog = catalog;
            _look = TacSimLookStudioModel.Parse(doc);
            _sheet = TacSimSpriteSheetModel.Parse(doc);
            if (_look != null && _look.Doll != null && _look.Doll.Legend.Count > 0)
            {
                bool found = ActiveBrushGlyph == '.';
                for (int i = 0; i < _look.Doll.Legend.Count; i++)
                {
                    if (_look.Doll.Legend[i].Glyph == ActiveBrushGlyph)
                    {
                        found = true;
                        break;
                    }
                }
                if (!found) ActiveBrushGlyph = _look.Doll.Legend[0].Glyph;
            }
            RebuildGrid();
            RenderSummary();
        }

        public void PaintCellAt(int x, int y)
        {
            if (_look == null || _look.Doll == null) return;
            TacSimLookStudioModel.PaintCell(_look.Doll, x, y, ActiveBrushGlyph, MirrorHorizontal);
            Commit($"Painted paper-doll ({x}, {y}) with '{ActiveBrushGlyph}'.");
        }

        public void FloodFillDollAt(int x, int y)
        {
            if (_look == null || _look.Doll == null) return;
            if (!TacSimLookStudioModel.FloodFill(_look.Doll, x, y, ActiveBrushGlyph, MirrorHorizontal)) return;
            Commit($"Flood-filled paper-doll at ({x}, {y}) with '{ActiveBrushGlyph}'.");
        }

        public void ShiftDollGrid(int dx, int dy)
        {
            if (_look == null || _look.Doll == null) return;
            if (!TacSimLookStudioModel.ShiftGrid(_look.Doll, dx, dy)) return;
            Commit($"Shifted paper-doll by ({dx}, {dy}).");
        }

        public void FlipDollHorizontal()
        {
            if (_look == null || _look.Doll == null) return;
            if (!TacSimLookStudioModel.FlipHorizontal(_look.Doll)) return;
            Commit("Flipped paper-doll horizontally.");
        }

        public char SampleDollGlyphAt(int x, int y)
        {
            if (_look == null || _look.Doll == null) return '.';
            char picked = TacSimLookStudioModel.SampleGlyph(_look.Doll, x, y);
            ActiveBrushGlyph = picked;
            ActiveTool = "paint";
            RenderSummary();
            return picked;
        }

        public char SampleSpriteGlyphAt(string facing, string pose, int frameIndex, int x, int y)
        {
            if (_sheet == null) return '.';
            char picked = TacSimSpriteSheetModel.SamplePixel(_sheet, facing, pose, frameIndex, x, y);
            ActiveBrushGlyph = picked;
            ActiveTool = "paint";
            RenderSummary();
            return picked;
        }

        private void OnDollCellClicked(int x, int y)
        {
            if (ActiveTool == "eyedropper")
                SampleDollGlyphAt(x, y);
            else if (ActiveTool == "fill")
                FloodFillDollAt(x, y);
            else
                PaintCellAt(x, y);
        }

        public void ApplyStarterTemplate(string view)
        {
            if (_look == null) return;
            _look.Doll = TacSimLookStudioModel.BuildStarterDoll(view);
            ActiveBrushGlyph = _look.Doll.Legend.Count > 0 ? _look.Doll.Legend[0].Glyph : 'F';
            Commit($"Applied {view} starter paper-doll template.");
        }

        public void TriggerPruneLegend()
        {
            if (_look == null || _look.Doll == null) return;
            int removed = TacSimLookStudioModel.PruneUnusedLegend(_look.Doll);
            Commit($"Pruned {removed} unused legend glyph(s).");
        }

        public void TriggerSyncLookToBoundUnits()
        {
            if (_look == null || _catalog == null || _catalog.Units.Count == 0) return;
            int fixedCount = TacSimLookStudioModel.SyncLookToBoundUnits(_look, _catalog.Units);
            if (fixedCount <= 0) return;
            if (_look.Doll != null && _look.Doll.Legend.Count > 0)
                ActiveBrushGlyph = _look.Doll.Legend[0].Glyph;
            Commit($"Synced paper-doll legend & weapon badges to bound unit(s) ({fixedCount} fix(es)).");
        }

        public void AssignModel(string modelId, bool matchModelSize)
        {
            if (_look == null || string.IsNullOrWhiteSpace(modelId)) return;
            _look.Model = modelId.Trim();
            if (matchModelSize && _catalog != null)
            {
                for (int i = 0; i < _catalog.Models.Count; i++)
                {
                    if (string.Equals(_catalog.Models[i].Id, _look.Model, StringComparison.Ordinal))
                    {
                        _look.SizeWidthCm = _catalog.Models[i].SizeWidthCm;
                        _look.SizeHeightCm = _catalog.Models[i].SizeHeightCm;
                        break;
                    }
                }
            }
            Commit($"Assigned baked model {_look.Model}.");
        }

        public void CreateStarterSpriteSheet(string kind = "vehicle", string weaponId = "cannon")
        {
            if (_look == null) return;
            _sheet = TacSimSpriteSheetModel.BuildStarterSheet(kind, weaponId);
            _look.HasSprites = true;
            var updated = TacSimSpriteSheetModel.ApplyToDoc(_activeDoc, _sheet);
            _activeDoc = updated;
            RenderSummary();
            _onMutateDoc?.Invoke(updated, $"Created {kind} starter sprite sheet.");
        }

        public void PaintSpritePixel(string facing, string pose, int frameIndex, int x, int y, char glyph)
        {
            if (_sheet == null) return;
            TacSimSpriteSheetModel.PaintPixel(_sheet, facing, pose, frameIndex, x, y, glyph, MirrorHorizontal);
            var updated = TacSimSpriteSheetModel.ApplyToDoc(_activeDoc, _sheet);
            _activeDoc = updated;
            RenderSummary();
            _onMutateDoc?.Invoke(updated, $"Painted sprite pixel ({x}, {y}) on {facing} {pose}.");
        }

        public void SetSpriteAnchor(int x, int y)
        {
            if (_sheet == null) return;
            TacSimSpriteSheetModel.SetAnchor(_sheet, x, y);
            var updated = TacSimSpriteSheetModel.ApplyToDoc(_activeDoc, _sheet);
            _activeDoc = updated;
            RenderSummary();
            _onMutateDoc?.Invoke(updated, $"Updated sprite anchor to ({_sheet.Anchor.X}, {_sheet.Anchor.Y}).");
        }

        public void UpgradeSpritesToEightFacings()
        {
            if (_sheet == null) return;
            TacSimSpriteSheetModel.UpgradeToEightFacings(_sheet);
            var updated = TacSimSpriteSheetModel.ApplyToDoc(_activeDoc, _sheet);
            _activeDoc = updated;
            RenderSummary();
            _onMutateDoc?.Invoke(updated, "Upgraded sprite sheet to 8-way facings.");
        }

        public StudioSpritePlaybackResult StepSpriteAnimation(string facing = "front", string mode = "moving")
        {
            _spriteAnimStep = (_spriteAnimStep + 1) % 120;
            RenderSummary();
            return TacSimSpriteSheetModel.ResolvePlaybackFrame(_sheet, facing, mode, _spriteAnimStep);
        }

        public void FloodFillSpriteFrame(string facing, string pose, int frameIndex, int x, int y, char glyph)
        {
            if (_sheet == null) return;
            TacSimSpriteSheetModel.FloodFill(_sheet, facing, pose, frameIndex, x, y, glyph, MirrorHorizontal);
            var updated = TacSimSpriteSheetModel.ApplyToDoc(_activeDoc, _sheet);
            _activeDoc = updated;
            RenderSummary();
            _onMutateDoc?.Invoke(updated, $"Flood-filled region at ({x}, {y}) on {facing} {pose}.");
        }

        public void ShiftSpriteFrame(string facing, string pose, int frameIndex, int dx, int dy)
        {
            if (_sheet == null) return;
            TacSimSpriteSheetModel.ShiftFrame(_sheet, facing, pose, frameIndex, dx, dy);
            var updated = TacSimSpriteSheetModel.ApplyToDoc(_activeDoc, _sheet);
            _activeDoc = updated;
            RenderSummary();
            _onMutateDoc?.Invoke(updated, $"Shifted {facing} {pose} frame by ({dx}, {dy}).");
        }

        public void FlipSpriteFrameHorizontal(string facing, string pose, int frameIndex)
        {
            if (_sheet == null) return;
            TacSimSpriteSheetModel.FlipFrameHorizontal(_sheet, facing, pose, frameIndex);
            var updated = TacSimSpriteSheetModel.ApplyToDoc(_activeDoc, _sheet);
            _activeDoc = updated;
            RenderSummary();
            _onMutateDoc?.Invoke(updated, $"Flipped {facing} {pose} frame horizontally.");
        }

        public void CopyStillToMovingFrame(string facing, int index)
        {
            if (_sheet == null) return;
            if (!TacSimSpriteSheetModel.CopyStillToMovingFrame(_sheet, facing, index)) return;
            var updated = TacSimSpriteSheetModel.ApplyToDoc(_activeDoc, _sheet);
            _activeDoc = updated;
            RenderSummary();
            _onMutateDoc?.Invoke(updated, $"Copied still frame into {facing} moving[{index}].");
        }

        public int TriggerRepairSpriteSheet()
        {
            if (_sheet == null) return 0;
            int fixedCount = TacSimSpriteSheetModel.RepairSheet(_sheet);
            if (fixedCount <= 0) return 0;
            var updated = TacSimSpriteSheetModel.ApplyToDoc(_activeDoc, _sheet);
            _activeDoc = updated;
            RenderSummary();
            _onMutateDoc?.Invoke(updated, $"Repaired {fixedCount} sprite sheet issue(s).");
            return fixedCount;
        }

        public int TriggerSyncSpriteMuzzles()
        {
            if (_sheet == null) return 0;
            var slots = CollectBoundWeaponSlots();
            int fixedCount = TacSimSpriteSheetModel.SyncMuzzlesToUnits(_sheet, slots);
            if (fixedCount <= 0) return 0;
            var updated = TacSimSpriteSheetModel.ApplyToDoc(_activeDoc, _sheet);
            _activeDoc = updated;
            RenderSummary();
            _onMutateDoc?.Invoke(updated, $"Synced {fixedCount} sprite muzzle pin(s) to bound unit weapons.");
            return fixedCount;
        }

        private List<string> CollectBoundWeaponSlots()
        {
            var slots = new List<string>();
            if (_look == null || _catalog == null) return slots;
            var seen = new HashSet<string>(StringComparer.Ordinal);
            for (int i = 0; i < _catalog.Units.Count; i++)
            {
                var u = _catalog.Units[i];
                if (!_look.Units.Contains(u.UnitId)) continue;
                for (int w = 0; w < u.WeaponSlots.Count; w++)
                {
                    if (seen.Add(u.WeaponSlots[w])) slots.Add(u.WeaponSlots[w]);
                }
            }
            return slots;
        }

        public void TriggerAutoCenterFrames()
        {
            if (_activeDoc == null) return;
            var centered = TacSimLookSilhouetteAuditModel.AutoCenterLookFrames(_activeDoc, out int fixedCount);
            if (fixedCount <= 0) return;
            _activeDoc = centered;
            _look = TacSimLookStudioModel.Parse(centered);
            _sheet = TacSimSpriteSheetModel.Parse(centered);
            RebuildGrid();
            RenderSummary();
            _onMutateDoc?.Invoke(centered, $"Auto-centered {fixedCount} frame(s).");
        }

        public bool TriggerSyncModelSize()
        {
            if (_activeDoc == null || _catalog == null) return false;
            var snapped = TacSimLookSilhouetteAuditModel.SyncLookSizeToModel(_activeDoc, _catalog.Models, out bool changed);
            if (!changed) return false;
            _activeDoc = snapped;
            _look = TacSimLookStudioModel.Parse(snapped);
            _sheet = TacSimSpriteSheetModel.Parse(snapped);
            RebuildGrid();
            RenderSummary();
            _onMutateDoc?.Invoke(snapped, "Snapped look size_cm to assigned baked model dimensions.");
            return true;
        }

        private void Commit(string message)
        {
            if (_look == null) return;
            var updated = TacSimLookStudioModel.ApplyToDoc(_activeDoc, _look);
            _activeDoc = updated;
            RebuildGrid();
            RenderSummary();
            _onMutateDoc?.Invoke(updated, message);
        }

        private void RebuildGrid()
        {
            for (int i = 0; i < _cellNodes.Count; i++)
            {
                if (_cellNodes[i] != null) UnityEngine.Object.DestroyImmediate(_cellNodes[i]);
            }
            _cellNodes.Clear();

            if (_look == null || _look.Doll == null || _look.Doll.Width <= 0 || _look.Doll.Height <= 0)
                return;

            var doll = _look.Doll;
            float cw = 1f / doll.Width;
            float ch = 1f / doll.Height;

            for (int y = 0; y < doll.Height; y++)
            {
                string row = y < doll.Rows.Count ? doll.Rows[y] : string.Empty;
                for (int x = 0; x < doll.Width; x++)
                {
                    char c = x < row.Length ? row[x] : '.';
                    int legendIdx = FindLegendIndex(doll, c);
                    Color cellColor = c == '.' || c == ' '
                        ? new Color(0.10f, 0.13f, 0.18f, 0.55f)
                        : legendIdx >= 0
                            ? SectionPalette[legendIdx % SectionPalette.Length]
                            : new Color(0.65f, 0.18f, 0.22f, 0.9f);

                    var cellGo = new GameObject($"Cell_{x}_{y}");
                    cellGo.transform.SetParent(_gridContainer, false);
                    var crt = cellGo.AddComponent<RectTransform>();
                    crt.anchorMin = new Vector2(x * cw, 1f - (y + 1) * ch);
                    crt.anchorMax = new Vector2((x + 1) * cw, 1f - y * ch);
                    crt.offsetMin = new Vector2(1f, 1f);
                    crt.offsetMax = new Vector2(-1f, -1f);
                    var img = cellGo.AddComponent<Image>();
                    img.color = cellColor;

                    var btn = cellGo.AddComponent<Button>();
                    int cx = x;
                    int cy = y;
                    btn.onClick.AddListener(() => OnDollCellClicked(cx, cy));

                    if (c != '.' && c != ' ')
                    {
                        var lblGo = new GameObject("Glyph");
                        lblGo.transform.SetParent(cellGo.transform, false);
                        var lrt = lblGo.AddComponent<RectTransform>();
                        lrt.anchorMin = Vector2.zero;
                        lrt.anchorMax = Vector2.one;
                        lrt.offsetMin = Vector2.zero;
                        lrt.offsetMax = Vector2.zero;
                        var txt = lblGo.AddComponent<Text>();
                        txt.font = _font;
                        txt.fontSize = 10;
                        txt.fontStyle = FontStyle.Bold;
                        txt.color = Color.black;
                        txt.alignment = TextAnchor.MiddleCenter;
                        txt.text = c.ToString();
                    }

                    _cellNodes.Add(cellGo);
                }
            }
        }

        private void RenderSummary()
        {
            if (_look == null)
            {
                _headerText.text = "No look document loaded.";
                _summaryText.text = "Select a crates/mush-pixel/looks/*.json document on the left.";
                return;
            }
            var issues = TacSimLookStudioModel.Validate(_look, _catalog?.Models);
            int errCount = 0;
            for (int i = 0; i < issues.Count; i++)
                if (issues[i].IsError) errCount++;

            _headerText.text = $"{_look.Label} [{_look.Short}]  |  Model: {(string.IsNullOrEmpty(_look.Model) ? "(none)" : _look.Model)}  |  {(_look.SizeWidthCm / 100.0):0.00}m x {(_look.SizeHeightCm / 100.0):0.00}m";

            var sb = new StringBuilder();
            sb.AppendLine($"Validation: {(errCount == 0 ? "PASS" : errCount + " error(s)")}  |  Tool: {ActiveTool}  |  Brush: '{ActiveBrushGlyph}'  |  Mirror X: {(MirrorHorizontal ? "ON" : "OFF")}");
            LastSilhouetteAudit = TacSimLookSilhouetteAuditModel.Audit(_activeDoc, _catalog != null ? _catalog.Models : null);
            LastUnitBindingAudit = TacSimLookStudioModel.AuditUnitBinding(_look, _catalog != null ? _catalog.Units : null);
            sb.AppendLine($"Readability: {LastSilhouetteAudit.ReadabilityScore}%  |  Unit Binding: {LastUnitBindingAudit.BindingScore}% ({LastUnitBindingAudit.CoveredSections.Count}/{LastUnitBindingAudit.CoveredSections.Count + LastUnitBindingAudit.MissingSections.Count} sections)  |  Doll Fill: {LastSilhouetteAudit.DollFillPct}% (Sym {LastSilhouetteAudit.DollSymmetryPct}%)");
            sb.AppendLine($"Units ({_look.Units.Count}): {string.Join(", ", _look.Units)}");
            if (_look.Doll != null)
            {
                sb.AppendLine($"Doll: {_look.Doll.View} {_look.Doll.Width}x{_look.Doll.Height} ({_look.Doll.Legend.Count} legend glyphs)");
            }
            if (_sheet != null)
            {
                var spIssues = TacSimSpriteSheetModel.Validate(_sheet);
                var boundSlots = CollectBoundWeaponSlots();
                LastSpriteMuzzleAudit = boundSlots.Count > 0
                    ? TacSimSpriteSheetModel.AuditMuzzlesAgainstUnits(_sheet, boundSlots)
                    : null;
                string muzzleSuffix = LastSpriteMuzzleAudit != null
                    ? $" | Muzzles: {LastSpriteMuzzleAudit.Score}%"
                    : string.Empty;
                sb.AppendLine($"Sprites: {_sheet.Width}x{_sheet.Height} | Facings: {_sheet.Facings.Count} | Anchor: ({_sheet.Anchor.X},{_sheet.Anchor.Y}) | Step: {_spriteAnimStep} | Sheet: {(spIssues.Count == 0 ? "PASS" : spIssues.Count + " issue(s)")}{muzzleSuffix}");
            }
            else
            {
                LastSpriteMuzzleAudit = null;
            }
            if (_catalog != null && _catalog.Models.Count > 0)
            {
                sb.AppendLine($"Baked Model Catalog: {_catalog.Models.Count} models available");
            }
            for (int i = 0; i < Math.Min(3, issues.Count); i++)
                sb.AppendLine($"  - {issues[i].Message}");

            _summaryText.text = sb.ToString().TrimEnd();
        }

        private static int FindLegendIndex(StudioDollModel doll, char c)
        {
            for (int i = 0; i < doll.Legend.Count; i++)
            {
                if (doll.Legend[i].Glyph == c) return i;
            }
            return -1;
        }

        private void AddToolbarButton(Transform parent, string label, float x0, float x1, Action onClick)
        {
            var go = new GameObject("Btn_" + label);
            go.transform.SetParent(parent, false);
            var rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(x0, 0f);
            rt.anchorMax = new Vector2(x1, 1f);
            rt.offsetMin = new Vector2(2f, 2f);
            rt.offsetMax = new Vector2(-2f, -2f);
            var img = go.AddComponent<Image>();
            img.color = new Color(0.14f, 0.22f, 0.32f, 0.95f);
            var btn = go.AddComponent<Button>();
            btn.onClick.AddListener(() => onClick?.Invoke());

            var tgo = new GameObject("Label");
            tgo.transform.SetParent(go.transform, false);
            var trt = tgo.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = Vector2.zero;
            trt.offsetMax = Vector2.zero;
            var txt = tgo.AddComponent<Text>();
            txt.font = _font;
            txt.fontSize = 11;
            txt.fontStyle = FontStyle.Bold;
            txt.color = Color.white;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.text = label;
        }
    }
}
