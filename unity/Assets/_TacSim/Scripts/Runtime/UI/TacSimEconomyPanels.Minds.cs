using System.Collections.Generic;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The berth for a mind on the Industry tab (doc 53 unit CL.36b). What its lines say is in <see cref="TacSimMindBerth"/>, and
    /// here is what it asks for and what a press does. The twin is `MindBerth.svelte`.
    /// </summary>
    public sealed partial class TacSimEconomyPanels
    {
        private readonly PortFeedPane _mindHullsFeed = new PortFeedPane(TacSimJobsDesk.FleetFeed, TacSimMindBerth.Section);
        private readonly TacSimSentWords _sentMind = new TacSimSentWords((_, _) => new List<string>());
        /// <summary>What the player has written of the mind to seal.</summary>
        private string _sealLicense = string.Empty, _sealOrganization = string.Empty;

        private ActDesk MindActs => new ActDesk { View = () => _mindHullsFeed.View(TacSimMindBerth.Section), Refresh = RefreshMind, Sent = _sentMind };

        private void FollowMind(bool onScreen, PortFeedStore feeds) => _mindHullsFeed.Follow(onScreen && IsMindAboardOpen, feeds);

        /// <summary>Whether she can take a mind goes by her core, and no hint tells of that.</summary>
        private void RefreshMind() => _feedsHere?.Refresh(TacSimJobsDesk.FleetFeed, TacSimMindBerth.Section);

        private void ForgetMind()
        {
            IsMindAboardOpen = false;
            _sealLicense = _sealOrganization = string.Empty;
            _sentMind.Forget();
        }

        private string MindDrawnFrom()
        {
            var view = _mindHullsFeed.View(TacSimMindBerth.Section);
            return $"{_mindHullsFeed.IsShown}\n{_sealLicense}\n{_sealOrganization}\n{_sentMind.IsOut(view)}\n{view.Notice}\n{view.Data?.ToJson()}\n{view.Frame?.Str("no_ship_text")}";
        }

        private void DrawMindDesk()
        {
            if (!_mindHullsFeed.IsShown) return;
            DeskHead("[MIND ABOARD]", RefreshMind);
            var view = _mindHullsFeed.View(TacSimMindBerth.Section);
            if (view.Notice != null) BayRow(view.Notice, Color.clear);
            if (view.Data == null) return;
            DrawGroup(TacSimMindBerth.Of(view.Data, view.Frame, _sealLicense, _sealOrganization), MindActs);
            DrawForm("MindToSealCard",
                ("License #", _sealLicense, typed => _sealLicense = typed), ("Organization (opt)", _sealOrganization, typed => _sealOrganization = typed));
        }

        /// <summary>Boxes in a row. What the player writes in one draws the desk anew.</summary>
        private void DrawForm(string name, params (string Hint, string Text, System.Action<string> Keep)[] boxes)
        {
            var form = CreateCardRow(_industryOrderCardsRoot, name, new Color(0.10f, 0.16f, 0.28f, 0.94f), 34f);
            var layout = form.AddComponent<HorizontalLayoutGroup>();
            layout.spacing = 4f;
            layout.padding = new RectOffset(6, 6, 4, 4);
            layout.childControlWidth = true;
            layout.childControlHeight = true;
            layout.childForceExpandWidth = true;
            foreach (var (hint, text, keep) in boxes)
            {
                CreateCardInput(form.transform, hint, text).onEndEdit.AddListener(typed =>
                {
                    keep(typed ?? string.Empty);
                    RebuildIndustryOrderCards(_lastIndustryEchoLines);
                });
            }
        }

        internal void WriteMindToSealForTests(string license, string organization)
        {
            (_sealLicense, _sealOrganization) = (license, organization);
            RebuildIndustryOrderCards(_lastIndustryEchoLines);
        }
    }
}
