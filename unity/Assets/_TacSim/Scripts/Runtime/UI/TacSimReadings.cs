using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>What the list of the readings says, in plain text: its head, its rows nearest first, its legend and its notes.</summary>
    internal sealed class TacSimReadings
    {
        /// <summary>The server sends so many at most of an ore, and the pockets that are worked out besides.</summary>
        internal const int Most = 12;
        internal const string Asking = "asking", Here = "here", WorkedOut = "worked out", DrillAsks = "the drill asks", ScanReads = "Scan reads the nine fields around the rig.", DownTheRamp = "Drive goes down the ramp first.";

        internal sealed class Row
        {
            internal string Target = string.Empty, Words = string.Empty, Far = string.Empty;
            internal TacSimGroundMark Mark;
            internal bool IsHere, IsWorkedOut;
            /// <summary>`Drive`, or `Show the question`, or null.</summary>
            internal TacSimAct Act;
        }

        internal string Head = string.Empty;
        /// <summary>The rows are of an older map: another ore or another rig was picked, or the newest answer has no map.</summary>
        internal bool IsOld, IsAsking;
        internal readonly List<Row> Rows = new List<Row>();
        /// <summary>What stands there when there are none.</summary>
        internal readonly List<string> Empty = new List<string>();
        /// <summary>The signs that stand in the rows, and whether one of them has a hole.</summary>
        internal readonly List<TacSimGroundSign> Signs = new List<TacSimGroundSign>();
        internal bool HasHole;
        /// <summary>The sentences of the server about others on the ground, and what a drive from the bay does first.</summary>
        internal readonly List<string> Notes = new List<string>();

        /// <summary>The list of the picked rig and the open tab, or null before the first map.</summary>
        internal static TacSimReadings Of(TacSimGround ground)
        {
            var site = ground.Site;
            if (site == null) return null;
            var list = new TacSimReadings { Head = HeadOf(site.Rows), IsAsking = ground.IsOfAnotherPick, IsOld = ground.IsOfAnotherPick || ground.Refused != null };
            bool isLeft = ground.HasLeft;
            // The row of the hole has the way back to the question. A hole that the open tab does not show gets a row for that alone.
            var hole = isLeft ? site.Rows.FirstOrDefault(row => row.IsHere && !row.IsField) : null;
            if (isLeft && hole == null) list.Rows.Add(new Row { Target = ground.RigNow(ground.Slot).Ask?.Addr ?? string.Empty, Words = DrillAsks, Far = Here, IsHere = true, Act = ground.ShowTheQuestion });
            foreach (var row in site.Rows)
                list.Rows.Add(new Row
                {
                    Target = row.Target, Words = row.IsWorkedOut ? WorkedOut : row.Words, Far = row.IsHere ? Here : FarOf(row.M, row.Dir), Mark = TacSimGroundMarks.Of(row),
                    IsHere = row.IsHere, IsWorkedOut = row.IsWorkedOut, Act = row == hole ? ground.ShowTheQuestion : ground.DriveTo(row),
                });
            if (site.Rows.Count == 0)
            {
                list.Empty.Add(site.NoReadings ?? "No readings here.");
                list.Empty.Add(ScanReads);
            }
            list.Signs.AddRange(site.Rows.Select(row => TacSimGroundMarks.Of(row).Sign).Distinct().OrderBy(sign => sign));
            list.HasHole = site.Rows.Any(row => row.Echo?.IsDrilled == true);
            if (ground.RigNow(ground.Slot).IsInBay && list.Rows.Any(row => row.Act?.IsOn == true)) list.Notes.Add(DownTheRamp);
            list.Notes.AddRange(new[] { site.Presence, site.OtherRigs }.Where(words => words != null));
            return list;
        }

        /// <summary>`Readings, nearest first · 7`. With twelve that can be worked there may be more, which the server did not send.</summary>
        private static string HeadOf(IReadOnlyList<TacSimSiteView.Row> rows)
        {
            if (rows.Count == 0) return "Readings";
            int live = rows.Count(row => !row.IsWorkedOut), over = rows.Count - live;
            return $"Readings, nearest first · {(live < Most ? rows.Count.ToString(CultureInfo.InvariantCulture) : $"{live} at most{(over > 0 ? $", {over} {WorkedOut}" : string.Empty)}")}";
        }

        internal static string FarOf(int meters, string way) => string.Format(CultureInfo.InvariantCulture, "{0:#,0} m {1}", meters, way).TrimEnd();

        /// <summary>A tab: the word of the server with a capital.</summary>
        internal static TacSimKitChoice[] Tabs(TacSimGround ground) =>
            (ground.Site?.Families ?? Array.Empty<string>()).Select(family => new TacSimKitChoice(family, TacSimGroundWords.Capital(family), isOfQuest: family == ground.QuestFamily)).ToArray();
    }
}
