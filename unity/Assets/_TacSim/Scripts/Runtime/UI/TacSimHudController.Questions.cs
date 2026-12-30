using System;
using System.Collections.Generic;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>A question that the game asks and waits on.</summary>
    public sealed partial class TacSimHudController
    {
        private MushServerRequest _activeServerRequest;

        /// <summary>The server waits on each prompt it sends, so one that leaves the screen is answered.</summary>
        private void CancelPendingServerRequest()
        {
            var pending = _activeServerRequest;
            _activeServerRequest = null;
            if (pending != null) OnRequestChoiceSubmitted?.Invoke(pending, "__cancel__");
        }

        public void ShowServerRequestModal(MushServerRequest req)
        {
            if (req == null) return;
            bool isConfirm = string.Equals(req.Kind, "confirm", StringComparison.OrdinalIgnoreCase);
            bool isText = string.Equals(req.Kind, "text", StringComparison.OrdinalIgnoreCase);
            bool isTarget = string.Equals(req.Kind, "target", StringComparison.OrdinalIgnoreCase);
            bool needsTextInput = isText || isTarget || (!isConfirm && (req.Options == null || req.Options.Count == 0));

            var btns = new List<(string, Action)>();
            if (req.Options != null && req.Options.Count > 0)
            {
                foreach (var opt in req.Options)
                {
                    string key = opt.Key;
                    string label = opt.Label;
                    if (isConfirm &&
                        string.Equals(key, "false", StringComparison.OrdinalIgnoreCase) &&
                        string.Equals(label, "Cancel", StringComparison.OrdinalIgnoreCase))
                    {
                        label = "Decline";
                    }
                    btns.Add((label, () =>
                    {
                        _activeServerRequest = null;
                        if (_modalPanel != null) _modalPanel.SetActive(false);
                        OnRequestChoiceSubmitted?.Invoke(req, key);
                    }));
                }
            }
            else if (isConfirm)
            {
                btns.Add(("Confirm", () =>
                {
                    _activeServerRequest = null;
                    if (_modalPanel != null) _modalPanel.SetActive(false);
                    OnRequestChoiceSubmitted?.Invoke(req, "true");
                }));
                btns.Add(("Decline", () =>
                {
                    _activeServerRequest = null;
                    if (_modalPanel != null) _modalPanel.SetActive(false);
                    OnRequestChoiceSubmitted?.Invoke(req, "false");
                }));
            }

            if (needsTextInput)
            {
                btns.Add(("SUBMIT", () => SubmitNpcInput()));
            }

            btns.Add(("CANCEL", () => CloseDetailModal(cancelServerRequest: true)));

            // `MushProtocol.ParseRequest` already escapes untrusted span text via `RenderRichTextToUnityMarkup`
            // and wraps only allowlisted `<color>`/`<b>`/`<i>` markup; preserve it without double-escaping.
            // The same prompt sent again is drawn again: it is still open, so it is not canceled.
            if (_activeServerRequest != null && _activeServerRequest.Id == req.Id &&
                string.Equals(_activeServerRequest.Epoch, req.Epoch, StringComparison.Ordinal))
                _activeServerRequest = null;
            ShowDetailModal("PORT / SYSTEM REQUEST", req.Prompt ?? string.Empty, btns);
            _activeServerRequest = req;

            if (_npcSayInput != null)
            {
                _npcSayInput.gameObject.SetActive(needsTextInput);
                if (needsTextInput)
                {
                    if (_npcSayPlaceholderText != null)
                        _npcSayPlaceholderText.text = isTarget
                            ? "Enter target name or #id (Enter to submit)..."
                            : "Enter response text (Enter to submit)...";
                    _npcSayInput.text = string.Empty;
                }
            }
        }
    }
}
