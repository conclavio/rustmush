using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// What the question of the game and the old desk of the Co-op still need of the panel of a talk. Both get panels of their own in
    /// lane B of cut 5, and this goes with them: only <see cref="ShowDetailModal"/>, with its first four parameters, stays.
    /// </summary>
    public sealed partial class TacSimHudController
    {
        private string _modalCommandPrefix;
        private Text _npcSayPlaceholderText;

        public string GetModalInputValue() => Talks != null ? Talks.Draft.Trim() : string.Empty;

        public void SetModalInputValue(string value)
        {
            if (Talks != null) Talks.Draft = value;
        }

        internal bool IsDetailModalOpenFor(string commandPrefix) => IsDetailModalOpen && _modalCommandPrefix == commandPrefix;

        public void CloseDetailModal(bool cancelServerRequest)
        {
            if (!cancelServerRequest) _activeServerRequest = null;
            Talks?.Panel.Close();
            ForgetOldWindow();
        }

        /// <summary>A question that another page replaces is answered, since the server waits for each of them.</summary>
        private void ForgetOldWindow()
        {
            _modalCommandPrefix = null;
            CancelPendingServerRequest();
        }

        /// <returns>Whether the words were no speech: an answer to the question, or the name of a ship.</returns>
        private bool TakenByOldWindow(string words)
        {
            if (_activeServerRequest is { } request)
            {
                _activeServerRequest = null;
                Talks.Panel.Close();
                OnRequestChoiceSubmitted?.Invoke(request, words);
                return true;
            }
            if (string.IsNullOrEmpty(_modalCommandPrefix)) return false;
            SendCommand($"{_modalCommandPrefix} {words}");
            return true;
        }

        /// <summary>Shows a thing with acts, or a talk with a person of whom only the name is known.</summary>
        /// <param name="body">Rich text.</param>
        /// <param name="questAction">The label of the action that does the step of the quest.</param>
        public void ShowDetailModal(string header, string body, List<(string label, Action action)> actions = null, string npcName = null,
            string commandPrefix = null, string defaultInputValue = null, string questAction = null)
        {
            if (Talks == null) return;
            MakeRoomForTalk();
            // They have no id, so that they can be pressed at once: only tests and the windows of lane B come here.
            TacSimTalkGroups Acts()
            {
                var groups = new TacSimTalkGroups();
                groups.Pairs.AddRange((actions ?? new List<(string label, Action action)>()).Select(one =>
                    one.label == TacSimCoopOffer.SignOn ? CoopOffer.Act(one.label == questAction) : new TacSimAct { Label = one.label, Local = () => one.action?.Invoke() }));
                return groups;
            }
            if (!string.IsNullOrWhiteSpace(npcName))
            {
                Talks.OpenTalk(null, npcName, null, body, Acts);
                return;
            }
            _modalCommandPrefix = commandPrefix;
            bool writes = !string.IsNullOrEmpty(commandPrefix) || actions != null && actions.Exists(one => one.label == "SUBMIT");
            Talks.OpenThing(new TacSimThing
            {
                Title = TacSimButtonWords.Plain(header), Words = () => commandPrefix == TacSimCoopOffer.SignOnCommand ? CoopOffer.Words : body ?? string.Empty, Acts = Acts, IsDesk = writes,
                Field = !writes ? null : new TacSimKitFieldLook { Hint = "Write here, and press Enter", Words = defaultInputValue ?? string.Empty, KeepsKeys = true, OnEnter = SayInTalk },
            });
            _npcSayInput.gameObject.SetActive(true);
        }
    }
}
