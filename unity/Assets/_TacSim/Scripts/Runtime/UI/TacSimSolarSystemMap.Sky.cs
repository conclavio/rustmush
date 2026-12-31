using System;
using System.Collections.Generic;
using TacSim.Space;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The old picture of the sky: the pane at the left with its tool bar, the texture that is drawn by the pixel, and the mouse in it.</summary>
    public sealed partial class TacSimSolarSystemMap
    {
        public bool IsTilted3D => _tiltDeg > 5f;
        public float Zoom => _zoom;
        public bool LastOrreryHasQuestDestinationRing
        {
            get
            {
                Settle();
                return _hasQuestRing;
            }
            private set => _hasQuestRing = value;
        }
        private bool _hasQuestRing;

        private const int TexSize = 512;

        private RawImage _orreryImage;
        private RectTransform _orreryRect;
        private Transform _labelsLayer;
        private Texture2D _orreryTex;
        private Color32[] _pixels;

        private Text _captionText;
        private bool _dirty = true;
        private TacSimChartState _sky;

        private Image _tiltBtnImg;
        private Image _lagBtnImg;
        private Image _routesBtnImg;

        private readonly List<Text> _bodyLabelPool = new List<Text>();

        private float _tiltDeg = 38f;
        private float _yawDeg = -18f;
        private float _zoom = 1.0f;
        private Vector2 _panUv = Vector2.zero;
        private bool _showLagRings = true;
        private bool _showRoutes = true;
        private float _pulsePhase;
        private float _nextAnimRedrawAt;

        private sealed class OrreryPointerRelay : MonoBehaviour, IPointerClickHandler, IDragHandler, IScrollHandler
        {
            public TacSimSolarSystemMap Owner;
            public void OnPointerClick(PointerEventData eventData) => Owner?.HandleOrreryClick(eventData);
            public void OnDrag(PointerEventData eventData) => Owner?.HandleOrreryDrag(eventData);
            public void OnScroll(PointerEventData eventData) => Owner?.HandleOrreryScroll(eventData);

            private void OnDestroy()
            {
                if (Owner == null || Owner._orreryTex == null) return;
                if (Application.isPlaying) Destroy(Owner._orreryTex);
                else DestroyImmediate(Owner._orreryTex);
                Owner._orreryTex = null;
            }
        }

        partial void PutOldSky()
        {
            _bodyLabelPool.Clear();
            // Left pane: Interactive 512x512 Holo-Orrery viewport + toolbar
            var leftPane = CreatePanel(Chart.Sky, "OrreryPane", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, OldBack);

            var toolbar = CreatePanel(leftPane.transform, "OrreryToolbar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -36f), new Vector2(-8f, -6f), Color.clear);
            var tbHlg = toolbar.AddComponent<HorizontalLayoutGroup>();
            tbHlg.spacing = 6f;
            tbHlg.childControlWidth = true;
            tbHlg.childControlHeight = true;
            tbHlg.childForceExpandWidth = true;

            _tiltBtnImg = CreateButton(toolbar.transform, "3D TILT", new Color(0.20f, 0.52f, 0.72f), ToggleTiltMode).GetComponent<Image>();
            _lagBtnImg = CreateButton(toolbar.transform, "LAG RINGS", new Color(0.20f, 0.52f, 0.72f), ToggleLagRings).GetComponent<Image>();
            _routesBtnImg = CreateButton(toolbar.transform, "ROUTES", new Color(0.20f, 0.52f, 0.72f), ToggleRoutes).GetComponent<Image>();
            CreateButton(toolbar.transform, "ZOOM -", new Color(0.14f, 0.26f, 0.38f), () => AdjustZoom(-0.25f));
            CreateButton(toolbar.transform, "ZOOM +", new Color(0.14f, 0.26f, 0.38f), () => AdjustZoom(+0.25f));
            CreateButton(toolbar.transform, "RESET", new Color(0.22f, 0.26f, 0.34f), ResetView);
            CreateButton(toolbar.transform, "REFRESH", new Color(0.14f, 0.40f, 0.50f), AskForChart);

            var viewportGo = new GameObject("OrreryViewport", typeof(RectTransform), typeof(RawImage));
            viewportGo.transform.SetParent(leftPane.transform, false);
            _orreryRect = viewportGo.GetComponent<RectTransform>();
            SetRect(_orreryRect, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(8f, 28f), new Vector2(-8f, -42f));

            _orreryTex = new Texture2D(TexSize, TexSize, TextureFormat.RGBA32, false)
            {
                name = "TacSimSolarOrreryTex",
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            _pixels = new Color32[TexSize * TexSize];
            _orreryImage = viewportGo.GetComponent<RawImage>();
            _orreryImage.texture = _orreryTex;
            _orreryImage.color = Color.white;
            _orreryImage.raycastTarget = true;

            var relay = viewportGo.AddComponent<OrreryPointerRelay>();
            relay.Owner = this;

            var labelsGo = new GameObject("BodyLabelsLayer", typeof(RectTransform));
            labelsGo.transform.SetParent(viewportGo.transform, false);
            SetRect(labelsGo.GetComponent<RectTransform>(), Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _labelsLayer = labelsGo.transform;

            _captionText = CreateText(leftPane.transform, "Drag to orbit 3D holo | Scroll to zoom | Click any body to plot corridor passage", 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.58f, 0.76f, 0.88f));
            SetRect(_captionText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(8f, 4f), new Vector2(-8f, 26f));
            RefreshToggleHighlights();
            RedrawOrreryTexture();
            SkyView = new OldPane
            {
                Root = leftPane,
                Draws = state =>
                {
                    _sky = state;
                    if (state.Frame != null)
                        _captionText.text = FormattableString.Invariant($"Log scale past {state.Frame.ScaleR0Au:0.0} AU (edge {state.Frame.ScaleAuMax:0.0} AU) | Rings: 3/6/12/24 light-min | Drag to orbit, scroll to zoom, click body");
                    RedrawOrreryTexture();
                },
            };
        }

        public void ToggleTiltMode()
        {
            _tiltDeg = _tiltDeg > 5f ? 0f : 38f;
            RefreshToggleHighlights();
            _dirty = true;
            RedrawOrreryTexture();
        }

        public void ToggleLagRings()
        {
            _showLagRings = !_showLagRings;
            RefreshToggleHighlights();
            _dirty = true;
            RedrawOrreryTexture();
        }

        public void ToggleRoutes()
        {
            _showRoutes = !_showRoutes;
            RefreshToggleHighlights();
            _dirty = true;
            RedrawOrreryTexture();
        }

        public void AdjustZoom(float delta)
        {
            _zoom = Mathf.Clamp(_zoom + delta, 0.70f, 3.0f);
            _dirty = true;
            RedrawOrreryTexture();
        }

        public void ResetView()
        {
            _tiltDeg = 38f;
            _yawDeg = -18f;
            _zoom = 1.0f;
            _panUv = Vector2.zero;
            RefreshToggleHighlights();
            _dirty = true;
            RedrawOrreryTexture();
        }

        private void Update()
        {
            if (!IsOpen || CurrentFrame == null) return;
            if (Time.unscaledTime >= _nextAnimRedrawAt)
            {
                _nextAnimRedrawAt = Time.unscaledTime + 0.08f; // crisp ~12 Hz pulse along plotted route
                _pulsePhase = (_pulsePhase + 0.03f) % 1.0f;
                _dirty = true;
            }
            if (_dirty)
            {
                RedrawOrreryTexture();
            }
        }

        private void HandleOrreryClick(PointerEventData eventData)
        {
            if (CurrentFrame == null || _orreryRect == null || eventData == null) return;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(_orreryRect, eventData.position, eventData.pressEventCamera, out Vector2 local))
                return;

            Rect r = _orreryRect.rect;
            if (r.width <= 1f || r.height <= 1f) return;
            Vector2 uv = new Vector2((local.x - r.x) / r.width, (local.y - r.y) / r.height);
            var hit = CurrentFrame.FindNearestPrimaryBody(uv, _zoom, _panUv, _tiltDeg, _yawDeg, maxDistUv: 0.075f);
            if (hit != null)
                Pick(pick => pick.PickBody(hit.Id));
        }

        private void HandleOrreryDrag(PointerEventData eventData)
        {
            if (eventData == null) return;
            _yawDeg = (_yawDeg + eventData.delta.x * 0.45f) % 360f;
            _tiltDeg = Mathf.Clamp(_tiltDeg - eventData.delta.y * 0.35f, 0f, 65f);
            RefreshToggleHighlights();
            _dirty = true;
            RedrawOrreryTexture();
        }

        private void HandleOrreryScroll(PointerEventData eventData)
        {
            if (eventData == null) return;
            AdjustZoom(eventData.scrollDelta.y * 0.12f);
        }

        private void RefreshToggleHighlights()
        {
            Color on = new Color(0.20f, 0.56f, 0.76f, 1f);
            Color off = new Color(0.12f, 0.20f, 0.28f, 0.92f);
            if (_tiltBtnImg != null) _tiltBtnImg.color = IsTilted3D ? on : off;
            if (_lagBtnImg != null) _lagBtnImg.color = _showLagRings ? on : off;
            if (_routesBtnImg != null) _routesBtnImg.color = _showRoutes ? on : off;
        }

        private void RedrawOrreryTexture()
        {
            _dirty = false;
            LastOrreryHasQuestDestinationRing = false;
            if (_orreryTex == null || _pixels == null) return;

            // 1. Deep space radial gradient background
            Color32 bgOuter = new Color32(7, 11, 18, 255);
            Color32 bgInner = new Color32(15, 24, 38, 255);
            float half = TexSize * 0.5f;
            for (int y = 0; y < TexSize; y++)
            {
                float dy = (y - half) / half;
                int row = y * TexSize;
                for (int x = 0; x < TexSize; x++)
                {
                    float dx = (x - half) / half;
                    float t = Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy));
                    t *= t;
                    _pixels[row + x] = new Color32(
                        (byte)(bgOuter.r + (bgInner.r - bgOuter.r) * t),
                        (byte)(bgOuter.g + (bgInner.g - bgOuter.g) * t),
                        (byte)(bgOuter.b + (bgInner.b - bgOuter.b) * t),
                        255);
                }
            }

            // Subtle azimuth crosshairs through Sun
            Color32 gridCol = new Color32(28, 44, 64, 255);
            if (CurrentFrame != null)
            {
                Vector2 sunUv = CurrentFrame.ProjectEclipticToUv(0.0, 0.0, 0.0, _zoom, _panUv, _tiltDeg, _yawDeg, out _);
                Vector2 pxSun = UvToPx(sunUv);

                for (int deg = 0; deg < 360; deg += 45)
                {
                    Vector2 outerUv = CurrentFrame.ProjectEclipticToUv(CurrentFrame.ScaleAuMax, deg, 0.0, _zoom, _panUv, _tiltDeg, _yawDeg, out _);
                    DrawLine(pxSun, UvToPx(outerUv), gridCol, dashed: true);
                }

                // 2. Planetary orbital rings
                Color32 orbitCol = new Color32(52, 72, 96, 255);
                for (int i = 0; i < CurrentFrame.Bodies.Count; i++)
                {
                    var b = CurrentFrame.Bodies[i];
                    if (!string.IsNullOrEmpty(b.ParentId) || b.RadiusAu <= 0.01) continue;
                    Color32 ringCol = string.Equals(b.Id, Picked.RingBody, StringComparison.OrdinalIgnoreCase)
                        ? new Color32(90, 175, 225, 255)
                        : (b.Here ? new Color32(140, 120, 58, 255) : orbitCol);
                    Vector2 prev = Vector2.zero;
                    const int Segs = 72;
                    for (int s = 0; s <= Segs; s++)
                    {
                        double lon = (360.0 * s) / Segs;
                        Vector2 uv = CurrentFrame.ProjectEclipticToUv(b.RadiusAu, lon, 0.0, _zoom, _panUv, _tiltDeg, _yawDeg, out _);
                        Vector2 p = UvToPx(uv);
                        if (s > 0) DrawLine(prev, p, ringCol, dashed: false);
                        prev = p;
                    }
                }

                // 3. Light-lag rings (3, 6, 12, 24 light-minutes from current body)
                if (_showLagRings)
                {
                    Color32 lagCol = new Color32(58, 122, 152, 255);
                    for (int r = 0; r < TacSimSolarChartFrame.LagRingMinutes.Length; r++)
                    {
                        var ring = CurrentFrame.ComputeLagRingUv(TacSimSolarChartFrame.LagRingMinutes[r], _zoom, _panUv, _tiltDeg, _yawDeg, steps: 80);
                        for (int k = 1; k < ring.Count; k++)
                            DrawLine(UvToPx(ring[k - 1]), UvToPx(ring[k]), lagCol, dashed: true);
                    }
                }

                // 4. Multi-leg corridor trade routes
                if (_showRoutes)
                {
                    for (int i = 0; i < CurrentFrame.Routes.Count; i++)
                    {
                        var route = CurrentFrame.Routes[i];
                        bool isQuestRoute = _sky?.QuestPort != null && string.Equals(route.PortId, _sky.QuestPort, StringComparison.OrdinalIgnoreCase);
                        bool isSel = Picked.Port != null && string.Equals(route.PortId, Picked.Port, StringComparison.OrdinalIgnoreCase);
                        bool highlight = isSel || isQuestRoute;
                        Color32 routeCol = isQuestRoute
                            ? new Color32(255, 224, 96, 255)
                            : (isSel ? new Color32(255, 212, 92, 255) : new Color32(165, 136, 76, 255));

                        var poly = CurrentFrame.ComputeRoutePolylineUv(route, _zoom, _panUv, _tiltDeg, _yawDeg);
                        for (int k = 1; k < poly.Count; k++)
                        {
                            Vector2 p0 = UvToPx(poly[k - 1]);
                            Vector2 p1 = UvToPx(poly[k]);
                            DrawLine(p0, p1, routeCol, dashed: !highlight);
                            if (highlight)
                            {
                                DrawLine(p0 + Vector2.up, p1 + Vector2.up, routeCol, dashed: false);
                                Vector2 pulse = Vector2.Lerp(p0, p1, _pulsePhase);
                                DrawFilledCircle(pulse, 3.5f, new Color32(255, 248, 190, 255));
                            }
                        }
                    }
                }

                // 5. Glowing Sun at center
                DrawFilledCircle(pxSun, 12f, new Color32(95, 72, 24, 255));
                DrawFilledCircle(pxSun, 8f, new Color32(215, 168, 62, 255));
                DrawFilledCircle(pxSun, 5f, new Color32(255, 240, 170, 255));

                // 6. Planetary bodies + 3D ecliptic inclination stems + selection reticles + labels
                int labelIdx = 0;
                for (int i = 0; i < CurrentFrame.Bodies.Count; i++)
                {
                    var b = CurrentFrame.Bodies[i];
                    if (!string.IsNullOrEmpty(b.ParentId)) continue;

                    Vector2 uv = CurrentFrame.ProjectBodyToUv(b, _zoom, _panUv, _tiltDeg, _yawDeg, out Vector2 footUv);
                    Vector2 p = UvToPx(uv);
                    Vector2 pf = UvToPx(footUv);

                    if (Vector2.Distance(p, pf) > 1.5f)
                    {
                        DrawLine(pf, p, new Color32(90, 130, 160, 255), dashed: false);
                        DrawFilledCircle(pf, 2f, new Color32(90, 130, 160, 255));
                    }

                    Color32 bodyCol = GetPlanetColor(b.Id, b.Here);
                    float radius = b.Here ? 6.5f : 5.0f;
                    DrawFilledCircle(p, radius, bodyCol);

                    if (b.Here)
                        DrawCircleOutline(p, 11.5f, new Color32(242, 201, 76, 255));

                    if (string.Equals(b.Id, Picked.RingBody, StringComparison.OrdinalIgnoreCase))
                        DrawCircleOutline(p, 14.5f, new Color32(92, 224, 255, 255));

                    bool isQuestBody = _sky?.QuestBody != null && string.Equals(b.Id, _sky.QuestBody, StringComparison.OrdinalIgnoreCase);
                    if (isQuestBody)
                    {
                        DrawCircleOutline(p, 16.5f, new Color32(255, 220, 72, 255));
                        DrawCircleOutline(p, 18.0f, new Color32(255, 236, 130, 255));
                        LastOrreryHasQuestDestinationRing = true;
                    }

                    PositionBodyLabel(labelIdx++, b, uv, isQuestBody);
                }
                HideUnusedLabels(labelIdx);
            }
            else
            {
                // Clean standby Sun & concentric rings when awaiting first server frame
                Vector2 center = new Vector2(half, half);
                DrawCircleOutline(center, 60f, gridCol);
                DrawCircleOutline(center, 120f, gridCol);
                DrawCircleOutline(center, 185f, gridCol);
                DrawFilledCircle(center, 7f, new Color32(245, 211, 107, 255));
                HideUnusedLabels(0);
            }

            _orreryTex.SetPixels32(_pixels);
            _orreryTex.Apply(false, false);
        }

        private void PositionBodyLabel(int poolIndex, SolarChartBody body, Vector2 uv, bool isQuestTarget)
        {
            if (_labelsLayer == null) return;
            while (_bodyLabelPool.Count <= poolIndex)
            {
                var lbl = CreateText(_labelsLayer, "", 11, FontStyle.Bold, TextAnchor.MiddleLeft, Color.white);
                lbl.rectTransform.sizeDelta = new Vector2(130f, 20f);
                _bodyLabelPool.Add(lbl);
            }
            var t = _bodyLabelPool[poolIndex];
            t.gameObject.SetActive(true);
            string baseLabel = body.Here ? $"★ {body.Label}" : body.Label;
            t.text = isQuestTarget ? $"[!] {baseLabel}" : baseLabel;
            t.color = isQuestTarget
                ? new Color(1f, 0.88f, 0.34f)
                : (body.Here
                    ? new Color(0.96f, 0.82f, 0.34f)
                    : (string.Equals(body.Id, Picked.RingBody, StringComparison.OrdinalIgnoreCase)
                        ? new Color(0.45f, 0.94f, 1f)
                        : new Color(0.76f, 0.88f, 0.96f)));
            var rt = t.rectTransform;
            rt.anchorMin = uv;
            rt.anchorMax = uv;
            rt.pivot = new Vector2(0f, 0.5f);
            rt.anchoredPosition = new Vector2(10f, 2f);
        }

        private void HideUnusedLabels(int startIdx)
        {
            for (int i = startIdx; i < _bodyLabelPool.Count; i++)
            {
                if (_bodyLabelPool[i] != null)
                    _bodyLabelPool[i].gameObject.SetActive(false);
            }
        }

        private static Color32 GetPlanetColor(string id, bool here)
        {
            if (here) return new Color32(242, 201, 76, 255);
            string k = (id ?? string.Empty).ToLowerInvariant();
            if (k.Contains("mercury")) return new Color32(176, 168, 160, 255);
            if (k.Contains("venus")) return new Color32(232, 206, 146, 255);
            if (k.Contains("earth")) return new Color32(92, 174, 242, 255);
            if (k.Contains("mars")) return new Color32(218, 108, 72, 255);
            if (k.Contains("ceres")) return new Color32(116, 214, 232, 255);
            if (k.Contains("vesta")) return new Color32(198, 204, 214, 255);
            if (k.Contains("jupiter")) return new Color32(216, 166, 118, 255);
            if (k.Contains("saturn")) return new Color32(226, 202, 138, 255);
            return new Color32(160, 196, 216, 255);
        }

        private static Vector2 UvToPx(Vector2 uv)
        {
            return new Vector2(uv.x * (TexSize - 1), uv.y * (TexSize - 1));
        }

        private void Plot(int x, int y, Color32 col)
        {
            if ((uint)x >= TexSize || (uint)y >= TexSize) return;
            _pixels[y * TexSize + x] = col;
        }

        private void DrawFilledCircle(Vector2 center, float radius, Color32 col)
        {
            int cx = Mathf.RoundToInt(center.x);
            int cy = Mathf.RoundToInt(center.y);
            int r = Mathf.CeilToInt(radius);
            float rSq = radius * radius;
            for (int dy = -r; dy <= r; dy++)
            {
                for (int dx = -r; dx <= r; dx++)
                {
                    if (dx * dx + dy * dy <= rSq)
                        Plot(cx + dx, cy + dy, col);
                }
            }
        }

        private void DrawCircleOutline(Vector2 center, float radius, Color32 col)
        {
            int segs = Mathf.Clamp(Mathf.RoundToInt(radius * 4f), 24, 144);
            Vector2 prev = Vector2.zero;
            for (int i = 0; i <= segs; i++)
            {
                float a = (Mathf.PI * 2f * i) / segs;
                Vector2 p = new Vector2(center.x + Mathf.Cos(a) * radius, center.y + Mathf.Sin(a) * radius);
                if (i > 0) DrawLine(prev, p, col, dashed: false);
                prev = p;
            }
        }

        private void DrawLine(Vector2 a, Vector2 b, Color32 col, bool dashed)
        {
            int x0 = Mathf.RoundToInt(a.x);
            int y0 = Mathf.RoundToInt(a.y);
            int x1 = Mathf.RoundToInt(b.x);
            int y1 = Mathf.RoundToInt(b.y);
            int dx = Mathf.Abs(x1 - x0);
            int dy = Mathf.Abs(y1 - y0);
            int sx = x0 < x1 ? 1 : -1;
            int sy = y0 < y1 ? 1 : -1;
            int err = dx - dy;
            int step = 0;
            int guard = TexSize * 3;
            while (guard-- > 0)
            {
                if (!dashed || ((step / 4) % 2 == 0))
                    Plot(x0, y0, col);
                if (x0 == x1 && y0 == y1) break;
                int e2 = err * 2;
                if (e2 > -dy) { err -= dy; x0 += sx; }
                if (e2 < dx) { err += dx; y0 += sy; }
                step++;
            }
        }
    }
}
