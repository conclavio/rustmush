using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// What the player has ticked for the next plan of a rig, in the order to work. Plain data. Nothing ticks itself. The ticks live until the plan is filed,
    /// another rig is picked, the ship stands on another site, or the session ends. The server answers for the rest: it is asked with the line of this.
    /// </summary>
    internal sealed class TacSimRigPlan
    {
        internal const string FileId = "plan:file";
        /// <summary>Names of pockets and blocks in one plan, and how long it works, by the rule of the server (`surface/plan.rs`).</summary>
        internal const int Most = 16;
        internal const int MostHours = 288;
        internal const string AtMost = "A plan names at most 16 pockets and blocks.", TickFirst = "Tick a pocket or a block.";

        private readonly List<string> _ticks = new List<string>();
        private (int Slot, string Site) _of = (0, string.Empty);
        private string _family = string.Empty;

        /// <summary>Pockets as `J45` and blocks as `J`, in the order of the ticks.</summary>
        internal IReadOnlyList<string> Ticks => _ticks;
        internal bool IsFull => _ticks.Count >= Most;
        /// <summary>What went out of the plan with the last change of the ore, or null.</summary>
        internal string Dropped { get; private set; }
        /// <summary>The line has gone to the server, and it has neither refused it nor begun to work it.</summary>
        internal bool IsFiled { get; private set; }

        internal static bool IsBlock(string target) => target.Length == 1;
        /// <summary>`J` of `J45` and of `J-NW`.</summary>
        internal static string BlockOf(string target) => target.Length == 0 ? string.Empty : target.Substring(0, 1);
        internal bool Has(string target) => _ticks.Contains(target);
        /// <summary>The block of this pocket is ticked, so the plan works it with the block.</summary>
        internal bool IsInABlock(string pocket) => !IsBlock(pocket) && Has(BlockOf(pocket));

        /// <summary>Whether a pocket can be worked for this ore at all, as far as the player has read it.</summary>
        internal static bool IsToWork(TacSimSiteView.Row row) => !row.IsField && !row.IsWorkedOut && row.Grade != "barren";

        internal TacSimTick StateOf(TacSimSiteView.Row row) => Has(row.Target) ? TacSimTick.On : IsFull || !IsToWork(row) || IsInABlock(row.Target) ? TacSimTick.Cannot : TacSimTick.Off;

        /// <summary>`1st`, or nothing for one without a tick.</summary>
        internal string PlaceOf(string target) => _ticks.IndexOf(target) is var at && at < 0 ? string.Empty : Ordinal(at + 1);

        internal static string Ordinal(int at) => at.ToString(CultureInfo.InvariantCulture) + (at % 100 is > 10 and < 14 ? "th" : (at % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" });

        /// <summary>A tick comes as the last one, or goes. A block takes the ticks of its own pockets away: the server works each place once.</summary>
        internal void Toggle(string target)
        {
            if (string.IsNullOrEmpty(target)) return;
            if (!_ticks.Remove(target))
            {
                if (IsFull || IsInABlock(target)) return;
                if (IsBlock(target)) _ticks.RemoveAll(tick => !IsBlock(tick) && BlockOf(tick) == target);
                _ticks.Add(target);
            }
            (Dropped, IsFiled) = (null, false);
        }

        /// <summary>
        /// What is known now. Another rig or another site begins anew. With another ore the ticks of pockets go which that ore does not show, and the blocks stay.
        /// A pocket that only left the list keeps its tick.
        /// </summary>
        /// <param name="isOfAnotherPick">The rows are still those of the ore before.</param>
        internal void See(int slot, TacSimSiteView site, bool isOfAnotherPick)
        {
            if (site == null) return;
            if (_of != (slot, site.Site)) Forget();
            _of = (slot, site.Site);
            if (isOfAnotherPick || site.Family.Length == 0) return;
            if (_family != site.Family && _family.Length > 0)
            {
                int gone = _ticks.RemoveAll(tick => !IsBlock(tick) && (site.RowOf(tick) is not { } row || !IsToWork(row)));
                Dropped = gone == 0 ? null : $"{gone} pocket{(gone == 1 ? string.Empty : "s")} without {TacSimGroundWords.Ore(site.Family)} {(gone == 1 ? "is" : "are")} out of the plan.";
            }
            _family = site.Family;
        }

        /// <summary>The ticked pockets that the list has no row for any more, in their order.</summary>
        internal IEnumerable<string> OutOfTheList(TacSimSiteView site) => _ticks.Where(tick => !IsBlock(tick) && site?.RowOf(tick) == null);

        /// <summary>The blocks that a plan may name, in plain order, and those that are ticked. An older server does not say them: then they are those of the readings.</summary>
        internal IReadOnlyList<string> Blocks(TacSimSiteView site) => (site?.ReadBlocks ?? site?.Rows.Select(row => BlockOf(row.Target)) ?? Array.Empty<string>())
            .Concat(_ticks.Where(IsBlock)).Distinct().OrderBy(letter => letter, StringComparer.Ordinal).ToList();

        /// <summary>The order, as `+tv/2 plan K67,J45,C family=carbon go`. The ore always stands in it: without it the server picks one.</summary>
        internal string Line(int slot, string family) => TacSimEconomyParsers.FormatSurfaceRoutePlanCommand(slot, _ticks, family, confirm: true);

        internal void Filed() => IsFiled = true;
        internal void Refused() => IsFiled = false;

        internal void Forget()
        {
            _ticks.Clear();
            (_family, Dropped, IsFiled, _of) = (string.Empty, null, false, (0, string.Empty));
        }

        /// <summary>What the rig does with a plan, for the foot of the form. The hours are those of the server, at the rate that it told.</summary>
        internal static string WhatItDoes(bool isTrial) =>
            $"The rig works in this order, comes home when its hopper is full, and stops after {TacSimGroundWords.Real(MostHours * 3_600.0)} ({MostHours} game hours) at most.{(isTrial ? " A plan digs plain ore. It crushes what it passes." : string.Empty)}";
    }
}
