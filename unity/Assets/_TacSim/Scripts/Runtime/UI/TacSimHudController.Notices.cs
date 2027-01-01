using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What comes by itself: an update of the client, new mail, and the chip that brings a hidden HUD back.</summary>
    public sealed partial class TacSimHudController
    {
        /// <summary>How far down the lines in the middle of a fight reach, for a pill that comes in there.</summary>
        private const float BelowFightLines = 226f;

        private GameObject _loginUpdateBanner;
        private Text _loginUpdateText;
        private Button _loginUpdateNowBtn;
        private TacSimUpdateChip _updateChip;
        private TacSimMailNotice _mailNotice;
        private GameObject _cinematicRestoreChip;
        private Button _restoreButton;
        private Image _restoreMark;
        private Text _restoreState;
        private Text _restoreWords;
        private RectTransform _restoreCap;
        private float _restoreCapWidth;
        private string _restoreSaid;
        internal const string QuestionWaits = "A question waits";

        internal TacSimUpdateChip UpdateChip => _updateChip;
        internal TacSimMailNotice MailNotice => _mailNotice;

        private void BuildNotices()
        {
            _updateChip = new TacSimUpdateChip(_hudRoot.transform, _uiFont, () => PanelBar?.Menu?.FateOfShip ?? string.Empty, () => OrdersNotFiled, () => TacSimClientUpdater.CanSwapItself,
                () => OnClientUpdateInstallRequested?.Invoke());
            _mailNotice = new TacSimMailNotice(_hudRoot.transform, _uiFont, () => PanelBar.HasCap("Nav_Social"));
        }

        private void BuildRestoreChip(Transform canvas)
        {
            // It comes after the panel bar, whose canvas the reason under the chip of the update needs.
            _updateChip.BuildNote(PanelBar.Layer);

            var box = TacSimBarParts.Box(canvas, "CinematicRestoreChip");
            TacSimUiTheme.ApplyPanelChrome(box.gameObject.AddComponent<Image>(), TacSimBarParts.Panel);
            _restoreButton = TacSimBarParts.Flat(box, "RestoreHud", () => DisplayOptions?.ToggleCinematicHudMode());
            TacSimBarParts.Place((RectTransform)_restoreButton.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            _restoreWords = TacSimBarParts.Word(_restoreButton.transform, _uiFont, "Restore HUD", 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextSecondary);
            _restoreMark = TacSimBarParts.Box(_restoreButton.transform, "LostMark").gameObject.AddComponent<Image>();
            _restoreMark.raycastTarget = false;
            _restoreState = TacSimBarParts.Word(_restoreButton.transform, _uiFont, string.Empty, 13, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.Text);
            _restoreCap = TacSimBarParts.Cap(_restoreButton.transform, _uiFont, "F9", out _restoreCapWidth);
            _cinematicRestoreChip = box.gameObject;
            DrawRestoreChip();
            _cinematicRestoreChip.SetActive(false);
        }

        /// <summary>
        /// The clean view has no panel bar, so the chip says it when the connection is lost: its shape and its word come first. It has no log
        /// either, so the chip also says that a question of the game waits there.
        /// </summary>
        private void DrawRestoreChip()
        {
            string state = _boundWs == null || _boundWs.State == MushWsConnectionState.Online ? string.Empty : PanelBar.ConnectionWord;
            bool lost = state.Length > 0;
            if (Questions != null && Questions.Waiting.Count > 0) state = lost ? $"{state} · {QuestionWaits}" : QuestionWaits;
            if (_restoreSaid == state) return;
            _restoreSaid = state;
            bool says = state.Length > 0;
            _restoreMark.gameObject.SetActive(lost);
            _restoreState.gameObject.SetActive(says);
            float x = 12f;
            if (lost)
            {
                _restoreMark.sprite = PanelBar.ConnectionMark;
                _restoreMark.color = PanelBar.ConnectionColor;
                TacSimKitWords.Stand(_restoreMark.rectTransform, x, 10.5f, 11f, 11f);
                x += 18f;
            }
            if (says)
            {
                _restoreState.text = state;
                float word = Mathf.Ceil(_restoreState.preferredWidth);
                TacSimKitWords.Stand(_restoreState.rectTransform, x, 0f, word, TacSimPanelBar.StripHeight);
                x += word + 14f;
            }
            float words = Mathf.Ceil(_restoreWords.preferredWidth);
            TacSimKitWords.Stand(_restoreWords.rectTransform, x, 0f, words, TacSimPanelBar.StripHeight);
            x += words + 10f;
            TacSimKitWords.Stand(_restoreCap, x, 5f, _restoreCapWidth, 22f);
            x += _restoreCapWidth + 12f;
            const float side = TacSimFrameLayout.SideMargin, top = TacSimFrameLayout.TopMargin;
            TacSimBarParts.Place((RectTransform)_cinematicRestoreChip.transform, Vector2.one, Vector2.one, new Vector2(-side - x, -top - TacSimPanelBar.StripHeight), new Vector2(-side, -top));
        }

        partial void HideNotices(bool h)
        {
            if (_cinematicRestoreChip != null)
                _cinematicRestoreChip.SetActive(h && !IsLoginOverlayVisible);
            if (h) _mailNotice?.Forget();
            StepNotices(0f);
        }

        partial void FollowNotices() => StepNotices(Time.unscaledDeltaTime);

        /// <summary>In each frame.</summary>
        internal void StepNotices(float seconds)
        {
            if (_updateChip == null || PanelBar == null || _cinematicRestoreChip == null) return;
            DrawRestoreChip();
            // It goes with the figures of the ship. In a fight their place is behind the cards, and that of the chip on the score.
            bool active = !_isCinematicHudActive && !HoldsControls && !(ReplayHud != null && ReplayHud.IsVisible) && !IsSteppedBack(Room?.Named(TacSimPanelBar.StatusStrip));
            float right = PanelBar.IsStripShown ? PanelBar.StripLeft - TacSimUpdateChip.Gap : -TacSimFrameLayout.SideMargin;
            // The room can make the chip clear by itself, and the panel under it is on another canvas.
            _updateChip.Refresh(active && !IsSteppedBack(_updateChip.Root), active, right);
            _mailNotice.Step(seconds, QuickBarScreen, MailTop, SideWidth);
        }

        private static bool IsSteppedBack(RectTransform part)
        {
            var group = part != null ? part.GetComponent<CanvasGroup>() : null;
            return group != null && group.alpha <= 0f;
        }

        /// <summary>Under the banners and the target. In a fight, in space and on the ground the middle has other lines, down to here.</summary>
        private float MailTop => OnFoot || Room == null ? Room?.MiddleFoot ?? 0f : Mathf.Max(Room.MiddleFoot, BelowFightLines);

        partial void ResetNotices()
        {
            _mailNotice?.Forget();
            _updateChip?.Forget();
        }

        /// <summary>A letter came in. <paramref name="unread"/> is how many wait now.</summary>
        internal void ShowMailNotice(int unread)
        {
            if (_mailNotice != null && !_isCinematicHudActive) _mailNotice.Show(unread, QuickBarScreen, MailTop);
        }

        public void ShowClientUpdateAvailable(ClientUpdateCheckResult result)
        {
            if (result == null || !result.HasUpdateAvailable || result.LatestEntry == null) return;
            if (_loginUpdateText != null) _loginUpdateText.text = result.FormatSummary();
            if (_loginUpdateBanner != null) _loginUpdateBanner.SetActive(true);
            _updateChip?.ShowAvailable(result.LatestEntry);
        }

        /// <summary>The server has no newer client, or another server has none.</summary>
        internal void HideClientUpdate()
        {
            if (_loginUpdateBanner != null) _loginUpdateBanner.SetActive(false);
            // A second try can end here, and the button was off for it.
            if (_loginUpdateNowBtn != null) _loginUpdateNowBtn.interactable = true;
            _updateChip?.Hide();
        }

        internal void ShowUpdateStep(ClientUpdateStep step, float done, string words)
        {
            ShowUpdateInBanner(words, works: true);
            _updateChip?.ShowStep(step, done, words);
        }

        /// <summary>The new client is on the disk, and the game waits with its restart for a press of the player.</summary>
        internal void ShowUpdateReady()
        {
            ShowUpdateInBanner("The new client is ready. The game closes and restarts.", works: false);
            _updateChip?.ShowReady();
        }

        internal void ShowUpdateEnd(ClientUpdateEnd end, string words)
        {
            ShowUpdateInBanner(end == ClientUpdateEnd.Failed ? $"Update failed. {words}" : words, works: end == ClientUpdateEnd.Restarts);
            _updateChip?.ShowEnd(end, words);
        }

        /// <summary>The banner of the sign-in keeps its one press: nobody is in the game yet.</summary>
        private void ShowUpdateInBanner(string words, bool works)
        {
            if (_loginUpdateText != null && !string.IsNullOrEmpty(words)) _loginUpdateText.text = words;
            if (_loginUpdateNowBtn != null) _loginUpdateNowBtn.interactable = !works;
        }
    }
}
