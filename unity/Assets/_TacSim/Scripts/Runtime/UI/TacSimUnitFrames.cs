using System;
using TacSim.Net;
using TacSim.Space;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// WoW / EverQuest-style top-left Player/Ship Unit Frame and Target Frame.
    /// Automatically adapts resource bars and target actions across all 5 TacSim stages
    /// (Station Walk, Ship Interior, Orbital Space, Planetary Surface, OOC Arena).
    /// </summary>
    public sealed class TacSimUnitFrames : MonoBehaviour
    {
        public bool IsTargetVisible => _targetRoot != null && _targetRoot.activeSelf;
        public bool IsFrameRootVisible => _root != null && _root.activeSelf;
        public string PlayerCrestText => _playerCrestText != null ? _playerCrestText.text : string.Empty;
        public string PlayerTitleText => _playerTitle != null ? _playerTitle.text : string.Empty;
        public string PlayerSubtitleText => _playerSubtitle != null ? _playerSubtitle.text : string.Empty;
        public string PlayerBar1Text => _bar1Text != null ? _bar1Text.text : string.Empty;
        public string PlayerBar2Text => _bar2Text != null ? _bar2Text.text : string.Empty;
        public string PlayerFooterText => _playerFooter != null ? _playerFooter.text : string.Empty;
        public string TargetCrestText => _targetCrestText != null ? _targetCrestText.text : string.Empty;
        public string TargetTitleText => _targetTitle != null ? _targetTitle.text : string.Empty;
        public string TargetSubtitleText => _targetSubtitle != null ? _targetSubtitle.text : string.Empty;
        public string TargetBarText => _targetBarText != null ? _targetBarText.text : string.Empty;
        public string TargetAction1Label => (_targetAct1Btn != null && _targetAct1Btn.gameObject.activeSelf && _targetAct1Label != null) ? _targetAct1Label.text : string.Empty;
        public string TargetAction2Label => (_targetAct2Btn != null && _targetAct2Btn.gameObject.activeSelf && _targetAct2Label != null) ? _targetAct2Label.text : string.Empty;
        public string TargetAction3Label => (_targetAct3Btn != null && _targetAct3Btn.gameObject.activeSelf && _targetAct3Label != null) ? _targetAct3Label.text : string.Empty;
        public bool TargetAction1Interactable => _targetAct1Btn != null && _targetAct1Btn.gameObject.activeSelf && _targetAct1Btn.interactable;
        public bool TargetAction2Interactable => _targetAct2Btn != null && _targetAct2Btn.gameObject.activeSelf && _targetAct2Btn.interactable;
        public bool TargetAction3Interactable => _targetAct3Btn != null && _targetAct3Btn.gameObject.activeSelf && _targetAct3Btn.interactable;

        public void TriggerTargetAction(int index)
        {
            if (index == 0 && (_targetAct1Btn == null || _targetAct1Btn.interactable)) _targetAct1Callback?.Invoke();
            else if (index == 1 && (_targetAct2Btn == null || _targetAct2Btn.interactable)) _targetAct2Callback?.Invoke();
            else if (index == 2 && (_targetAct3Btn == null || _targetAct3Btn.interactable)) _targetAct3Callback?.Invoke();
        }

        public void SetHiddenByHudPreset(bool hidden)
        {
            if (_root != null && _root.activeSelf == hidden)
                _root.SetActive(!hidden);
        }

        /// <summary>The frame of the player alone. It is written all the same while it is off.</summary>
        internal void ShowPlayer(bool shown)
        {
            if (_playerRoot != null && _playerRoot.activeSelf != shown)
                _playerRoot.SetActive(shown);
        }

        private Font _font;
        private GameObject _root;

        // Player / Ship Unit Frame
        private GameObject _playerRoot;
        private Image _playerCrestBg;
        private Text _playerCrestText;
        private Text _playerTitle;
        private Text _playerSubtitle;
        private Image _bar1Fill;
        private Text _bar1Text;
        private Image _bar2Fill;
        private Text _bar2Text;
        private Text _playerFooter;

        // Target Frame
        private GameObject _targetRoot;
        private Image _targetCrestBg;
        private Text _targetCrestText;
        private Text _targetTitle;
        private Text _targetSubtitle;
        private Image _targetBarFill;
        private Text _targetBarText;
        private Button _targetAct1Btn;
        private Text _targetAct1Label;
        private Action _targetAct1Callback;
        private Button _targetAct2Btn;
        private Text _targetAct2Label;
        private Action _targetAct2Callback;
        private Button _targetAct3Btn;
        private Text _targetAct3Label;
        private Action _targetAct3Callback;

        public void BuildFrames(Transform hudRoot, Font sharedFont)
        {
            _font = sharedFont != null ? sharedFont : TacSimFonts.Base;
            if (_root != null)
            {
                if (Application.isPlaying) Destroy(_root);
                else DestroyImmediate(_root);
                _root = null;
            }

            _root = CreatePanel(hudRoot, "MmorpgUnitFrames", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(16f, -158f), new Vector2(562f, -72f), Color.clear);

            // 1. Player / Hull Unit Frame (286 x 86)
            var pCard = CreatePanel(_root.transform, "PlayerUnitFrame", new Vector2(0f, 0f), new Vector2(0f, 1f), Vector2.zero, new Vector2(286f, 0f), new Color(0.03f, 0.06f, 0.11f, 0.90f));
            _playerRoot = pCard;

            var pCrest = CreatePanel(pCard.transform, "StageCrest", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(6f, -34f), new Vector2(52f, -6f), new Color(0.14f, 0.42f, 0.56f, 0.96f));
            _playerCrestBg = pCrest.GetComponent<Image>();
            _playerCrestText = CreateText(pCrest.transform, "STN", 11, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(_playerCrestText.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            _playerTitle = CreateText(pCard.transform, "PILOT", 13, FontStyle.Bold, TextAnchor.UpperLeft, new Color(0.90f, 0.96f, 1f));
            _playerTitle.resizeTextForBestFit = true;
            _playerTitle.resizeTextMinSize = 10;
            _playerTitle.resizeTextMaxSize = 13;
            SetRect(_playerTitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(58f, -22f), new Vector2(-8f, -4f));

            _playerSubtitle = CreateText(pCard.transform, "Ceres Freeport", 10, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.62f, 0.80f, 0.92f));
            _playerSubtitle.resizeTextForBestFit = true;
            _playerSubtitle.resizeTextMinSize = 9;
            _playerSubtitle.resizeTextMaxSize = 11;
            SetRect(_playerSubtitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(58f, -36f), new Vector2(-8f, -21f));

            BuildResourceBar(pCard.transform, "Bar1", -52f, -38f, new Color(0.18f, 0.66f, 0.88f, 0.95f), out _bar1Fill, out _bar1Text);
            BuildResourceBar(pCard.transform, "Bar2", -68f, -54f, new Color(0.86f, 0.54f, 0.16f, 0.95f), out _bar2Fill, out _bar2Text);

            _playerFooter = CreateText(pCard.transform, "CREDITS: —", 10, FontStyle.Bold, TextAnchor.MiddleLeft, new Color(0.45f, 0.96f, 0.72f));
            _playerFooter.resizeTextForBestFit = true;
            _playerFooter.resizeTextMinSize = 9;
            _playerFooter.resizeTextMaxSize = 11;
            SetRect(_playerFooter.rectTransform, new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(8f, 2f), new Vector2(-8f, 17f));

            // 2. Target Unit Frame (252 x 86, docked cleanly to the right of Player Frame)
            _targetRoot = CreatePanel(_root.transform, "TargetUnitFrame", new Vector2(0f, 0f), new Vector2(0f, 1f), new Vector2(294f, 0f), new Vector2(546f, 0f), new Color(0.05f, 0.06f, 0.10f, 0.92f));

            var tCrest = CreatePanel(_targetRoot.transform, "TargetCrest", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(6f, -34f), new Vector2(56f, -6f), new Color(0.54f, 0.24f, 0.16f, 0.96f));
            _targetCrestBg = tCrest.GetComponent<Image>();
            _targetCrestText = CreateText(tCrest.transform, "TGT", 11, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(_targetCrestText.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            _targetTitle = CreateText(_targetRoot.transform, "NO TARGET", 13, FontStyle.Bold, TextAnchor.UpperLeft, new Color(1f, 0.92f, 0.78f));
            _targetTitle.resizeTextForBestFit = true;
            _targetTitle.resizeTextMinSize = 9;
            _targetTitle.resizeTextMaxSize = 13;
            SetRect(_targetTitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(62f, -22f), new Vector2(-8f, -4f));

            _targetSubtitle = CreateText(_targetRoot.transform, "", 10, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.76f, 0.86f, 0.94f));
            _targetSubtitle.resizeTextForBestFit = true;
            _targetSubtitle.resizeTextMinSize = 7;
            _targetSubtitle.resizeTextMaxSize = 10;
            SetRect(_targetSubtitle.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(62f, -36f), new Vector2(-8f, -21f));

            BuildResourceBar(_targetRoot.transform, "TargetBar", -54f, -39f, new Color(0.84f, 0.34f, 0.26f, 0.95f), out _targetBarFill, out _targetBarText);

            _targetAct1Btn = CreateActionPill(_targetRoot.transform, "TgtAct1", new Vector2(0f, 0f), new Vector2(0.5f, 0f), new Vector2(6f, 4f), new Vector2(-3f, 26f), new Color(0.14f, 0.44f, 0.56f), out _targetAct1Label, () => _targetAct1Callback?.Invoke());
            _targetAct2Btn = CreateActionPill(_targetRoot.transform, "TgtAct2", new Vector2(0.5f, 0f), new Vector2(1f, 0f), new Vector2(3f, 4f), new Vector2(-6f, 26f), new Color(0.46f, 0.22f, 0.18f), out _targetAct2Label, () => _targetAct2Callback?.Invoke());
            _targetAct3Btn = CreateActionPill(_targetRoot.transform, "TgtAct3", new Vector2(0.66f, 0f), new Vector2(1f, 0f), new Vector2(2f, 4f), new Vector2(-6f, 26f), new Color(0.22f, 0.38f, 0.48f), out _targetAct3Label, () => _targetAct3Callback?.Invoke());
            _targetAct3Btn.gameObject.SetActive(false);

            _targetRoot.SetActive(false);
        }

        public void ResetSessionState()
        {
            ClearTarget();
        }

        public void UpdatePlayerFrame(
            string crestTag,
            Color crestColor,
            string title,
            string subtitle,
            float bar1Frac,
            string bar1Label,
            Color bar1Color,
            float bar2Frac,
            string bar2Label,
            Color bar2Color,
            string footerText)
        {
            if (_playerCrestText != null) _playerCrestText.text = crestTag ?? "STN";
            if (_playerCrestBg != null) _playerCrestBg.color = crestColor;
            if (_playerTitle != null) _playerTitle.text = title ?? string.Empty;
            if (_playerSubtitle != null) _playerSubtitle.text = subtitle ?? string.Empty;
            SetBar(_bar1Fill, _bar1Text, bar1Frac, bar1Label, bar1Color);
            SetBar(_bar2Fill, _bar2Text, bar2Frac, bar2Label, bar2Color);
            if (_playerFooter != null) _playerFooter.text = footerText ?? string.Empty;
        }

        public void SetTarget(
            string crestTag,
            Color crestColor,
            string title,
            string subtitle,
            float barFrac,
            string barLabel,
            Color barColor,
            string action1Label = null,
            Action action1 = null,
            string action2Label = null,
            Action action2 = null,
            string action3Label = null,
            Action action3 = null,
            bool action1Interactable = true,
            bool action2Interactable = true,
            bool action3Interactable = true)
        {
            if (_targetRoot == null) return;
            _targetRoot.SetActive(true);
            if (_targetCrestText != null) _targetCrestText.text = crestTag ?? "TGT";
            if (_targetCrestBg != null) _targetCrestBg.color = crestColor;
            if (_targetTitle != null) _targetTitle.text = title ?? string.Empty;
            if (_targetSubtitle != null) _targetSubtitle.text = subtitle ?? string.Empty;
            SetBar(_targetBarFill, _targetBarText, barFrac, barLabel, barColor);

            bool show1 = !string.IsNullOrEmpty(action1Label) && action1 != null;
            bool show2 = !string.IsNullOrEmpty(action2Label) && action2 != null;
            bool show3 = !string.IsNullOrEmpty(action3Label) && action3 != null;
            int visCount = (show1 ? 1 : 0) + (show2 ? 1 : 0) + (show3 ? 1 : 0);

            _targetAct1Callback = action1;
            _targetAct2Callback = action2;
            _targetAct3Callback = action3;

            ConfigureTargetActionPill(_targetAct1Btn, _targetAct1Label, show1, action1Label, 0, visCount, action1Interactable);
            ConfigureTargetActionPill(_targetAct2Btn, _targetAct2Label, show2, action2Label, show1 ? 1 : 0, visCount, action2Interactable);
            ConfigureTargetActionPill(_targetAct3Btn, _targetAct3Label, show3, action3Label, (show1 ? 1 : 0) + (show2 ? 1 : 0), visCount, action3Interactable);
        }

        /// <summary>
        /// Draws the actions of the card from the rows of their orders (Q-53-1), in the order of the actions. `also` is
        /// false when the order would change nothing.
        /// </summary>
        public void ShowTargetOrders(SpaceFlightController space, params (PortGateButton gate, bool also)[] orders)
        {
            var buttons = new[] { _targetAct1Btn, _targetAct2Btn, _targetAct3Btn };
            for (int i = 0; i < orders.Length; i++)
                TacSimOrderButton.Show(buttons[i], space, orders[i].gate, orders[i].also, keepPlace: true);
        }

        private static void ConfigureTargetActionPill(Button btn, Text lbl, bool visible, string text, int slotIdx, int totalVisible, bool interactable)
        {
            if (btn == null) return;
            TacSimOrderButton.Clear(btn);
            btn.gameObject.SetActive(visible);
            btn.interactable = visible && interactable;
            if (!visible) return;
            if (lbl != null) lbl.text = text;
            float span = 1f / Mathf.Max(1, totalVisible);
            float aMinX = slotIdx * span;
            float aMaxX = (slotIdx + 1) * span;
            float padL = slotIdx == 0 ? 6f : 2f;
            float padR = slotIdx == totalVisible - 1 ? -6f : -2f;
            SetRect(btn.GetComponent<RectTransform>(), new Vector2(aMinX, 0f), new Vector2(aMaxX, 0f), new Vector2(padL, 4f), new Vector2(padR, 26f));
        }

        public void ClearTarget()
        {
            _targetAct1Callback = null;
            _targetAct2Callback = null;
            _targetAct3Callback = null;
            if (_targetRoot != null && _targetRoot.activeSelf)
                _targetRoot.SetActive(false);
        }

        private static void SetBar(Image fill, Text label, float frac, string text, Color col)
        {
            if (fill != null)
            {
                float c = Mathf.Clamp01(frac);
                fill.rectTransform.anchorMax = new Vector2(c, 1f);
                fill.color = col;
            }
            if (label != null)
                label.text = text ?? string.Empty;
        }

        private void BuildResourceBar(Transform parent, string name, float yMin, float yMax, Color fillCol, out Image fillImg, out Text barText)
        {
            var track = CreatePanel(parent, name, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(8f, yMin), new Vector2(-8f, yMax), new Color(0.08f, 0.12f, 0.18f, 0.96f));
            var fillGo = CreatePanel(track.transform, "Fill", Vector2.zero, new Vector2(0.5f, 1f), Vector2.zero, Vector2.zero, fillCol);
            fillImg = fillGo.GetComponent<Image>();
            barText = CreateText(track.transform, "", 10, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(barText.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 0f), new Vector2(-4f, 0f));
        }

        private Button CreateActionPill(Transform parent, string name, Vector2 aMin, Vector2 aMax, Vector2 oMin, Vector2 oMax, Color bg, out Text labelOut, Action onClick)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(parent, false);
            SetRect(go.GetComponent<RectTransform>(), aMin, aMax, oMin, oMax);
            var img = go.GetComponent<Image>();
            var btn = go.GetComponent<Button>();
            TacSimUiTheme.ApplyButtonChrome(img, btn, bg, tintViaColorBlock: true);
            btn.onClick.AddListener(() => onClick?.Invoke());

            labelOut = CreateText(go.transform, "", 10, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            SetRect(labelOut.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 0f), new Vector2(-4f, 0f));
            return btn;
        }

        private GameObject CreatePanel(Transform parent, string name, Vector2 anchorMin, Vector2 anchorMax, Vector2 offsetMin, Vector2 offsetMax, Color bg)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            go.transform.SetParent(parent, false);
            SetRect(go.GetComponent<RectTransform>(), anchorMin, anchorMax, offsetMin, offsetMax);
            var img = go.GetComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(img, bg);
            return go;
        }

        private Text CreateText(Transform parent, string content, int size, FontStyle style, TextAnchor align, Color color)
        {
            var t = TacSimFonts.CreateText(parent, "Text", _font, content, size, style, align, color);
            t.supportRichText = false;
            t.raycastTarget = false;
            return t;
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
