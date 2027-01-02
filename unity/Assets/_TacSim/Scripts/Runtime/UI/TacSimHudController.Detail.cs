using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The panel of a talk, of a thing and of a small desk.</summary>
    public sealed partial class TacSimHudController
    {
        // `tools/tacsim-shot` and the exporter of the screens read these three by their names.
        private GameObject _modalPanel;
        private Text _modalHeaderText;
        private Text _modalBodyText;
        private InputField _npcSayInput;

        /// <summary>What stands in that panel.</summary>
        internal TacSimTalkView Talks { get; private set; }

        private void BuildModalInspector(Transform parent)
        {
            TacSimSidePanel panel = null;
            var desk = new TacSimKitDesk(command => Talks.Send(command), () => WhyNothingGoes, () => panel != null && panel.IsOpen);
            panel = new TacSimSidePanel(parent, TalkPanelName, _uiFont, Panels, desk);
            _modalPanel = panel.Root.gameObject;
            _modalHeaderText = panel.TitleText;
            _modalBodyText = panel.WordsText;
            _npcSayInput = panel.Field.Input;
            Talks = new TacSimTalkView(this, panel, _offerDesk, _uiFont);
            panel.OnClosed = TalkClosed;
        }

        // ---- What opens it and closes it ----------------------------------------------------------------------

        /// <summary>Talks with a person. A talk and the trade terminal close each other.</summary>
        internal void OpenTalk(string id, string name, string role, Func<TacSimTalkGroups> groups)
        {
            MakeRoomForTalk();
            Talks.OpenTalk(id, name, role, null, groups);
        }

        /// <summary>Shows a thing or a small desk.</summary>
        internal void ShowThing(TacSimThing thing)
        {
            MakeRoomForTalk();
            Talks.OpenThing(thing);
        }

        /// <summary>Shows a thing with acts, or a talk with a person of whom only the name is known. The tests open one so.</summary>
        /// <param name="body">Rich text.</param>
        public void ShowDetailModal(string header, string body, List<(string label, Action action)> actions = null, string npcName = null)
        {
            if (Talks == null) return;
            MakeRoomForTalk();
            TacSimTalkGroups Acts()
            {
                var groups = new TacSimTalkGroups();
                foreach (var (label, action) in actions ?? new List<(string label, Action action)>()) groups.Pairs.Add(new TacSimAct { Label = label, Local = () => action?.Invoke() });
                return groups;
            }
            if (string.IsNullOrWhiteSpace(npcName)) Talks.OpenThing(new TacSimThing { Title = TacSimButtonWords.Plain(header), Words = () => body ?? string.Empty, Acts = Acts });
            else Talks.OpenTalk(null, npcName, null, body, Acts);
        }

        private void MakeRoomForTalk()
        {
            CloseTradeTerminal();
        }

        public void CloseDetailModal() => Talks?.Panel.Close();

        private void TalkClosed()
        {
            if (_composingActive) SetComposingState(false);
            // An offer that waited in the talk can stand in the log too.
            DrawOffers();
        }

        // ---- What stands there --------------------------------------------------------------------------------

        internal bool IsDetailModalOpen => _modalPanel != null && _modalPanel.activeSelf;

        /// <summary>The person of the open talk, or null.</summary>
        internal string OpenTalkName => IsDetailModalOpen && Talks.Talk is { PersonName: { Length: > 0 } name } ? name : null;
        internal string OpenTalkId => IsDetailModalOpen ? Talks.Talk?.PersonId : null;

        /// <summary>All that stands in the panel, a line each, plain.</summary>
        public string DetailModalBodySnapshot => _modalBodyText != null ? _modalBodyText.text : string.Empty;

        /// <summary>The button of the act with this label.</summary>
        internal Button DetailModalButton(string label) => Talks?.Panel.ButtonOf(label);

        public bool TriggerDetailModalButtonContaining(string labelFragment) => Talks != null && Talks.Panel.Press(labelFragment);

        public bool IsNpcModalThinking => Talks?.Talk is { Thinks: true };

        // ---- What it hears ------------------------------------------------------------------------------------

        public void SetNpcModalThinking(string npcId, string npcName, bool thinking) => Talks?.Thinking(npcId, npcName, thinking);

        /// <summary>Somebody in the room says or does something. The talk takes it when it is with them.</summary>
        internal void HearSpeech(string id, string name, string markup) => Talks?.Said(id, name, markup);

        // ---- What the player writes ---------------------------------------------------------------------------

        public void SubmitNpcInput()
        {
            string words = _npcSayInput != null ? _npcSayInput.text.Trim() : string.Empty;
            if (words.Length > 0) SayInTalk(words);
        }

        internal void EditedInTalk(string words) => HandleInputComposingEdited(words, isNpcSayBox: true);

        internal void SayInTalk(string words)
        {
            // The field is empty before anything goes out, so that one Enter never sends twice.
            Talks.Draft = string.Empty;
            SetComposingState(false);
            string clean = MushProtocol.StripControlChars(words).Trim();
            if (clean.Length == 0) return;
            bool named = MushProtocol.TryValidateSafeKeywordOrName(OpenTalkName, out string name);
            Talks.Asked(clean);
            Talks.Send(named ? $"say {name}, {clean}" : $"say {clean}");
        }

        internal void SendCommand(string command) => OnCommandSubmitted?.Invoke(command);

        // ---- What the acts go by ------------------------------------------------------------------------------

        /// <summary>An order to a rig that does something else is off, with the reason and its time.</summary>
        internal TacSimAct UnlessTheRigIsBusy(TacSimAct act, string order = null)
        {
            if (act != null && RigProgress != null && RigProgress.WhyNot(order ?? act.Command) is { Length: > 0 } why)
                (act.Command, act.Local, act.Names, act.Reason) = (null, null, null, why);
            return act;
        }

        /// <summary>Whether the player can sign a charter for a ship.</summary>
        internal bool CanEnrollShip => TacSimCoopTerms.CanEnroll(_boundTradeState?.Charter.Coop ?? PortSectionView.Loading, !string.IsNullOrEmpty(_boundTradeState?.ShipHullId));

        /// <summary>Puts the license and the lease into these acts.</summary>
        internal void AddLicenseAndRig(TacSimTalkGroups groups, bool rig) => groups.AddLicenseAndRig(
            () => _boundTradeState?.Charter.License ?? PortSectionView.Loading, () => RigOffers.View("rigs"), RigTermEnded, rig,
            () => _boundTradeState?.Charter.AskLicense(), RigOffers.Refresh);

        /// <summary>The player has traded: the board and the ship are read again.</summary>
        internal void AskForTrade() => OnRefreshTradeRequested?.Invoke();

        internal static bool NpcNamesMatch(string candidate, string target)
        {
            if (string.IsNullOrWhiteSpace(candidate) || string.IsNullOrWhiteSpace(target)) return false;
            string a = candidate.Trim();
            string b = target.Trim();
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase) ||
                   a.IndexOf(b, StringComparison.OrdinalIgnoreCase) >= 0 ||
                   b.IndexOf(a, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        internal static int NpcQuestMarkerPriority(MushNpcQuestMarker m)
        {
            if (m == null) return 3;
            if (string.Equals(m.Marker, "turn_in", StringComparison.OrdinalIgnoreCase)) return 0;
            if (string.Equals(m.Marker, "available", StringComparison.OrdinalIgnoreCase)) return 1;
            return 2;
        }

        /// <summary>
        /// Shows a line in the panes that show what the player asked to read, and in the short log of the open tab of the trade terminal.
        /// `playerText` marks words another player may have written (a mail, a recap, a note), which that log leaves out.
        /// `unasked` marks speech and notices, which are no answer to the player's last command: the panes that show what a player
        /// asked to read leave it out.
        /// </summary>
        public void AppendModalResponseLine(
            string richLine,
            bool resetPreviousResponses = false,
            bool playerText = false,
            bool unasked = false)
        {
            if (!unasked)
            {
                SceneIntelModal?.ShowInReadingPanes(richLine, resetPreviousResponses);
                SocialModal?.ShowInReadingPanes(richLine, resetPreviousResponses);
                ShowInAnswerStrip(richLine, resetPreviousResponses);
            }
            // The echo of the help button clears nothing: the tab's cards are drawn from its lines.
            bool helpEcho = resetPreviousResponses && _askingForTradeHelp;
            if (_tradePanel != null && _tradePanel.activeSelf && !helpEcho)
            {
                if (!playerText)
                {
                    var tabLines = _tabEchoLines[ActiveTradeTab];
                    if (resetPreviousResponses && !(EconomyPanels != null && EconomyPanels.IsAskingForPreview))
                        tabLines.Clear();
                    if (!string.IsNullOrWhiteSpace(richLine))
                    {
                        foreach (string sub in richLine.Split('\n'))
                        {
                            if (string.IsNullOrWhiteSpace(sub)) continue;
                            string clean = sub.TrimEnd('\r');
                            tabLines.Add(clean);
                        }
                        // The card of a first press stays: its line is not dropped while the press waits.
                        while (tabLines.Count > MaxTabEchoLines && !(EconomyPanels != null && EconomyPanels.WaitsForSecondPress))
                            tabLines.RemoveAt(0);
                    }
                    ShowTabLines(tabLines);
                }
            }
        }

        private void ShowTabLines(List<string> tabLines)
        {
            if (ActiveTradeTab == TradeTerminalTab.Sailing)
                DrawSailing();
            else if (ActiveTradeTab == TradeTerminalTab.Industry)
                Works.Draw();
            else if (ActiveTradeTab == TradeTerminalTab.Money)
                Money.Draw();
            else if (ActiveTradeTab == TradeTerminalTab.Prices)
                Prices.Draw();
            else if (ActiveTradeTab == TradeTerminalTab.Jobs && !IsJobsOld)
                Jobs.Draw();
            else if (ActiveTradeTab == TradeTerminalTab.Jobs)
                EconomyPanels?.ShowTabLog(ActiveTradeTab, tabLines);
        }
    }
}
