using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The posture of the ship and the captives aboard on the Industry tab, and what the cards of the profit advisor read of the
    /// claims and the rigs (doc 53 unit CL.38b). What the lines say is in <see cref="TacSimFieldDesk"/>, and here is what it asks
    /// for and what a press does. The twin is `PostureDesk.svelte`. The claims have their desk in the ground chart, and the rigs in
    /// the World window.
    /// </summary>
    public sealed partial class TacSimEconomyPanels
    {
        private readonly PortFeedPane _postureFeed = new PortFeedPane(TacSimJobsDesk.FleetFeed, TacSimMindBerth.Section, "captives");
        private readonly PortFeedPane _advisorMinesFeed = new PortFeedPane(TacSimFieldDesk.OperationsFeed, "claims", "rigs");
        private readonly TacSimSentWords _sentPosture = new TacSimSentWords((_, _) => new System.Collections.Generic.List<string>());
        private readonly TacSimSentWords _sentCaptive = new TacSimSentWords((_, _) => new System.Collections.Generic.List<string>());
        private readonly TacSimSentWords _sentClaim = new TacSimSentWords((_, _) => new System.Collections.Generic.List<string>());
        /// <summary>The last answer about the ship.</summary>
        private JsonNode _postureHulls;

        public bool IsPostureOpen => _posturePanel != null && _posturePanel.activeSelf;

        private PortSectionView PostureView => _postureFeed.View(TacSimMindBerth.Section);
        private PortSectionView CaptivesView => _postureFeed.View("captives");
        private PortSectionView ClaimsView => _advisorMinesFeed.View("claims");
        private ActDesk PostureActs => new ActDesk { View = () => PostureView, Refresh = _postureFeed.Refresh, Sent = _sentPosture };
        private ActDesk CaptiveActs => new ActDesk { View = () => CaptivesView, Refresh = _postureFeed.Refresh, Sent = _sentCaptive };
        private ActDesk ClaimActs => new ActDesk { View = () => ClaimsView, Refresh = RefreshClaims, Sent = _sentClaim };
        private void RefreshClaims() => _feedsHere?.Refresh(TacSimFieldDesk.OperationsFeed, "claims");

        private void FollowField(bool onIndustry, PortFeedStore feeds)
        {
            _advisorMinesFeed.Follow(onIndustry && _profitAdvisorOpen, feeds);
            _postureFeed.Follow(onIndustry && IsPostureOpen, feeds);
            var hulls = PostureView.Frame;
            if (!_postureFeed.IsShown || hulls == null) return;
            // Where a captive is set down goes by where the ship lies. The hint for that is one of `hulls`. One answer can have both.
            if (_postureHulls != null && !ReferenceEquals(hulls, _postureHulls) && !ReferenceEquals(hulls, CaptivesView.Frame))
                feeds?.Refresh(TacSimJobsDesk.FleetFeed, "captives");
            _postureHulls = hulls;
        }

        /// <summary>Whether the ship takes an order goes by where the player stands, and no hint tells of a walk.</summary>
        private void RefreshField() => _postureFeed.Refresh();

        private void ForgetField()
        {
            _postureHulls = null;
            _sentPosture.Forget();
            _sentCaptive.Forget();
            _sentClaim.Forget();
        }

        private string FieldDrawnFrom() =>
            $"{IsPostureOpen}\n{Drawn(PostureView, _sentPosture)}\n{PostureView.Frame?.Str("no_ship_text")}\n{Drawn(CaptivesView, _sentCaptive)}\n{Drawn(ClaimsView, _sentClaim)}\n{Drawn(_advisorMinesFeed.View("rigs"), null)}";

        private static string Drawn(PortSectionView view, TacSimSentWords sent) => $"{sent?.IsOut(view)}\n{view.Notice}\n{view.Data?.ToJson()}";

        private void DrawPosture()
        {
            if (!IsPostureOpen) return;
            DeskHead("[POSTURE & CAPTIVES]", _postureFeed.Refresh);
            var ship = PostureView;
            if (ship.Notice != null) BayRow(ship.Notice, Color.clear);
            if (ship.Data != null) DrawGroup(TacSimFieldDesk.Posture(ship.Data, ship.Frame), PostureActs);
            var held = CaptivesView;
            if (held.Notice != null) BayRow(held.Notice, Color.clear);
            if (held.Data == null) return;
            foreach (var group in TacSimFieldDesk.Captives(held.Data, TacSimBayDesk.Number(held.Frame, "now_ic"))) DrawGroup(group, CaptiveActs);
        }

        /// <summary>The line of an act on a claim, below the card that names it.</summary>
        private void DrawClaimAct(TacSimBayAct act)
        {
            if (act != null) DrawBayLine(TacSimBayDesk.Line(act.Names, act: act), ClaimActs);
        }

        public void SetPostureOpen(bool open)
        {
            if (_posturePanel == null) return;
            _posturePanel.SetActive(open);
            BringUp(IndustryDesk.Posture, open);
            FollowField(_bayFeed.IsShown, _feedsHere);
            RefreshIndustryCards();
            UpdateIndustryVerticalLayout();
        }
    }
}
