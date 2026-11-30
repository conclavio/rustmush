using System;
using System.Collections;
using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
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

        public event Action<MushAuthClient.BugReportPayload, Action<bool, string>> OnSubmitRequested;

        private static readonly (string id, string label)[] Categories =
        {
            ("gameplay", "GAMEPLAY"),
            ("ui", "UI / HUD"),
            ("3d", "3D / WORLD"),
            ("network", "NETWORK"),
            ("other", "OTHER")
        };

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

        private Texture2D _previewTexture;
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
                new Vector2(-430f, -275f),
                new Vector2(430f, 275f),
                new Color(0.03f, 0.06f, 0.11f, 0.99f));

            CreatePanel(_modalRoot.transform, "TopAccent", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(0f, -3f), Vector2.zero, new Color(0.95f, 0.44f, 0.28f, 0.95f));

            var hdr = CreateText(_modalRoot.transform, "REPORT A BUG — CAPTURED SCREENSHOT & LOGS [F12]", 17, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(1f, 0.72f, 0.56f));
            SetRect(hdr.rectTransform, new Vector2(0f, 1f), new Vector2(0.80f, 1f), new Vector2(18f, -42f), new Vector2(0f, -8f));

            var closeBtn = CreateButton(_modalRoot.transform, "CLOSE [ESC]", new Color(0.45f, 0.16f, 0.18f), () => SetOpen(false));
            SetRect(closeBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-118f, -40f), new Vector2(-14f, -10f));

            // Left column: Screenshot preview + Retake / Include toggle
            var leftCol = CreatePanel(_modalRoot.transform, "ScreenshotColumn", new Vector2(0f, 0f), new Vector2(0.42f, 1f), new Vector2(16f, 16f), new Vector2(-8f, -52f), new Color(0.05f, 0.09f, 0.15f, 0.95f));
            var shotHdr = CreateText(leftCol.transform, "ATTACHED SCREENSHOT", 12, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.68f, 0.86f, 0.98f));
            SetRect(shotHdr.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -28f), new Vector2(-10f, -6f));

            var frameGo = CreatePanel(leftCol.transform, "PreviewFrame", new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -236f), new Vector2(-10f, -32f), new Color(0.02f, 0.04f, 0.07f, 1f));
            var rawGo = new GameObject("ScreenshotPreview", typeof(RectTransform), typeof(RawImage));
            rawGo.transform.SetParent(frameGo.transform, false);
            _previewImage = rawGo.GetComponent<RawImage>();
            _previewImage.color = Color.white;
            SetRect(_previewImage.rectTransform, Vector2.zero, Vector2.one, new Vector2(3f, 3f), new Vector2(-3f, -3f));

            _previewMetaText = CreateText(leftCol.transform, "No screenshot captured yet.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.72f, 0.84f, 0.92f));
            SetRect(_previewMetaText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -278f), new Vector2(-10f, -242f));

            var retakeBtn = CreateButton(leftCol.transform, "RETAKE SCREENSHOT", new Color(0.16f, 0.36f, 0.50f), TriggerRetakeScreenshot);
            SetRect(retakeBtn.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -318f), new Vector2(-10f, -284f));

            _toggleShotBtn = CreateButton(leftCol.transform, "[X] INCLUDE SCREENSHOT", new Color(0.14f, 0.44f, 0.34f), ToggleIncludeScreenshot);
            SetRect(_toggleShotBtn.GetComponent<RectTransform>(), new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(10f, -358f), new Vector2(-10f, -324f));
            _toggleShotBtnLbl = _toggleShotBtn.GetComponentInChildren<Text>();

            _contextText = CreateText(leftCol.transform, "Auto-attaches build, room & recent logs.", 11, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.62f, 0.76f, 0.86f));
            SetRect(_contextText.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 1f), new Vector2(10f, 10f), new Vector2(-10f, -366f));

            // Right column: Category chips + Description + Status + Submit
            var rightCol = CreatePanel(_modalRoot.transform, "FormColumn", new Vector2(0.42f, 0f), new Vector2(1f, 1f), new Vector2(8f, 16f), new Vector2(-16f, -52f), new Color(0.05f, 0.09f, 0.15f, 0.95f));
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
                // Headless / EditMode tests open synchronously with a synthetic valid JPEG stub
                _capturedJpegBytes = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
                OpenAfterCapture(16, 16);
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
                _toggleShotBtnLbl.text = IncludeScreenshot ? "[X] INCLUDE SCREENSHOT" : "[ ] INCLUDE SCREENSHOT";
            if (_toggleShotBtn != null)
            {
                var img = _toggleShotBtn.GetComponent<Image>();
                if (img != null)
                    img.color = IncludeScreenshot ? new Color(0.14f, 0.44f, 0.34f) : new Color(0.24f, 0.28f, 0.34f);
            }
        }

        public MushAuthClient.BugReportPayload BuildCurrentPayload()
        {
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
                    SetStatus(string.IsNullOrEmpty(message) ? "Bug report submitted! Thank you." : message, new Color(0.45f, 0.98f, 0.68f));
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
