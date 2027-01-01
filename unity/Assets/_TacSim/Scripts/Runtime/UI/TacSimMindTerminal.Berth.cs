using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The ship's berth above the holdings (doc 53 unit CL.36b): which mind is aboard the ship that the player commands, and the
    /// buttons that seal a license of theirs, unseal it, and set what she does while her crew has no link. What it says is in
    /// <see cref="TacSimMindBerth"/>, as on the Industry tab.
    /// </summary>
    public sealed partial class TacSimMindTerminal
    {
        internal const string LoadingBerth = "What the ship says is not here yet.";
        private const string BerthSent = "Sent — waiting for the game";
        private const float BerthAnswerSeconds = 6f;
        private float _berthAnswerUntil = -1f;

        private readonly PortFeedPane _hullsFeed = new PortFeedPane(TacSimJobsDesk.FleetFeed, TacSimMindBerth.Section);
        /// <summary>An act that went out, until the ship has been read again. No other goes out meanwhile.</summary>
        private readonly TacSimSentWords _sentBerth = new TacSimSentWords((_, _) => new List<string>());
        private InputField _sealLicenseInput, _sealOrganizationInput;
        private Text _berthText;
        private Button _sealBtn, _unsealBtn;
        private readonly List<Button> _postureBtns = new List<Button>();
        private bool _sealOpen;

        internal string BerthTextForTests => _berthText != null ? _berthText.text : string.Empty;

        private PortSectionView HullsView => _hullsFeed.View(TacSimMindBerth.Section);
        /// <summary>The row of the ship that the player commands, or null.</summary>
        private JsonNode BerthShip => HullsView.Data == null ? null : TacSimMindBerth.Commanded(HullsView.Data, HullsView.Frame, out _);

        private void FollowBerth() => _hullsFeed.Follow(IsTerminalOpen && ActiveTab == MindTerminalTab.HoldingsAndSealing, _ws?.PortFeeds);

        private void BuildBerthBar()
        {
            var bar = CreateRow(_holdingsPane.transform, "ShipMindSealBar", -38f, 0f);
            CreateBtn(bar, "Refresh Mind", new Color(0.16f, 0.42f, 0.52f), _hullsFeed.Refresh);
            _sealLicenseInput = CreateMiniInput(bar, "License #", string.Empty);
            _sealOrganizationInput = CreateMiniInput(bar, "Organization (opt)", string.Empty);
            _sealBtn = CreateBtn(bar, "Seal", new Color(0.16f, 0.50f, 0.36f), () => PressSeal(_sealLicenseInput.text, _sealBtn, "Seal"));
            _unsealBtn = CreateBtn(bar, "Unseal", new Color(0.48f, 0.22f, 0.20f), () => PressBerth(BerthShip is JsonNode ship ? TacSimMindBerth.Unseal(ship) : null, _unsealBtn, "Unseal"));
            _postureBtns.Clear();
            foreach (string posture in new[] { "return", "guard", "hold" })
                _postureBtns.Add(CreateBtn(bar, $"Posture: {TacSimFeedWords.Capital(posture)}", new Color(0.18f, 0.36f, 0.48f), () => SendBerthCommand($"+ship/posture {posture}")));

            _berthText = CreateTxt(_holdingsPane.transform, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, new Color(0.82f, 0.92f, 1f));
            _berthText.verticalOverflow = VerticalWrapMode.Truncate;
            SetRect(_berthText.rectTransform, new Vector2(0f, 1f), new Vector2(1f, 1f), new Vector2(4f, -290f), new Vector2(-4f, -214f));
        }

        /// <summary>The ship was read again.</summary>
        private void ShowBerth()
        {
            if (_berthText == null) return;
            var view = HullsView;
            _sentBerth.Settle(view);
            bool waits = _sentBerth.IsOut(view);
            string none = view.Notice ?? LoadingBerth;
            var ship = view.Data == null ? null : TacSimMindBerth.Commanded(view.Data, view.Frame, out none);
            var lines = new List<string>();
            if (ship == null) lines.Add(none);
            else
            {
                if (view.Notice != null) lines.Add(view.Notice);
                lines.AddRange(TacSimMindBerth.Told(ship).Select(line => line.Text));
                lines.Add($"Posture: {TacSimBayDesk.Said(ship, "posture", TacSimFeedWords.Unknown)}.");
                lines.AddRange(new[] { "can_seal", "can_unseal", "may_set_posture" }.Select(gate => PortGateButton.From(ship, gate).Reason).Where(reason => reason != null).Distinct());
            }
            _berthText.text = MushProtocol.EscapeUnityRichText(string.Join("\n", lines));
            bool Opens(string gate) => ship != null && !waits && PortGateButton.From(ship, gate).Interactable;
            _sealBtn.interactable = Opens("can_seal");
            _unsealBtn.interactable = Opens("can_unseal");
            foreach (var button in _postureBtns) button.interactable = Opens("may_set_posture");
            if (_sealOpen == Opens("can_seal")) return;
            // Each row of the holdings has a button that seals it.
            _sealOpen = !_sealOpen;
            RefreshHoldingsPane();
        }

        private void PressSeal(string license, Button button, string idle) =>
            PressBerth(BerthShip is JsonNode ship ? TacSimMindBerth.Seal(ship, license, _sealOrganizationInput.text) : null, button, idle);

        /// <summary>It goes out on the second press, and the first says what it does.</summary>
        private void PressBerth(TacSimBayAct act, Button button, string idle)
        {
            if (act == null || !act.Gate.Interactable || _sentBerth.IsOut(HullsView))
            {
                SetStatus(act == null ? HullsView.Notice ?? LoadingBerth : act.Gate.Reason ?? BerthSent);
                return;
            }
            InvokeWithTwoClickConfirm(act.Command, button.GetComponentInChildren<Text>(), idle, "CONFIRM", $"{act.Names} ({act.Command}): click CONFIRM.", () => SendBerthCommand(act.Command));
        }

        private void SendBerthCommand(string command)
        {
            if (_ws == null || _sentBerth.IsOut(HullsView)) return;
            _berthAnswerUntil = Time.realtimeSinceStartup + BerthAnswerSeconds;
            _ws.SendLine(command);
            SetStatus($"> {command}");
            _hullsFeed.Refresh();
            _sentBerth.Send(command, HullsView, () => { });
            ShowBerth();
        }

        /// <summary>
        /// The answer to the last command of the berth, which is only shown. The gates do not know what is wrong with a license,
        /// so the reason for that refusal is in this line alone.
        /// </summary>
        private void ShowBerthAnswer(string line)
        {
            // What somebody says in the room is no answer.
            if (!IsTerminalOpen || string.IsNullOrWhiteSpace(line) || Time.realtimeSinceStartup > _berthAnswerUntil || line.IndexOf(" says, \"", StringComparison.Ordinal) >= 0) return;
            SetStatus(line.Trim());
        }
    }
}
