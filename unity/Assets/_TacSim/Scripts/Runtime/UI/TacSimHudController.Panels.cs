using System;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The panels at the right edge: a talk, a question, a desk, a quest, the Journal.</summary>
    public sealed partial class TacSimHudController
    {
        /// <summary>The names in the scene. The first three are those of the older windows.</summary>
        internal const string JournalPanelName = "QuestAndOpsJournalModal", QuestPanelName = "NpcQuestDialogModal", TalkPanelName = "ModalInspector";
        internal const string QuestionPanelName = "QuestionPanel", CoopPanelName = "CoopDeskPanel";

        internal TacSimSidePanels Panels { get; private set; } = new TacSimSidePanels();

        /// <summary>A question of the game.</summary>
        internal TacSimSidePanel QuestionPanel { get; private set; }

        /// <summary>The desk of the Co-op.</summary>
        internal TacSimSidePanel CoopPanel { get; private set; }
        internal TacSimCoopDesk CoopDesk { get; private set; }

        /// <summary>
        /// A window is open that stops the world: the player does not walk, and the keys of the quick bar do nothing. A side panel alone
        /// does not while the player walks. Everywhere else it does, as any window.
        /// </summary>
        internal bool HoldsControls => IsModalOpen && !(OnFoot && Panels.Shown is { } panel && IsOnlyWindow(panel));

        /// <summary>
        /// The line with the hold and the tank is in sight. Beside a panel the player walks on, and buys, so it stays there. At the quiet helm it does
        /// too, though the panel holds the keys.
        /// </summary>
        internal bool HasRoomForFigures => !IsOnGround && !HoldsControls || HelmState.IsQuiet && Panels.Shown is { } panel && IsOnlyWindow(panel);

        private bool IsOnlyWindow(TacSimSidePanel panel)
        {
            if (Room == null || DisplayOptions != null && DisplayOptions.IsOpen || BugReportModal != null && BugReportModal.IsOpen) return false;
            if ((ResolveActiveMindTerminal()?.IsTerminalOpen ?? false) || (ResolveActiveContentStudio()?.IsStudioOpen ?? false)) return false;
            foreach (var window in Room.Windows)
                if (window != panel.Root && window.gameObject.activeSelf) return false;
            return true;
        }

        /// <summary>The width of what stands at the right edge, for what stands in the middle of the view beside it: a side panel, or the tracker.</summary>
        internal float SideWidth => (OnFoot || HelmState.IsQuiet || IsOnGround) && Panels.Shown != null ? TacSimFrameLayout.PanelWidth : TacSimFrameLayout.TrackerWidth;

        /// <summary>Whether this panel stands there with a page about this person.</summary>
        internal bool IsPanelOpenWith(string panelName, string personId) =>
            !string.IsNullOrEmpty(personId) && Panels.Shown is { Page: { } page } panel && panel.Root.name == panelName && page.PersonId == personId;

        /// <summary>What Occator leases, and the player's own rigs, while a page shows them.</summary>
        internal PortFeedPane RigOffers { get; } = new PortFeedPane(TacSimSquadFeeds.OperationsFeed, "rigs");
        private JsonNode _rigOffersRead;
        private float _rigOffersAt = float.MaxValue, _rigTermEndsAt = float.MaxValue;
        private bool _drewRigTermEnd;

        /// <summary>
        /// The term of a rig has ended since <see cref="RigOffers"/> was read, so nobody knows what a lease takes first. It stays so until the
        /// list has been read again, also when a request fails.
        /// </summary>
        internal bool RigTermEnded => Time.unscaledTime >= _rigTermEndsAt && ReferenceEquals(RigOffers.View("rigs").Frame, _rigOffersRead);

        private void FollowRigOffers(PortFeedStore feeds)
        {
            bool wants = Panels.Wants(TacSimPanelFeeds.Rigs) || Dossier is { } dossier && dossier.Shows(TacSimDossierPage.Rigs);
            RigOffers.Follow(wants, feeds);
            if (!wants) return;
            var view = RigOffers.View("rigs");
            if (view.Frame != null && !ReferenceEquals(view.Frame, _rigOffersRead))
            {
                // What a lease settles first grows when the term of a rig ends, and no hint tells of that.
                _rigOffersRead = view.Frame;
                _rigOffersAt = view.Data != null && TacSimSquadFeeds.NextTermEnd(view) is { } next ? Time.unscaledTime + (float)next : float.MaxValue;
                // The client asks one second after the end.
                _rigTermEndsAt = _rigOffersAt - 1f;
            }
            if (RigTermEnded != _drewRigTermEnd)
            {
                _drewRigTermEnd = !_drewRigTermEnd;
                Panels.Redraw();
                Dossier?.Draw();
            }
            if (Time.unscaledTime < _rigOffersAt) return;
            _rigOffersAt = float.MaxValue;
            RigOffers.Refresh();
        }

        private void BuildPanels(Transform hud)
        {
            QuestionPanel = MakePanel(hud, QuestionPanelName, command => _questionPage.Send(command));
            BuildQuestionPage();
            CoopPanel = MakePanel(hud, CoopPanelName, command => CoopDesk.Send(command), () => _boundTradeState?.Charter.Offer ?? PortSectionView.Loading);
            CoopDesk = new TacSimCoopDesk(this, CoopPanel, _uiFont, () => _boundTradeState?.Charter);
        }

        /// <summary>A panel whose acts send their command as any button of the HUD does.</summary>
        /// <param name="send">Another way out for them, or null.</param>
        /// <param name="view">The section that an act of it waits for, or null (<see cref="TacSimKitDesk"/>).</param>
        internal TacSimSidePanel MakePanel(Transform hud, string name, Action<string> send = null, Func<PortSectionView> view = null)
        {
            TacSimSidePanel panel = null;
            var desk = new TacSimKitDesk(send ?? SendCommand, () => WhyNothingGoes, () => panel != null && panel.IsOpen, view);
            panel = new TacSimSidePanel(hud, name, _uiFont, Panels, desk);
            return panel;
        }
    }
}
