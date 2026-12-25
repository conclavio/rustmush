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
    /// The claims of the player and the Registry of the site that they picked, over the list of the sites (doc 53 unit CL.38b).
    /// What the rows say is in <see cref="TacSimFieldDesk"/>. The twin is the claims part of `QuarryScreen.svelte`.
    /// </summary>
    public sealed partial class TacSimGroundChartModal
    {
        private readonly PortFeedPane _claimsFeed = new PortFeedPane(TacSimFieldDesk.OperationsFeed, "claims");
        private readonly PortFeedPane _registryFeed = new PortFeedPane(TacSimFieldDesk.OperationsFeed, "claims");
        private readonly List<PortSectionView> _claimsDrawn = new List<PortSectionView>();
        private GameObject _claimsPane;
        private TacSimActRows _claimRows;
        private TacSimActRows _registryRows;
        /// <summary>The site that <see cref="_registryAsks"/> asks for.</summary>
        private string _registrySite = string.Empty;
        private JsonNode _registryAsks;

        internal TacSimActRows ClaimRowsForTests => _claimRows;
        internal TacSimActRows RegistryRowsForTests => _registryRows;
        public bool IsClaimsPaneOpen => _claimsPane != null && _claimsPane.activeSelf;

        /// <summary>What is known of the player's claims, or null.</summary>
        private TacSimClaimsFacts Claims => TacSimFieldDesk.ClaimFacts(_claimsFeed.View("claims").Data);

        /// <summary>The marks and the filter of the chart need the claims too, so they are asked for while it is open.</summary>
        public void FollowFeeds(PortFeedStore feeds)
        {
            string site = Selected?.Entry ?? string.Empty;
            if (site != _registrySite)
            {
                _registrySite = site;
                _registryAsks = TacSimFieldDesk.ClaimsAt(site);
            }
            _claimsFeed.Follow(IsOpen, feeds, TacSimFieldDesk.OwnClaims);
            _registryFeed.Follow(IsOpen && IsClaimsPaneOpen && site.Length > 0, feeds, _registryAsks);
        }

        /// <summary>Draws the claims again when there is something new of them.</summary>
        public void ReadFeeds()
        {
            if (!IsOpen) return;
            var views = new[] { _claimsFeed.View("claims"), _registryFeed.View("claims") };
            if (views.SequenceEqual(_claimsDrawn)) return;
            _claimsDrawn.Clear();
            _claimsDrawn.AddRange(views);
            RefreshSiteRowsAndDossier();
            DrawClaims();
        }

        public void SetClaimsPaneOpen(bool open)
        {
            _twice.Disarm();
            _claimsPane.SetActive(open);
            DrawClaims();
        }

        private void BuildClaimsPane(Transform rightPane)
        {
            _claimsPane = CreatePanel(rightPane, "GroundClaimsPane", new Vector2(0f, 0.16f), Vector2.one, new Vector2(8f, 4f), new Vector2(-8f, -32f), new Color(0.03f, 0.06f, 0.10f, 1f));
            _claimRows = CreateClaimRows("ClaimRows", new Vector2(0f, 0.42f), Vector2.one, _claimsFeed);
            _registryRows = CreateClaimRows("RegistryRows", Vector2.zero, new Vector2(1f, 0.41f), _registryFeed);
            _claimsPane.SetActive(false);
        }

        private TacSimActRows CreateClaimRows(string name, Vector2 aMin, Vector2 aMax, PortFeedPane feed)
        {
            var viewport = CreatePanel(_claimsPane.transform, name, aMin, aMax, new Vector2(4f, 4f), new Vector2(-4f, -4f), new Color(0.02f, 0.05f, 0.09f, 0.95f));
            var rows = TacSimReadingPane.AddColumn(viewport, 4f, rowsHaveOwnHeight: true);
            var line = CreateText(rows, string.Empty, 11, FontStyle.Italic, TextAnchor.MiddleCenter, new Color(0.62f, 0.74f, 0.84f));
            line.horizontalOverflow = HorizontalWrapMode.Wrap;
            line.rectTransform.sizeDelta = new Vector2(0f, 30f);
            return new TacSimActRows(rows, line, 70,
                at => CreatePanel(at, "ClaimRow", Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero, new Color(0.07f, 0.14f, 0.22f, 0.94f)),
                at => CreateText(at, string.Empty, 11, FontStyle.Normal, TextAnchor.UpperLeft, Color.white),
                (at, press) => CreateButton(at, string.Empty, new Color(0.14f, 0.38f, 0.48f), () => press()),
                _twice, SendClaim, () => feed.View("claims")) { Held = WaitsForRun };
        }

        private void SendClaim(string command)
        {
            OnCommandRequested?.Invoke(command);
            _claimsFeed.Refresh();
        }

        private void DrawClaims()
        {
            if (!IsClaimsPaneOpen) return;
            Draw(_claimRows, _claimsFeed, TacSimFieldDesk.Claims);
            if (_registrySite.Length > 0) Draw(_registryRows, _registryFeed, TacSimFieldDesk.Registry);
            else _registryRows.Draw(new List<TacSimActCard>(), "Pick a site to see who holds its blocks.");
        }

        private static void Draw(TacSimActRows rows, PortFeedPane feed, Func<JsonNode, long?, List<TacSimBayGroup>> desk)
        {
            var view = feed.View("claims");
            var cards = view.Data == null ? new List<TacSimActCard>() : desk(view.Data, TacSimBayDesk.Number(view.Frame, "now_ic")).SelectMany(CardsOf).ToList();
            rows.Draw(cards, view.Notice);
        }

        /// <summary>A line with a button has a card of its own, so that the button stands below what it is for.</summary>
        private static IEnumerable<TacSimActCard> CardsOf(TacSimBayGroup group)
        {
            string Words(TacSimBayLine line) => line.Warn ? $"<color=#FFCC66>{MushProtocol.EscapeUnityRichText(line.Text)}</color>" : MushProtocol.EscapeUnityRichText(line.Text);
            var told = group.Lines.Where(line => line.Act == null).Select(Words);
            yield return new TacSimActCard($"<b>{MushProtocol.EscapeUnityRichText(group.Title)}</b>\n{string.Join("\n", told)}".TrimEnd());
            foreach (var line in group.Lines.Where(line => line.Act != null)) yield return new TacSimActCard(Words(line), TacSimAct.Of(line.Act));
        }

        /// <summary>The claim of the player at a site: one that can be renewed first, then the one that wants the most work.</summary>
        private static TacSimClaimFacts ClaimAt(GroundChartSite site, TacSimClaimsFacts claims) =>
            claims?.Claims.Where(claim => claim.Venue == site.Venue).OrderByDescending(claim => claim.CanRenew ? int.MaxValue : claim.FloorT - claim.WorkedT).FirstOrDefault();

        /// <summary>The claims that can be renewed now, and the button that renews all of them.</summary>
        private List<TacSimClaimFacts> _renewable = new List<TacSimClaimFacts>();
        private string RenewCommands => string.Join("\n", _renewable.Select(claim => claim.Renew.Command));
        private string RenewNames => string.Join("\n", _renewable.Select(claim => claim.Renew.Names));

        private bool DispatchRenewReadyClaims()
        {
            if (_renewable.Count == 0 || WaitsForRun() || !_twice.Press(RenewCommands, RenewNames, _ => ShowRenewButton())) return false;
            // Review B-86: Pace multi-claim renewals sequentially on server receipts.
            BatchQueue.Enqueue(_renewable.ConvertAll(claim => claim.Renew.Command), cmd => OnCommandRequested?.Invoke(cmd), _claimsFeed.Refresh, (reason, dropped) =>
            {
                ShowNote($"Stopped: {reason} Not sent: {dropped}.");
                _claimsFeed.Refresh();
            });
            return true;
        }

        private void ShowRenewButton()
        {
            _renewClaimBtn.gameObject.SetActive(_renewable.Count > 0);
            if (_renewable.Count == 0) return;
            bool armed = IsRenewClaimArmed;
            string which = _renewable.Count > 1 ? $"ALL ({_renewable.Count})" : $"BLK {_renewable[0].Block}";
            string cost = TacSimEconomyParsers.FormatMinorCreditsCompact(_renewable.Count * (Claims?.RenewFeeMinor ?? 0L));
            _renewClaimBtnLbl.text = armed ? $"CONFIRM RENEW {which}: {cost}" : $"RENEW {which}";
            _renewClaimBtnBg.color = armed ? new Color(0.68f, 0.42f, 0.12f, 1f) : new Color(0.14f, 0.58f, 0.38f, 1f);
        }
    }
}
