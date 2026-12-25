using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The Co-op's yard on the Industry tab (doc 53 unit CL.35b). What its lines say is in <see cref="TacSimRefitDesk"/>, and here
    /// is what it asks for and what a press does. The twin is `RefitDesk.svelte`.
    /// </summary>
    public sealed partial class TacSimEconomyPanels
    {
        private readonly PortFeedPane _yardFeed = new PortFeedPane(TacSimJobsDesk.FleetFeed, TacSimMindBerth.Section);
        private readonly PortFeedPane _yardRigsFeed = new PortFeedPane("port.operations", "rigs");
        private readonly TacSimSentWords _sentRefit = new TacSimSentWords((_, _) => new List<string>());
        /// <summary>The last answers about what the yard goes by: her hold, the bay and her rigs.</summary>
        private readonly JsonNode[] _yardWentBy = new JsonNode[3];

        private DeskSheet _yardSheet;
        private DeskSheet YardSheet => _yardSheet ??= new DeskSheet { Root = () => _industryCatalogRoot, Redraw = () => RebuildIndustryCatalogCards() };
        private ActDesk YardActs => new ActDesk { View = () => _yardFeed.View(TacSimMindBerth.Section), Refresh = RefreshYard, Sent = _sentRefit, On = YardSheet };

        internal string YardTextForTests => string.Join("\n", YardSheet.Texts.Select(text => text.text));
        internal UnityEngine.UI.Button YardActForTests(string command) => YardSheet.Acts.TryGetValue(command, out var button) ? button : null;

        private void RefreshYard() => _yardFeed.Refresh();

        private void FollowYard(bool onIndustry, PortFeedStore feeds)
        {
            bool onScreen = onIndustry && _selectedIndustryCategory == TacSimEconomyParsers.IndustryCatalogCategory.Drydock;
            _yardFeed.Follow(onScreen, feeds);
            _yardRigsFeed.Follow(onScreen, feeds);
            if (!onScreen)
            {
                Array.Clear(_yardWentBy, 0, _yardWentBy.Length);
                return;
            }
            // Whether the yard takes her goes by her hold, her rigs, her repairs and where the player is. No hint of `hulls` tells
            // of those, so a new answer about one of them asks for her again. The hold is asked for after each act and each walk.
            var now = new[] { feeds?.View("port.trade", "ship").Data, _bayFeed.View(TacSimBayDesk.Section).Data, _yardRigsFeed.View("rigs").Data };
            bool isNew = false;
            for (int i = 0; i < now.Length; i++)
            {
                if (now[i] == null) continue;
                isNew |= _yardWentBy[i] != null && !ReferenceEquals(now[i], _yardWentBy[i]);
                _yardWentBy[i] = now[i];
            }
            if (isNew) RefreshYard();
        }

        /// <summary>Shows what the Co-op's yard would do with her, where a refit is confirmed.</summary>
        public void ShowYard()
        {
            _selectedIndustryCategory = TacSimEconomyParsers.IndustryCatalogCategory.Drydock;
            RebuildIndustryCatalogCards();
        }

        private string YardDrawnFrom()
        {
            var view = _yardFeed.View(TacSimMindBerth.Section);
            return $"{_yardFeed.IsShown}\n{_sentRefit.IsOut(view)}\n{view.Notice}\n{view.Data?.ToJson()}\n{view.Frame?.Str("no_ship_text")}";
        }

        private void DrawYard()
        {
            YardSheet.Texts.Clear();
            YardSheet.Acts.Clear();
            DeskHead("[CO-OP YARD]", RefreshYard, YardSheet);
            var view = _yardFeed.View(TacSimMindBerth.Section);
            if (view.Notice != null) BayRow(view.Notice, Color.clear, on: YardSheet);
            if (view.Data != null) DrawGroup(TacSimRefitDesk.Of(view.Data, view.Frame), YardActs);
        }
    }
}
