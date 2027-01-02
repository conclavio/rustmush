using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Space;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>What the page `Space fit` says, from whichever of its two sources.</summary>
    internal sealed class TacSimSpaceFitSheet
    {
        /// <summary>Which of the two it is.</summary>
        public string Source;
        /// <summary>The four figures at the top, each only when somebody told it.</summary>
        public List<(string Name, string Words, bool IsFigure)> Figures = new List<(string, string, bool)>();
        /// <summary>What goes on with the ship now, and how long it still takes, or nulls.</summary>
        public string UnderWay, UnderWayMore;
        /// <summary>The sections as bars, or in their place that nobody told of them, or null where the source has none.</summary>
        public List<TacSimBaySection> Sections = new List<TacSimBaySection>();
        public string NoSections;
        public bool HasSections;
        /// <summary>What is broken, at the left, and the guns or the magazines, at the right.</summary>
        public List<TacSimKitTableRow> Left = new List<TacSimKitTableRow>(), Right = new List<TacSimKitTableRow>();
    }

    /// <summary>
    /// What the ship that the player commands is fitted with, out of the cockpit in an encounter and else out of the record of the ship bay. It knows no
    /// window. It never says that something is whole: the cockpit sends faults and no list of what there is, and the record can be older than the last hit.
    /// Nothing here is about another ship: no lock, no distance, no damage, no chance.
    /// </summary>
    internal static class TacSimSpaceFitRows
    {
        internal const string FromHelm = "As the helm has it now.", FromBay = "As the ship bay has it.", NotTold = "Nobody has told how the ship is.";
        internal const string NoFault = "No system is damaged.", FaultsNotTold = "Its systems are not told to you.", NoGuns = "The ship has no guns.", GunsNotTold = "Its guns are not told to you.";
        private const string Unknown = TacSimFeedWords.Unknown;

        internal static readonly TacSimKitColumn[] Columns = { new TacSimKitColumn { Grows = true }, new TacSimKitColumn { Least = 120f, IsRight = true }, new TacSimKitColumn { Least = 90f, IsRight = true }, new TacSimKitColumn { Air = 0f } };

        /// <summary>
        /// The cockpit counts only in an encounter and only from aboard the ship that the player commands. On a passage its frame has a fixed word for the point
        /// defense that nobody measured, and it is always about the ship that the player stands in.
        /// </summary>
        /// <param name="ship">The row of the commanded ship, or null.</param>
        internal static bool IsLive(SpaceFlightController space, JsonNode ship) => space != null && ship != null && space.IsInActiveSpaceBubble() && TacSimShipWhere.IsStoodIn(ship);

        private static TacSimKitTableRow Head(string key, string name) => new TacSimKitTableRow { Key = key, Group = name };
        private static TacSimKitTableRow Says(string key, string words) => new TacSimKitTableRow { Key = key, Says = words };

        // ---- Live -------------------------------------------------------------------------------------------------------

        internal static TacSimSpaceFitSheet Live(SpaceFlightController space)
        {
            var sheet = new TacSimSpaceFitSheet { Source = FromHelm };
            if (space.HasHullPct) sheet.Figures.Add(("Hull", $"{space.HullIntegrityPct}%", true));
            if (space.HasEmcon) sheet.Figures.Add(("Emissions", TacSimFeedWords.Capital(space.EmconPosture.Replace('_', ' ')), false));
            if (space.HasPdcMode) sheet.Figures.Add(("Point defense", space.PdcModeLabel == "MAN" ? "by hand" : space.PdcModeLabel == "AUTO" ? "auto" : Unknown, false));
            if (space.HasDecoysRemaining) sheet.Figures.Add(("Decoys", TacSimTradeWords.Count(space.DecoysRemaining), true));

            sheet.Left.Add(Head("fit:systems", "Systems"));
            if (space.DamagedSubsystems.Count == 0) sheet.Left.Add(Says("fit:no-fault", space.HasFaults ? NoFault : FaultsNotTold));
            sheet.Left.AddRange(space.DamagedSubsystems.Select(slug => new TacSimKitTableRow
            {
                Key = $"fit:system:{slug}",
                Cells = new[] { new TacSimKitCell { Words = SystemOf(slug), Second = PatchOf(space, slug) }, null, new TacSimKitCell { Words = "damaged", Ink = TacSimKitInk.Loss } },
            }));

            sheet.Right.Add(Head("fit:guns", "Guns"));
            if (space.FireMounts.Count == 0) sheet.Right.Add(Says("fit:no-guns", space.HasAuthoritativeFireBlock ? NoGuns : GunsNotTold));
            sheet.Right.AddRange(space.FireMounts.Select(GunOf));
            return sheet;
        }

        /// <summary>The four faults by the words of the server (`SubsystemCrit::slug`). Another one still has its own.</summary>
        internal static string SystemOf(string slug) => slug switch
        {
            "pdc" => "Point defense",
            "sensor" => "Sensors",
            _ => TacSimPartLabels.Name(slug),
        };

        /// <summary>Damage control makes one patch after the other, and the time of the others stands still until their turn. So they have the whole wait.</summary>
        private static string PatchOf(SpaceFlightController space, string slug)
        {
            int ms = space.SubsystemPatchRemainingMs(slug);
            if (ms <= 0) return ms < 0 ? null : "a patch holds";
            var turn = space.PatchesInTurn.ToList();
            int at = turn.IndexOf(slug);
            if (at <= 0) return $"a patch is being made, {Seconds(ms)}";
            string before = SystemOf(turn[at - 1]);
            return $"a patch follows the one on the {char.ToLowerInvariant(before[0])}{before.Substring(1)}, {Seconds(turn.Take(at + 1).Sum(space.SubsystemPatchRemainingMs))} in all";
        }

        private static string Seconds(int ms) => $"{(ms + 999) / 1000} s";

        private static TacSimKitTableRow GunOf(SpaceMountTelemetry gun)
        {
            string unit = gun.Family == "tubes" ? "torpedoes" : "rounds";
            var (state, ink) = StateOf(gun);
            return new TacSimKitTableRow
            {
                Key = $"fit:gun:{gun.Id}", Cells = new[]
                {
                    new TacSimKitCell { Words = TacSimPartLabels.Name(gun.Id) },
                    gun.Rounds < 0 ? null : new TacSimKitCell { Words = gun.RoundsMax < 0 ? TacSimTradeWords.Count(gun.Rounds) : $"{TacSimTradeWords.Count(gun.Rounds)} of {TacSimTradeWords.Count(gun.RoundsMax)}", Unit = unit, UnitIsWords = true, IsFigure = true },
                    new TacSimKitCell { Words = state, Ink = ink, IsWhole = true },
                },
            };
        }

        /// <summary>Whether something is in its reach is about the one that is locked, and no state of the gun.</summary>
        private static (string, TacSimKitInk) StateOf(SpaceMountTelemetry gun) => gun.State switch
        {
            "ready" => ("ready", TacSimKitInk.Gain),
            "past_reach" => ("ready", TacSimKitInk.Gain),
            "cycling" => (gun.ReadyInMs > 0 ? $"loading, {Seconds(gun.ReadyInMs)}" : "loading", TacSimKitInk.Plain),
            "too_hot" => ("too hot", TacSimKitInk.Loss),
            "empty" => ("empty", TacSimKitInk.Loss),
            "down" => ("down", TacSimKitInk.Loss),
            _ => (string.IsNullOrEmpty(gun.State) ? Unknown : gun.State.Replace('_', ' '), TacSimKitInk.Quiet),
        };

        // ---- From the ship bay ------------------------------------------------------------------------------------------

        /// <summary>The row of this ship in the answer of the bay, or null. Its first row can be another ship, or a rig, and only the first has everything.</summary>
        internal static JsonNode RowOf(JsonNode bay, string hullId)
        {
            var row = TacSimFeedWords.Rows(bay).FirstOrDefault();
            return row != null && hullId.Length > 0 && TacSimShipRows.IdOf(row) == hullId ? row : null;
        }

        /// <param name="passed">Game seconds since the answer came.</param>
        /// <param name="nowUtc">When the server wrote it.</param>
        internal static TacSimSpaceFitSheet Recorded(JsonNode row, double passed, long nowUtc)
        {
            var bay = TacSimBayTable.Of(row, new TacSimBayAsks { Passed = passed });
            var sheet = new TacSimSpaceFitSheet { Source = FromBay, HasSections = true, Sections = bay.Sections, NoSections = bay.NoSections };
            if (row["last_order"].Str("status") == "open")
            {
                sheet.UnderWay = $"The ship bay works on the {TacSimBayDesk.Said(row, "hull_name")}.";
                if (bay.UnderWay != null) sheet.UnderWayMore = $"{bay.UnderWay.Title}: {char.ToLowerInvariant(bay.UnderWay.Time[0])}{bay.UnderWay.Time.Substring(1)}";
            }
            if (TacSimBayDesk.Is(row, "record_unreadable", true)) sheet.Left.Add(Says("fit:unread", "The record of the bay cannot be read."));
            if (row["structure_damage"].Kind == JsonKind.String) sheet.Left.Add(Says("fit:structure", TacSimOwnTime.Said(row.Str("structure_damage"), nowUtc)));
            Parts(row, sheet.Left);
            Jobs(row, sheet.Left);
            Magazines(row, sheet.Right);
            return sheet;
        }

        private static void Parts(JsonNode row, List<TacSimKitTableRow> into)
        {
            into.Add(Head("fit:parts", "Parts"));
            var parts = TacSimBayDesk.ListOf(row["components"]);
            if (parts == null)
            {
                into.Add(Says("fit:no-parts", TacSimBayDesk.IsNullIn(row, "components") ? "Its parts are not told to you." : "Its parts are unknown."));
                return;
            }
            var hurt = parts.FindAll(part => part.Str("condition") != "intact");
            if (hurt.Count == 0) into.Add(Says("fit:no-fault", "No part is damaged."));
            into.AddRange(hurt.Select(part =>
            {
                string condition = part["condition"].Kind == JsonKind.String ? part.Str("condition").Replace('_', ' ') : Unknown;
                return new TacSimKitTableRow
                {
                    Key = $"fit:part:{TacSimBayDesk.Said(part, "component")}",
                    Cells = new[] { new TacSimKitCell { Words = TacSimPartLabels.Name(TacSimBayDesk.Said(part, "component")) }, null, new TacSimKitCell { Words = condition, Ink = condition == Unknown ? TacSimKitInk.Quiet : TacSimKitInk.Loss, IsWhole = true } },
                };
            }));
        }

        /// <summary>What can be done to it, by name alone. What it costs and takes stands in the ship bay.</summary>
        private static void Jobs(JsonNode row, List<TacSimKitTableRow> into)
        {
            into.Add(Head("fit:jobs", "Open work"));
            var jobs = TacSimBayDesk.ListOf(row["quote"]["jobs"]);
            // What the bay works on already is no open work, as on its own page.
            if (row["last_order"].Str("status") == "open")
            {
                var busy = TacSimFeedWords.PlainRows(row["last_order"]["jobs"]).ConvertAll(TargetOf);
                jobs = jobs?.FindAll(job => TargetOf(job) is null || !busy.Contains(TargetOf(job)));
            }
            if (jobs == null) into.Add(Says("fit:no-jobs", "What work is open is not told to you."));
            else if (jobs.Count == 0) into.Add(Says("fit:no-jobs", "None."));
            else into.AddRange(jobs.Select((job, i) => new TacSimKitTableRow { Key = $"fit:job:{i}", Cells = new[] { new TacSimKitCell { Words = TacSimFeedWords.Capital(TacSimBayTable.DoesOf(job)), Span = 3 } } }));
        }

        /// <summary>The section, the part, the mount or the fault that a job is about.</summary>
        private static string TargetOf(JsonNode job) => new[] { "section", "component", "mount", "crit" }.Select(key => job["job"].Str(key, null)).FirstOrDefault(id => !string.IsNullOrEmpty(id));

        private static void Magazines(JsonNode row, List<TacSimKitTableRow> into)
        {
            into.Add(Head("fit:magazines", "Magazines"));
            var rows = TacSimBayDesk.ListOf(row["magazines"]);
            if (rows == null) into.Add(Says("fit:no-magazines", TacSimBayDesk.IsNullIn(row, "magazines") ? "Its magazines are not told to you." : "Its magazines are unknown."));
            else if (rows.Count == 0) into.Add(Says("fit:no-magazines", "It has none."));
            else into.AddRange(rows.Select(magazine =>
            {
                string mount = TacSimBayDesk.Said(magazine, "mount");
                string One(string key) => TacSimBayDesk.Number(magazine, key) is { } count ? TacSimTradeWords.Count(count) : Unknown;
                return new TacSimKitTableRow
                {
                    Key = $"fit:magazine:{mount}", Cells = new[]
                    {
                        new TacSimKitCell { Words = TacSimPartLabels.Name(mount) },
                        new TacSimKitCell { Words = $"{One("rounds")} of {One("rounds_max")}", Unit = mount == "decoys" ? "canisters" : "rounds", UnitIsWords = true, IsFigure = true, Span = 2 },
                    },
                };
            }));
        }
    }
}
