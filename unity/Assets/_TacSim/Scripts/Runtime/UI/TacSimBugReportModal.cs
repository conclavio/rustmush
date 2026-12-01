using System;
using System.Collections;
using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.UI
{
    public sealed class BugReportContextSnapshot
    {
        public string Character = string.Empty;
        public string Room = string.Empty;
        public string Stage = string.Empty;
        public List<string> RecentLogs = new List<string>();
    }

    /// <summary>
    /// In-game Bug Reporter modal (`[BUG]` button / `[F12]`).
    /// Captures a clean gameplay screenshot BEFORE opening the modal, downscales it to a
    /// compact JPEG, lets the player pick a category and type a description, auto-attaches
    /// live character/room/stage/commit/log metadata, and posts to `POST /api/bug-reports`.
    /// </summary>
    public sealed class TacSimBugReportModal : MonoBehaviour
    {
        public const int MaxScreenshotWidthPx = 1280;

        public bool IsOpen => _modalRoot != null && _modalRoot.activeSelf;
        public bool IsAnyInputFocused => _descriptionInput != null && _descriptionInput.isFocused;
        public string SelectedCategory { get; private set; } = "gameplay";
        public bool IncludeScreenshot { get; private set; } = true;
        public byte[] CapturedScreenshotBytes => _capturedJpegBytes;
        public string StatusMessageForTests => _statusText != null ? _statusText.text : string.Empty;
        public InputField DescriptionInputForTests => _descriptionInput;
        public int AnnotationStrokeCount => _undoStack.Count;
        public Texture2D PreviewTextureForTests => _previewTexture;

        public event Action<MushAuthClient.BugReportPayload, Action<bool, string>> OnSubmitRequested;
        public event Action<string> OnReportSubmitted;

        private static readonly (string id, string label)[] Categories =
        {
            ("gameplay", "GAMEPLAY"),
            ("ui", "UI / HUD"),
            ("3d", "3D / WORLD"),
            ("network", "NETWORK"),
            ("other", "OTHER")
        };

        private static readonly (string label, Color32 color)[] MarkerColors =
        {
            ("RED", new Color32(255, 48, 48, 255)),
            ("GOLD", new Color32(255, 210, 48, 255)),
            ("CYAN", new Color32(48, 232, 255, 255))
        };

        private sealed class ScreenshotDrawSurface : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
        {
            public TacSimBugReportModal Owner;
            private bool _drawing;
            private Vector2 _lastUv;

            public void OnPointerDown(PointerEventData eventData)
            {
                if (Owner == null || !TryEventToUv(eventData, out Vector2 uv)) return;
                _drawing = true;
                _lastUv = uv;
                Owner.BeginMarkerStroke();
                Owner.DrawMarkerStrokeNormalized(uv, uv, applyAndEncode: false);
                Owner.ApplyPreviewPixelsOnly();
            }

            public void OnDrag(PointerEventData eventData)
            {
                if (!_drawing || Owner == null || !TryEventToUv(eventData, out Vector2 uv)) return;
                Owner.DrawMarkerStrokeNormalized(_lastUv, uv, applyAndEncode: false);
                _lastUv = uv;
                Owner.ApplyPreviewPixelsOnly();
            }

            public void OnPointerUp(PointerEventData eventData)
            {
                if (!_drawing || Owner == null) return;
                _drawing = false;
                Owner.FinishMarkerStroke();
            }

            private bool TryEventToUv(PointerEventData eventData, out Vector2 uv)
            {
                uv = Vector2.zero;
                var rt = transform as RectTransform;
                if (rt == null) return false;
                if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(rt, eventData.position, eventData.pressEventCamera, out Vector2 local))
                    return false;
                Rect r = rt.rect;
                if (r.width <= 1f || r.height <= 1f) return false;
                uv = new Vector2(
                    Mathf.Clamp01((local.x - r.xMin) / r.width),
                    Mathf.Clamp01((local.y - r.yMin) / r.height));
                return true;
            }
        }

        private Font _font;
        private GameObject _modalRoot;
        private RawImage _previewImage;
        private Text _previewMetaText;
        private Button _toggleShotBtn;
        private Text _toggleShotBtnLbl;
        private Text _contextText;
        private InputField _descriptionInput;
        private Text _statusText;
        private Button _submitBtn;
        private Text _submitBtnLbl;
        private readonly List<Image> _categoryImages = new List<Image>();
        private readonly List<Image> _markerColorImages = new List<Image>();
        private int _selectedMarkerColorIdx;

        private Texture2D _previewTexture;
        private Color32[] _cleanPixels;
        private Color32[] _workingPixels;
        private readonly List<Color32[]> _undoStack = new List<Color32[]>();
        private bool _annotationsDirty;
        private byte[] _capturedJpegBytes;
        private BugReportContextSnapshot _lastContext = new BugReportContextSnapshot();
        private Func<BugReportContextSnapshot> _contextProvider;
        private bool _isCapturing;
        private bool _isSubmitting;

        public void BuildModal(Transform parent, Font sharedFont)
        {
            _font = sharedFont != null ? sharedFont : Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            _modalRoot = CreatePanel(
                parent,
                "BugReportModal",
                new Vector2(0.5f, 0.5f),
                new Vector2(0.5f, 0.5f),
                new Vector2(-460f, -295f),
                new Vector2(460f, 295f),
                new Color(0.03f, 0.06f, 0.11f, 0.99f));

            var bugHdrBar = CreatePanel(_modalRoot.transform, "BugHeaderChrome", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, -46f), new Vector2(-8f, -4f), new Color(0.10f, 0.08f, 0.14f, 0.96f));
            TacSimUiTheme.ApplyHeaderChrome(bugHdrBar.GetComponent<Image>(), new Color(0.10f, 0.08f, 0.14f, 0.96f), new Color(0.95f, 0.44f, 0.28f));
            CreatePanel(_modalRoot.transform, "TopAccent", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -3f), Vector2.zero, new Color(0.95f, 0.44f, 0.28f, 0.95f));

            var hdr = CreateText(_modalRoot.transform, "REPORT A BUG — CAPTURED SCREENSHOT & LOGS [F12]", 17, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.72f, 0.56f));
            SetRect(hdr.rectTransform, new Vector2(0f, 1f), new Vector2(0.80f, 1f), new Vector2(18f, -42f), new Vector2(0f, -8f));

            var closeBtn = CreateButton(_modalRoot.transform, "CLOSE [ESC]", new Color(0.45f, 0.16f, 0.18f), () => SetOpen(false));
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-118f, -40f), new Vector2(-14f, -10f));

            // Left column: Screenshot preview (drawable!) + Marker toolbar + Retake / Include toggle
            var leftCol = CreatePanel(_modalRoot.transform, "ScreenshotColumn", new Vector2(0f, 0f), new Vector2(0.47f, 1f), new Vector2(16f, 16f), new Vector2(-8f, -52f), new Color(0.05f, 0.09f, 0.15f, 0.95f));
            var shotHdr = CreateText(leftCol.transform, "ATTACHED SCREENSHOT (DRAG TO CIRCLE / MARK)", 11, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.68f, 0.86f, 0.98f));
            shotHdr.resizeTextForBestFit = true;
            shotHdr.resizeTextMinSize = 9;
            shotHdr.resizeTextMaxSize = 11;
            SetRect(shotHdr.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -26f), new Vector2(-10f, -4f));

            var frameGo = CreatePanel(leftCol.transform, "PreviewFrame", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -242f), new Vector2(-10f, -28f), new Color(0.02f, 0.04f, 0.07f, 1f));
            var rawGo = new GameObject("ScreenshotPreview", typeof(RectTransform), typeof(RawImage));
            rawGo.transform.SetParent(frameGo.transform, false);
            _previewImage = rawGo.GetComponent<RawImage>();
            _previewImage.color = Color.white;
            _previewImage.raycastTarget = true;
            SetRect(_previewImage.rectTransform, Vector2.zero, Vector2.one, new Vector2(3f, 3f), new Vector2(-3f, -3f));
            var drawSurface = rawGo.AddComponent<ScreenshotDrawSurface>();
            drawSurface.Owner = this;

            // Marker Annotation Toolbar (RED / GOLD / CYAN / UNDO / CLEAR)
            var markerRow = CreatePanel(leftCol.transform, "MarkerToolbar", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -274f), new Vector2(-10f, -246f), Color.clear);
            var mHlg = markerRow.AddComponent<HorizontalLayoutGroup>();
            mHlg.spacing = 4f;
            mHlg.childControlWidth = true;
            mHlg.childControlHeight = true;
            mHlg.childForceExpandWidth = true;
            _markerColorImages.Clear();
            for (int i = 0; i < MarkerColors.Length; i++)
            {
                int capturedIdx = i;
                Color32 mc = MarkerColors[i].color;
                var mBtn = CreateButton(markerRow.transform, MarkerColors[i].label, new Color(mc.r / 255f * 0.65f, mc.g / 255f * 0.65f, mc.b / 255f * 0.65f), () => SelectMarkerColor(capturedIdx));
                mBtn.name = $"MarkerColor_{MarkerColors[i].label}";
                var mLbl = mBtn.GetComponentInChildren<Text>();
                if (mLbl != null) { mLbl.fontSize = 10; mLbl.resizeTextForBestFit = true; mLbl.resizeTextMinSize = 8; mLbl.resizeTextMaxSize = 10; }
                _markerColorImages.Add(mBtn.GetComponent<Image>());
            }
            var undoBtn = CreateButton(markerRow.transform, "UNDO", new Color(0.24f, 0.30f, 0.40f), UndoLastMarkerStroke);
            undoBtn.name = "MarkerUndoBtn";
            var undoLbl = undoBtn.GetComponentInChildren<Text>();
            if (undoLbl != null) { undoLbl.fontSize = 10; undoLbl.resizeTextForBestFit = true; undoLbl.resizeTextMinSize = 8; undoLbl.resizeTextMaxSize = 10; }
            var clearMarkBtn = CreateButton(markerRow.transform, "CLEAR", new Color(0.36f, 0.18f, 0.20f), ClearMarkerAnnotations);
            clearMarkBtn.name = "MarkerClearBtn";
            var clrLbl = clearMarkBtn.GetComponentInChildren<Text>();
            if (clrLbl != null) { clrLbl.fontSize = 10; clrLbl.resizeTextForBestFit = true; clrLbl.resizeTextMinSize = 8; clrLbl.resizeTextMaxSize = 10; }
            RefreshMarkerColorHighlights();

            _previewMetaText = CreateText(leftCol.transform, "No screenshot captured yet.", 11, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.72f, 0.84f, 0.92f));
            SetRect(_previewMetaText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -300f), new Vector2(-10f, -278f));

            var actionRow = CreatePanel(leftCol.transform, "ShotActionRow", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -334f), new Vector2(-10f, -304f), Color.clear);
            var aHlg = actionRow.AddComponent<HorizontalLayoutGroup>();
            aHlg.spacing = 6f;
            aHlg.childControlWidth = true;
            aHlg.childControlHeight = true;
            aHlg.childForceExpandWidth = true;

            var retakeBtn = CreateButton(actionRow.transform, "RETAKE", new Color(0.16f, 0.36f, 0.50f), TriggerRetakeScreenshot);
            var retLbl = retakeBtn.GetComponentInChildren<Text>();
            if (retLbl != null) { retLbl.resizeTextForBestFit = true; retLbl.resizeTextMinSize = 9; retLbl.resizeTextMaxSize = 11; }

            _toggleShotBtn = CreateButton(actionRow.transform, "[X] ATTACH SHOT", new Color(0.14f, 0.44f, 0.34f), ToggleIncludeScreenshot);
            _toggleShotBtnLbl = _toggleShotBtn.GetComponentInChildren<Text>();
            if (_toggleShotBtnLbl != null) { _toggleShotBtnLbl.resizeTextForBestFit = true; _toggleShotBtnLbl.resizeTextMinSize = 9; _toggleShotBtnLbl.resizeTextMaxSize = 11; }

            _contextText = CreateText(leftCol.transform, "Auto-attaches build, room & recent logs.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.62f, 0.76f, 0.86f));
            SetRect(_contextText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(10f, 10f), new Vector2(-10f, -342f));

            // Right column: Category chips + Description + Status + Submit
            var rightCol = CreatePanel(_modalRoot.transform, "FormColumn", new Vector2(0.47f, 0f), new Vector2(1f, 1f), new Vector2(8f, 16f), new Vector2(-16f, -52f), new Color(0.05f, 0.09f, 0.15f, 0.95f));
            var catLbl = CreateText(rightCol.transform, "CATEGORY", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.68f, 0.86f, 0.98f));
            SetRect(catLbl.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -28f), new Vector2(-12f, -6f));

            var catRow = CreatePanel(rightCol.transform, "CategoryStrip", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -62f), new Vector2(-12f, -32f), Color.clear);
            var hlg = catRow.AddComponent<HorizontalLayoutGroup>();
            hlg.spacing = 6f;
            hlg.childControlWidth = true;
            hlg.childControlHeight = true;
            hlg.childForceExpandWidth = true;
            for (int i = 0; i < Categories.Length; i++)
            {
                string cid = Categories[i].id;
                var cb = CreateButton(catRow.transform, Categories[i].label, new Color(0.14f, 0.24f, 0.34f), () => SelectCategory(cid));
                cb.name = $"BugCat_{cid}";
                var lbl = cb.GetComponentInChildren<Text>();
                if (lbl != null)
                {
                    lbl.resizeTextForBestFit = true;
                    lbl.resizeTextMinSize = 9;
                    lbl.resizeTextMaxSize = 12;
                }
                _categoryImages.Add(cb.GetComponent<Image>());
            }
            RefreshCategoryHighlights();

            var descLbl = CreateText(rightCol.transform, "WHAT HAPPENED? (STEPS / EXPECTED BEHAVIOR)", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.68f, 0.86f, 0.98f));
            SetRect(descLbl.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(12f, -92f), new Vector2(-12f, -68f));

            _descriptionInput = CreateMultilineInput(
                rightCol.transform,
                "Describe the bug here (e.g., 'Market window only showed items #12..#9 and wouldn't scroll')...",
                new Vector2(0f, 0f),
                new Vector2(1f, 1f),
                new Vector2(12f, 102f),
                new Vector2(-12f, -96f));
            _descriptionInput.characterLimit = 3000;

            _statusText = CreateText(rightCol.transform, "Screenshot captured cleanly before opening this window.", 12, FontStyle.Normal, TextAnchor.MiddleLeft, new Color(0.75f, 0.90f, 1f));
            SetRect(_statusText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(12f, 56f), new Vector2(-12f, 96f));

            _submitBtn = CreateButton(rightCol.transform, "SUBMIT BUG REPORT", new Color(0.14f, 0.56f, 0.38f), HandleSubmitClicked);
            _submitBtn.name = "SubmitBugReportButton";
            SetRect(_submitBtn.GetComponent<RectTransform>(), new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(12f, 12f), new Vector2(-12f, 50f));
            _submitBtnLbl = _submitBtn.GetComponentInChildren<Text>();

            _modalRoot.SetActive(false);
        }

        public void BeginCaptureAndOpen(Func<BugReportContextSnapshot> contextProvider)
        {
            if (_isCapturing || _modalRoot == null) return;
            _contextProvider = contextProvider;
            _lastContext = contextProvider != null ? (contextProvider() ?? new BugReportContextSnapshot()) : new BugReportContextSnapshot();

            if (!Application.isPlaying)
            {
                // Headless / EditMode tests open synchronously with a synthetic valid drawable texture + JPEG stub
                if (_previewTexture != null) DestroyImmediate(_previewTexture);
                _previewTexture = new Texture2D(32, 32, TextureFormat.RGB24, mipChain: false);
                var blank = new Color32[32 * 32];
                for (int i = 0; i < blank.Length; i++) blank[i] = new Color32(20, 28, 38, 255);
                _previewTexture.SetPixels32(blank);
                _previewTexture.Apply(false, false);
                InitializeAnnotationBuffers(_previewTexture);
                _capturedJpegBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
                OpenAfterCapture(32, 32);
                return;
            }

            StartCoroutine(CaptureFrameThenOpenCoroutine());
        }

        private void TriggerRetakeScreenshot()
        {
            if (_isCapturing || _isSubmitting) return;
            BeginCaptureAndOpen(_contextProvider);
        }

        private IEnumerator CaptureFrameThenOpenCoroutine()
        {
            _isCapturing = true;
            if (_modalRoot != null)
                _modalRoot.SetActive(false);

            yield return new WaitForEndOfFrame();

            int width = 0;
            int height = 0;
            try
            {
                int sw = Screen.width;
                int sh = Screen.height;
                Texture2D raw = null;
                if (sw > 0 && sh > 0)
                {
                    // Capture the rendered frame directly via CoreModule Texture2D.ReadPixels
                    // at EndOfFrame so we do not depend on optional com.unity.modules.screencapture.
                    raw = new Texture2D(sw, sh, TextureFormat.RGB24, mipChain: false);
                    raw.ReadPixels(new Rect(0f, 0f, sw, sh), 0, 0, recalculateMipMaps: false);
                    raw.Apply(updateMipmaps: false, makeNoLongerReadable: false);
                }
                if (raw != null)
                {
                    Texture2D scaled = DownscaleIfNeeded(raw, MaxScreenshotWidthPx);
                    width = scaled.width;
                    height = scaled.height;
                    _capturedJpegBytes = ImageConversion.EncodeToJPG(scaled, 78);

                    if (_previewTexture != null)
                        Destroy(_previewTexture);
                    _previewTexture = scaled;
                    InitializeAnnotationBuffers(_previewTexture);
                    if (!ReferenceEquals(raw, scaled))
                        Destroy(raw);
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[TacSimBugReportModal] Screenshot capture failed: {ex.Message}");
                _capturedJpegBytes = null;
            }
            finally
            {
                _isCapturing = false;
            }

            OpenAfterCapture(width, height);
        }

        private void OpenAfterCapture(int width, int height)
        {
            if (_modalRoot == null) return;
            _modalRoot.SetActive(true);
            _modalRoot.transform.SetAsLastSibling();

            if (_previewImage != null)
                _previewImage.texture = _previewTexture;

            if (_previewMetaText != null)
            {
                if (_capturedJpegBytes != null && _capturedJpegBytes.Length > 0)
                {
                    int kb = Mathf.Max(1, Mathf.RoundToInt(_capturedJpegBytes.Length / 1024f));
                    _previewMetaText.text = width > 0
                        ? $"Captured {width}×{height} JPEG (~{kb} KB)"
                        : $"Captured JPEG (~{kb} KB)";
                }
                else
                {
                    _previewMetaText.text = "No screenshot captured (text-only report).";
                }
            }

            var build = TacSimBuildInfo.LoadCurrent();
            if (_contextText != null)
            {
                string ch = string.IsNullOrEmpty(_lastContext.Character) ? "—" : _lastContext.Character;
                string rm = string.IsNullOrEmpty(_lastContext.Room) ? "—" : _lastContext.Room;
                string st = string.IsNullOrEmpty(_lastContext.Stage) ? "—" : _lastContext.Stage;
                int logCnt = _lastContext.RecentLogs != null ? _lastContext.RecentLogs.Count : 0;
                _contextText.text =
                    $"<b>Auto-Attached Context:</b>\n" +
                    $"Pilot: {MushProtocol.EscapeUnityRichText(ch)}\n" +
                    $"Room: {MushProtocol.EscapeUnityRichText(rm)}\n" +
                    $"Stage: {MushProtocol.EscapeUnityRichText(st)}\n" +
                    $"Build: {MushProtocol.EscapeUnityRichText(build.ShortDisplayLabel)}\n" +
                    $"Recent Logs: {logCnt} lines";
            }

            SetStatus("Describe the issue and click SUBMIT BUG REPORT.", new Color(0.75f, 0.90f, 1f));
            if (_descriptionInput != null)
            {
                _descriptionInput.Select();
                _descriptionInput.ActivateInputField();
            }
        }

        public void SetOpen(bool open)
        {
            if (_modalRoot == null) return;
            _modalRoot.SetActive(open);
            if (open)
                _modalRoot.transform.SetAsLastSibling();
        }

        public void SelectCategory(string categoryId)
        {
            SelectedCategory = string.IsNullOrWhiteSpace(categoryId) ? "gameplay" : categoryId.Trim().ToLowerInvariant();
            RefreshCategoryHighlights();
        }

        public void ToggleIncludeScreenshot()
        {
            IncludeScreenshot = !IncludeScreenshot;
            if (_toggleShotBtnLbl != null)
                _toggleShotBtnLbl.text = IncludeScreenshot ? "[X] ATTACH SHOT" : "[ ] ATTACH SHOT";
            if (_toggleShotBtn != null)
            {
                var img = _toggleShotBtn.GetComponent<Image>();
                if (img != null)
                    img.color = IncludeScreenshot ? new Color(0.14f, 0.44f, 0.34f) : new Color(0.24f, 0.28f, 0.34f);
            }
        }

        public void SelectMarkerColor(int index)
        {
            _selectedMarkerColorIdx = Mathf.Clamp(index, 0, MarkerColors.Length - 1);
            RefreshMarkerColorHighlights();
        }

        private void RefreshMarkerColorHighlights()
        {
            for (int i = 0; i < MarkerColors.Length && i < _markerColorImages.Count; i++)
            {
                if (_markerColorImages[i] == null) continue;
                Color32 mc = MarkerColors[i].color;
                bool active = i == _selectedMarkerColorIdx;
                float mult = active ? 1.0f : 0.42f;
                _markerColorImages[i].color = new Color(mc.r / 255f * mult, mc.g / 255f * mult, mc.b / 255f * mult, active ? 1f : 0.85f);
            }
        }

        private void InitializeAnnotationBuffers(Texture2D tex)
        {
            _undoStack.Clear();
            _annotationsDirty = false;
            if (tex == null)
            {
                _cleanPixels = null;
                _workingPixels = null;
                return;
            }
            var raw = tex.GetPixels32();
            _cleanPixels = new Color32[raw.Length];
            _workingPixels = new Color32[raw.Length];
            Array.Copy(raw, _cleanPixels, raw.Length);
            Array.Copy(raw, _workingPixels, raw.Length);
        }

        internal void BeginMarkerStroke()
        {
            if (_workingPixels == null || _workingPixels.Length == 0) return;
            var snapshot = new Color32[_workingPixels.Length];
            Array.Copy(_workingPixels, snapshot, _workingPixels.Length);
            if (_undoStack.Count >= 12)
                _undoStack.RemoveAt(0);
            _undoStack.Add(snapshot);
        }

        public void DrawMarkerStrokeNormalized(Vector2 fromUv, Vector2 toUv, bool applyAndEncode = true)
        {
            if (_previewTexture == null || _workingPixels == null || _workingPixels.Length == 0) return;
            int w = _previewTexture.width;
            int h = _previewTexture.height;
            if (w <= 0 || h <= 0 || _workingPixels.Length < w * h) return;

            if (applyAndEncode)
                BeginMarkerStroke();

            float x0 = Mathf.Clamp01(fromUv.x) * (w - 1);
            float y0 = Mathf.Clamp01(fromUv.y) * (h - 1);
            float x1 = Mathf.Clamp01(toUv.x) * (w - 1);
            float y1 = Mathf.Clamp01(toUv.y) * (h - 1);

            Color32 col = MarkerColors[Mathf.Clamp(_selectedMarkerColorIdx, 0, MarkerColors.Length - 1)].color;
            int radius = Mathf.Clamp(Mathf.RoundToInt(w * 0.0055f), 2, 7);
            int r2 = radius * radius;

            float dist = Mathf.Sqrt((x1 - x0) * (x1 - x0) + (y1 - y0) * (y1 - y0));
            int steps = Mathf.Max(1, Mathf.CeilToInt(dist / Mathf.Max(1f, radius * 0.45f)));
            for (int s = 0; s <= steps; s++)
            {
                float t = steps > 0 ? (s / (float)steps) : 0f;
                int cx = Mathf.RoundToInt(Mathf.Lerp(x0, x1, t));
                int cy = Mathf.RoundToInt(Mathf.Lerp(y0, y1, t));
                int minY = Mathf.Max(0, cy - radius);
                int maxY = Mathf.Min(h - 1, cy + radius);
                int minX = Mathf.Max(0, cx - radius);
                int maxX = Mathf.Min(w - 1, cx + radius);
                for (int py = minY; py <= maxY; py++)
                {
                    int dy = py - cy;
                    int row = py * w;
                    for (int px = minX; px <= maxX; px++)
                    {
                        int dx = px - cx;
                        if (dx * dx + dy * dy <= r2)
                            _workingPixels[row + px] = col;
                    }
                }
            }
            _annotationsDirty = true;

            if (applyAndEncode)
            {
                ApplyPreviewPixelsOnly();
                FinishMarkerStroke();
            }
        }

        internal void ApplyPreviewPixelsOnly()
        {
            if (_previewTexture == null || _workingPixels == null) return;
            _previewTexture.SetPixels32(_workingPixels);
            _previewTexture.Apply(updateMipmaps: false, makeNoLongerReadable: false);
        }

        internal void FinishMarkerStroke()
        {
            ReencodeAnnotatedPreview();
        }

        public void UndoLastMarkerStroke()
        {
            if (_undoStack.Count == 0 || _workingPixels == null) return;
            var prev = _undoStack[_undoStack.Count - 1];
            _undoStack.RemoveAt(_undoStack.Count - 1);
            if (prev.Length == _workingPixels.Length)
                Array.Copy(prev, _workingPixels, prev.Length);
            _annotationsDirty = true;
            ApplyPreviewPixelsOnly();
            ReencodeAnnotatedPreview();
        }

        public void ClearMarkerAnnotations()
        {
            if (_cleanPixels == null || _workingPixels == null) return;
            _undoStack.Clear();
            Array.Copy(_cleanPixels, _workingPixels, _cleanPixels.Length);
            _annotationsDirty = true;
            ApplyPreviewPixelsOnly();
            ReencodeAnnotatedPreview();
        }

        private void ReencodeAnnotatedPreview()
        {
            if (_previewTexture == null) return;
            try
            {
                _capturedJpegBytes = ImageConversion.EncodeToJPG(_previewTexture, 80);
                _annotationsDirty = false;
                if (_previewMetaText != null && _capturedJpegBytes != null && _capturedJpegBytes.Length > 0)
                {
                    int kb = Mathf.Max(1, Mathf.RoundToInt(_capturedJpegBytes.Length / 1024f));
                    string markNote = _undoStack.Count > 0 ? $" · {_undoStack.Count} mark(s)" : string.Empty;
                    _previewMetaText.text = $"Captured {_previewTexture.width}×{_previewTexture.height} JPEG (~{kb} KB){markNote}";
                }
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[TacSimBugReportModal] Re-encoding annotated screenshot failed: {ex.Message}");
            }
        }

        public MushAuthClient.BugReportPayload BuildCurrentPayload()
        {
            if (_annotationsDirty && _previewTexture != null)
                ReencodeAnnotatedPreview();

            var build = TacSimBuildInfo.LoadCurrent();
            return new MushAuthClient.BugReportPayload
            {
                Description = _descriptionInput != null ? _descriptionInput.text.Trim() : string.Empty,
                Category = SelectedCategory,
                Character = _lastContext?.Character ?? string.Empty,
                Room = _lastContext?.Room ?? string.Empty,
                Stage = _lastContext?.Stage ?? string.Empty,
                ClientVersion = build.AppVersion,
                ClientCommit = build.Commit,
                Platform = build.Target,
                RecentLogs = _lastContext?.RecentLogs != null ? new List<string>(_lastContext.RecentLogs) : new List<string>(),
                ScreenshotJpegBytes = IncludeScreenshot ? _capturedJpegBytes : null
            };
        }

        public void HandleSubmitClicked()
        {
            if (_isSubmitting) return;
            var payload = BuildCurrentPayload();
            if (string.IsNullOrWhiteSpace(payload.Description))
            {
                SetStatus("Please type a brief description before submitting.", new Color(1f, 0.72f, 0.36f));
                return;
            }
            if (OnSubmitRequested == null)
            {
                SetStatus("Bug reporter is not connected to a server session.", new Color(1f, 0.48f, 0.44f));
                return;
            }

            _isSubmitting = true;
            if (_submitBtn != null) _submitBtn.interactable = false;
            if (_submitBtnLbl != null) _submitBtnLbl.text = "SUBMITTING...";
            SetStatus("Uploading report and screenshot to server queue...", new Color(0.68f, 0.90f, 1f));

            OnSubmitRequested.Invoke(payload, (ok, message) =>
            {
                _isSubmitting = false;
                if (_submitBtn != null) _submitBtn.interactable = true;
                if (_submitBtnLbl != null) _submitBtnLbl.text = "SUBMIT BUG REPORT";
                if (ok)
                {
                    if (_descriptionInput != null)
                        _descriptionInput.SetTextWithoutNotify(string.Empty);
                    string confirmMsg = string.IsNullOrEmpty(message) ? "Bug report submitted! Thank you." : message;
                    SetStatus(confirmMsg, new Color(0.45f, 0.98f, 0.68f));
                    OnReportSubmitted?.Invoke(confirmMsg);
                    // Close the modal automatically once submission succeeds so the pilot returns straight to gameplay
                    SetOpen(false);
                }
                else
                {
                    SetStatus(string.IsNullOrEmpty(message) ? "Failed to submit bug report." : message, new Color(1f, 0.48f, 0.44f));
                }
            });
        }

        private void SetStatus(string msg, Color col)
        {
            if (_statusText == null) return;
            _statusText.text = msg ?? string.Empty;
            _statusText.color = col;
        }

        private void RefreshCategoryHighlights()
        {
            for (int i = 0; i < Categories.Length && i < _categoryImages.Count; i++)
            {
                if (_categoryImages[i] == null) continue;
                bool active = string.Equals(Categories[i].id, SelectedCategory, StringComparison.OrdinalIgnoreCase);
                _categoryImages[i].color = active
                    ? new Color(0.76f, 0.38f, 0.18f, 1f)
                    : new Color(0.13f, 0.22f, 0.32f, 0.94f);
            }
        }

        public static Texture2D DownscaleIfNeeded(Texture2D src, int maxWidth)
        {
            if (src == null || src.width <= maxWidth || maxWidth <= 0)
                return src;

            float scale = maxWidth / (float)src.width;
            int dstW = Mathf.Max(1, maxWidth);
            int dstH = Mathf.Max(1, Mathf.RoundToInt(src.height * scale));
            var dst = new Texture2D(dstW, dstH, TextureFormat.RGB24, mipChain: false);
            var pixels = new Color32[dstW * dstH];
            for (int y = 0; y < dstH; y++)
            {
                float v = (y + 0.5f) / dstH;
                int row = y * dstW;
                for (int x = 0; x < dstW; x++)
                {
                    float u = (x + 0.5f) / dstW;
                    pixels[row + x] = src.GetPixelBilinear(u, v);
                }
            }
            dst.SetPixels32(pixels);
            dst.Apply(updateMipmaps: false, makeNoLongerReadable: false);
            return dst;
        }

        private void OnDestroy()
        {
            if (_previewTexture != null)
            {
                if (Application.isPlaying) Destroy(_previewTexture);
                else DestroyImmediate(_previewTexture);
                _previewTexture = null;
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
            var txt = go.GetComponent<Text>();
            txt.font = _font;
            txt.text = content;
            txt.fontSize = size;
            txt.fontStyle = style;
            txt.alignment = align;
            txt.color = color;
            txt.supportRichText = true;
            txt.raycastTarget = false;
            return txt;
        }

        private Button CreateButton(Transform parent, string label, Color bg, Action onClick)
        {
            var go = new GameObject("Btn_" + label, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            var img = go.GetComponent<Image>();
            var btn = go.GetComponent<Button>();
            TacSimUiTheme.ApplyButtonChrome(img, btn, bg, tintViaColorBlock: false);
            btn.onClick.AddListener(() => onClick?.Invoke());
            var txt = CreateText(go.transform, label, 12, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(6f, 2f), new Vector2(-6f, -2f));
            return btn;
        }

        private InputField CreateMultilineInput(Transform parent, string placeholder, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        {
            var go = new GameObject("BugDescriptionInput", typeof(RectTransform), typeof(Image), typeof(InputField));
            go.transform.SetParent(parent, false);
            SetRect(go.GetComponent<RectTransform>(), aMin, aMax, oMin, oMax);
            TacSimUiTheme.ApplyInputChrome(go.GetComponent<Image>(), new Color(0.02f, 0.05f, 0.09f, 0.98f));

            var ph = CreateText(go.transform, placeholder, 13, FontStyle.Italic, TextAnchor.UpperLeft, new Color(0.50f, 0.62f, 0.72f));
            SetRect(ph.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 10f), new Vector2(-10f, -10f));

            var txt = CreateText(go.transform, string.Empty, 13, FontStyle.Normal, TextAnchor.UpperLeft, Color.white);
            txt.supportRichText = false;
            SetRect(txt.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 10f), new Vector2(-10f, -10f));

            var input = go.GetComponent<InputField>();
            input.targetGraphic = go.GetComponent<Image>();
            input.textComponent = txt;
            input.placeholder = ph;
            input.lineType = InputField.LineType.MultiLineNewline;
            input.caretColor = new Color(0.45f, 0.92f, 1f);
            input.customCaretColor = true;
            return input;
        }

        private static void SetRect(RectTransform rt, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax)
        {
            rt.anchorMin = aMin;
            rt.anchorMax = aMax;
            rt.offsetMin = oMin;
            rt.offsetMax = oMax;
        }
    }
}
