using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What comes by itself: an update of the client, and the chip that brings a hidden HUD back.</summary>
    public sealed partial class TacSimHudController
    {
        private GameObject _loginUpdateBanner;
        private Text _loginUpdateText;
        private Button _loginUpdateNowBtn;
        private Button _topUpdateBtn;
        private Text _topUpdateBtnLabel;
        private GameObject _hudUpdateProgressBanner;
        private Text _hudUpdateProgressText;
        private GameObject _cinematicRestoreChip;

        private void BuildNotices()
        {
            var topBar = _topStripPanel;
            _topUpdateBtn = CreateButton(topBar.transform, "UPDATE!", new Color(0.14f, 0.56f, 0.36f), () => OnClientUpdateInstallRequested?.Invoke());
            _topUpdateBtn.name = "TopUpdateAvailableButton";
            SetRect(_topUpdateBtn.GetComponent<RectTransform>(), new Vector2(1f, 0f), new Vector2(1f, 1f), new Vector2(-78f, 5f), new Vector2(-6f, -5f));
            ConfigureTopStripButtonLabel(_topUpdateBtn);
            _topUpdateBtnLabel = _topUpdateBtn.GetComponentInChildren<Text>();
            _topUpdateBtn.gameObject.SetActive(false);

            // Between the frame of the target and the line with the figures of the ship.
            _hudUpdateProgressBanner = CreatePanel(_hudRoot.transform, "HudUpdateProgressBanner", new Vector2(0f, 1f), new Vector2(0f, 1f), new Vector2(572f, -106f), new Vector2(972f, -74f), new Color(0.06f, 0.24f, 0.18f, 0.96f));
            _hudUpdateProgressText = CreateText(_hudUpdateProgressBanner.transform, string.Empty, 13, FontStyle.Bold, TextAnchor.MiddleCenter, new Color(0.75f, 1f, 0.86f));
            SetRect(_hudUpdateProgressText.rectTransform, Vector2.zero, Vector2.one, new Vector2(10f, 0f), new Vector2(-10f, 0f));
            _hudUpdateProgressBanner.SetActive(false);
        }

        private void BuildRestoreChip(Transform canvas)
        {
            var restoreBtn = CreateButton(canvas, "[F9] RESTORE HUD", new Color(0.08f, 0.16f, 0.24f, 0.78f), () => DisplayOptions?.ToggleCinematicHudMode());
            restoreBtn.name = "CinematicRestoreChip";
            SetRect(restoreBtn.GetComponent<RectTransform>(), new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(-156f, -38f), new Vector2(-14f, -10f));
            _cinematicRestoreChip = restoreBtn.gameObject;
            _cinematicRestoreChip.SetActive(false);
        }

        partial void HideNotices(bool h)
        {
            if (_cinematicRestoreChip != null)
                _cinematicRestoreChip.SetActive(h && !IsLoginOverlayVisible);
        }

        public void ShowClientUpdateAvailable(ClientUpdateCheckResult result)
        {
            if (result == null || !result.HasUpdateAvailable)
                return;
            string summary = result.FormatSummary();
            if (_loginUpdateText != null)
                _loginUpdateText.text = summary;
            if (_loginUpdateBanner != null)
                _loginUpdateBanner.SetActive(true);
            if (_topUpdateBtn != null)
            {
                _topUpdateBtn.gameObject.SetActive(true);
                if (_topUpdateBtnLabel != null) _topUpdateBtnLabel.text = "UPDATE!";
                if (_locationText != null)
                    foreach (var line in new[] { _locationText, _shipAndClockText })
                        line.rectTransform.offsetMax = new Vector2(-86f, line.rectTransform.offsetMax.y);
            }
        }

        public void SetClientUpdateProgress(float progress01, string statusMessage, bool inProgress)
        {
            string msg = statusMessage ?? string.Empty;
            if (_loginUpdateText != null && !string.IsNullOrEmpty(msg))
                _loginUpdateText.text = msg;
            if (_loginUpdateNowBtn != null)
                _loginUpdateNowBtn.interactable = !inProgress;
            if (_topUpdateBtn != null)
                _topUpdateBtn.interactable = !inProgress;
            if (_topUpdateBtnLabel != null && inProgress)
                _topUpdateBtnLabel.text = $"{Mathf.RoundToInt(Mathf.Clamp01(progress01) * 100f)}%";
            if (_hudUpdateProgressBanner != null && _hudUpdateProgressText != null)
            {
                bool showInHud = (_loginPanel == null || !_loginPanel.activeSelf) && !string.IsNullOrEmpty(msg);
                _hudUpdateProgressBanner.SetActive(showInHud);
                _hudUpdateProgressText.text = msg;
            }
        }
    }
}
