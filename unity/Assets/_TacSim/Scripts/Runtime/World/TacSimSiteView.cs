using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;

namespace TacSim.World
{
    /// <summary>
    /// One `site.map` frame, typed: the rigs of the player, what they have read, and what they see. Nothing in it has a default: what the server did
    /// not say is null. Every cell here is a cell of the site, 10 m wide. The ground itself is <see cref="TacSimGroundMapData"/>.
    /// </summary>
    internal sealed class TacSimSiteView
    {
        /// <summary>The site, by its name. Empty for a frame without one.</summary>
        internal readonly string Site = string.Empty;
        /// <summary>The whole site and not the ground around a rig. Its distances are from the pad then.</summary>
        internal readonly bool IsWhole;
        /// <summary>Why there is no map, in the server's words, or null.</summary>
        internal readonly string Refused;
        /// <summary>The ore that the readings are of, as `metals`, and all four of them in their order.</summary>
        internal readonly string Family = string.Empty;
        internal readonly IReadOnlyList<string> Families = Array.Empty<string>();
        /// <summary>The trial site: soundings give echoes and no grades, and a rig takes one core at a time.</summary>
        internal readonly bool IsTrial;
        /// <summary>The room of the hold that is free for ore, in whole tonnes.</summary>
        internal readonly int? RoomT;
        /// <summary>The slot of the rig that the map was asked for, or null.</summary>
        internal readonly int? Addressed;
        internal readonly IReadOnlyList<Rig> Rigs = Array.Empty<Rig>();
        /// <summary>Nearest first, then by name. Worked-out pockets stand among them.</summary>
        internal readonly IReadOnlyList<Row> Rows = Array.Empty<Row>();
        /// <summary>The sentences of the server, each whole, or null.</summary>
        internal readonly string NoReadings, Presence, OtherRigs;
        internal readonly IReadOnlyList<Claim> Claims = Array.Empty<Claim>();
        /// <summary>The letters of the blocks that a plan may name, or null of a server that does not say.</summary>
        internal readonly IReadOnlyList<string> ReadBlocks;
        /// <summary>What lies there. The distances are from the nearest rig of the player, which need not be the addressed one.</summary>
        internal readonly IReadOnlyList<Thing> OnGround = Array.Empty<Thing>();
        /// <summary>The newest last.</summary>
        internal readonly IReadOnlyList<LogLine> Log = Array.Empty<LogLine>();

        /// <summary>A rig of the player.</summary>
        internal sealed class Rig
        {
            internal int Slot;
            internal string Mark = string.Empty;
            /// <summary>Null in the bay, and while it is on no ground of this site.</summary>
            internal (int X, int Y)? Cell;
            internal int? ChargePct;
            internal long? HopperKg, CapacityKg;
            /// <summary>What it does next by itself, in the server's words, or null.</summary>
            internal string Queued;
            internal Run Run;
            internal Plan Plan;
            internal TacSimRigDoing Doing;
            /// <summary>Whether the server says at all which ores the pocket under it has.</summary>
            internal bool TellsOres;
            /// <summary>Those ores, as `metals`. Null without a reading of the pocket, and empty when it was read and is barren.</summary>
            internal IReadOnlyList<string> Ores;
            internal TacSimCoreAsk Ask;
            internal TacSimCoreFind Find;
            internal TacSimCoreTold Core;
            /// <summary>Null when the server does not say what is in the hopper.</summary>
            internal IReadOnlyList<TacSimHopperRow> Contents;
            internal long? WorthCr;
            /// <summary>When it comes home by itself, by the clock of the game.</summary>
            internal long? HomeIc;
            /// <summary>Whether the server says that at all.</summary>
            internal bool TellsHome;

            /// <summary>The free room of its hopper in whole tonnes.</summary>
            internal int? HopperRoomT => HopperKg is { } kg && CapacityKg is { } most ? (int)(Math.Max(0L, most - kg) / 1_000L) : (int?)null;
        }

        /// <summary>A run of drilling.</summary>
        internal sealed class Run
        {
            /// <summary>The pocket, as `J45`, and the ore, as `metal ore`.</summary>
            internal string Addr, Ore;
            internal int K, Cycles;
            /// <summary>It ends after this cycle.</summary>
            internal bool IsStopping;
            /// <summary>One core out of a pocket that nobody has read.</summary>
            internal bool IsCore;
        }

        /// <summary>A plan, also one that has ended: it stands there until the next one is filed or it is cleared.</summary>
        internal sealed class Plan
        {
            internal int No, Step, Steps;
            /// <summary>`live`, `parking` or `ended`.</summary>
            internal string State = string.Empty;
            /// <summary>The server's line, as `Plan 1: step 3 of 4, mine J45`.</summary>
            internal string Text = string.Empty;
            /// <summary>What it does now and then, as `mine J45`.</summary>
            internal IReadOnlyList<string> Next = Array.Empty<string>();
            internal long? DeadlineIc;
            /// <summary>Why it ended, in a word of the server, or null.</summary>
            internal string End;
            internal bool IsLive => State == "live";
            internal bool IsParking => State == "parking";
            internal bool HasEnded => State == "ended";
        }

        /// <summary>A reading: a pocket that was sounded, or a field that was scanned.</summary>
        internal sealed class Row
        {
            internal string Target = string.Empty, Family = string.Empty;
            /// <summary>What was read there, without its name and its ore: `fair`, `rich (9–16 pockets)`, `strong metallic, deep · drilled to 5 t`.</summary>
            internal string Words = string.Empty;
            internal int M;
            internal string Dir = string.Empty;
            internal (int X, int Y)? Cell;
            /// <summary>Null of a reading with a grade.</summary>
            internal TacSimEcho Echo;
            /// <summary>`rich`, `fair` or `lean`, and of a field that reads two words the worse one.</summary>
            internal string Grade = string.Empty, GradeLow = string.Empty;
            internal bool IsField, IsWorkedOut;
            /// <summary>The addressed rig stands on it (<see cref="TacSimSiteView.IsOn"/>).</summary>
            internal bool IsHere;
        }

        internal sealed class Claim
        {
            internal string Letter = string.Empty, Holder = string.Empty;
            /// <summary>`claimed` or `held`.</summary>
            internal string State = string.Empty;
            /// <summary>The player holds it. It says nothing about who may mine there.</summary>
            internal bool IsYours;
        }

        /// <summary>A crate, remains, a casualty or a wreck.</summary>
        internal sealed class Thing
        {
            /// <summary>`cargo` of a crate, `remains`, `casualty` or `wreck`.</summary>
            internal string What = string.Empty;
            internal int M;
            internal string Dir = string.Empty;
            /// <summary>For the orders that pick it up or break it up, or null.</summary>
            internal int? Number;
            /// <summary>It was seen once, and is not in sight now.</summary>
            internal bool IsRemembered;
        }

        internal sealed class LogLine
        {
            internal long? AtIc;
            internal string Text = string.Empty;
        }

        internal Rig RigOf(int slot) => Rigs.FirstOrDefault(rig => rig.Slot == slot);
        internal Row RowOf(string target) => Rows.FirstOrDefault(row => row.Target == target);
        /// <summary>The reading under the addressed rig: the pocket before the field.</summary>
        internal Row Here => Rows.FirstOrDefault(row => row.IsHere && !row.IsField) ?? Rows.FirstOrDefault(row => row.IsHere);

        /// <summary>A pocket is so many cells wide, and its own cell is two in from its south-west corner.</summary>
        private const int PocketCells = 4;
        /// <summary>A rig stands in a field as near as this to its middle.</summary>
        private const int FieldMetres = 40;

        private static int PocketOf(int cell) => (int)Math.Floor(cell / (double)PocketCells);

        /// <summary>
        /// Whether a rig on this cell works the pocket whose own cell that is. The pocket is 4 by 4 cells, and the server drills it from each of them, also
        /// where the distance to its own cell reads 20 m.
        /// </summary>
        internal static bool IsOn((int X, int Y) rig, (int X, int Y) pocket) => PocketOf(rig.X) == PocketOf(pocket.X) && PocketOf(rig.Y) == PocketOf(pocket.Y);

        private TacSimSiteView(JsonNode frame)
        {
            var site = frame["site"];
            if (!site.IsObject)
            {
                Refused = Said(frame, "title") ?? string.Empty;
                return;
            }
            Site = site.Str("site", string.Empty);
            IsWhole = site.Str("view") == "site";
            Family = site.Str("family_word", string.Empty);
            Families = Words(site["families"]) ?? Array.Empty<string>();
            IsTrial = site.Bool("echoes");
            RoomT = Number(site["hold"]["room_t"]);
            Addressed = Number(site["addressed"]);
            Rigs = Each(site["rigs"], RigOf);
            NoReadings = Said(site, "no_readings");
            Presence = Said(site, "presence_line");
            OtherRigs = Said(site, "other_rigs");
            Claims = Each(site["claims"], row => new Claim { Letter = row.Str("letter", string.Empty), Holder = row.Str("holder", string.Empty), State = row.Str("state", string.Empty), IsYours = row.Bool("yours") });
            ReadBlocks = Words(site["read_blocks"]);
            OnGround = Each(site["ground"], row => new Thing { What = row.Str("what", string.Empty), M = row.Int("m"), Dir = row.Str("dir", string.Empty), Number = Number(row["number"]), IsRemembered = row.Bool("remembered") });
            // An older server sent the lines as they are.
            Log = Each(site["log"], row => row.IsObject ? new LogLine { AtIc = Whole(row["at_ic"]), Text = row.Str("text", string.Empty) } : new LogLine { Text = row.AsString(string.Empty) })
                .Where(line => line.Text.Length > 0).ToList();
            var stands = IsWhole || Addressed == null ? null : RigOf(Addressed.Value)?.Cell;
            string label = site.Str("family", string.Empty);
            Rows = Each(site["readings"], row => RowOf(row, label, stands)).Where(row => row.Target.Length > 0)
                .OrderBy(row => row.M).ThenBy(row => row.Target, StringComparer.Ordinal).ToList();
        }

        /// <summary>Null of something that is no frame.</summary>
        internal static TacSimSiteView Read(JsonNode frame) => frame != null && frame.IsObject ? new TacSimSiteView(frame) : null;

        private static Rig RigOf(JsonNode row)
        {
            JsonNode run = row["run"], plan = row["plan"];
            return new Rig
            {
                Slot = row.Int("slot"), Mark = row.Str("mark", string.Empty), Cell = CellOf(row["cell"]),
                ChargePct = Number(row["charge_pct"]) is { } charge ? Math.Min(100, Math.Max(0, charge)) : (int?)null,
                HopperKg = Whole(row["hopper_kg"]) is { } kg ? Math.Max(0L, kg) : (long?)null, CapacityKg = Whole(row["hopper_capacity_kg"]),
                Queued = Said(row, "queued"), Doing = TacSimRigDoing.Read(row),
                Run = !run.IsObject ? null : new Run { Addr = run.Str("addr", string.Empty), Ore = run.Str("ore", string.Empty), K = run.Int("k"), Cycles = run.Int("cycles"), IsStopping = run.Bool("stop"), IsCore = run.Bool("blind") },
                Plan = !plan.IsObject ? null : new Plan
                {
                    No = plan.Int("no"), Step = plan.Int("step"), Steps = plan.Int("steps"), State = plan.Str("state", string.Empty), Text = plan.Str("text", string.Empty),
                    Next = Words(plan["next"]) ?? Array.Empty<string>(), DeadlineIc = Whole(plan["deadline_ic"]), End = Said(plan, "end"),
                },
                TellsOres = row.ContainsKey("ores"), Ores = Words(row["ores"]),
                Ask = TacSimCoreAsk.Read(row["ask"]), Find = TacSimCoreFind.Read(row["find"]), Core = TacSimCoreTold.Read(row["core"]),
                Contents = TacSimHopperRow.Read(row["contents"]), WorthCr = Whole(row["hopper_worth_cr"]), HomeIc = Whole(row["home_ic"]), TellsHome = row.ContainsKey("home_ic"),
            };
        }

        private static Row RowOf(JsonNode row, string label, (int X, int Y)? rig)
        {
            string target = row.Str("target", string.Empty);
            bool isField = !TacSimSiteReading.IsPocket(target);
            var echo = TacSimEcho.Read(row);
            var cell = CellOf(row["cell"]);
            int m = row.Int("m");
            return new Row
            {
                Target = target, Family = row.Str("family", string.Empty), Words = echo?.Words ?? WithoutNames(row.Str("text", string.Empty), target, label), M = m, Dir = row.Str("dir", string.Empty),
                Cell = cell, Echo = echo, Grade = row.Str("grade", string.Empty), GradeLow = row.Str("grade_low", string.Empty), IsField = isField, IsWorkedOut = row.Bool("worked_out"),
                IsHere = rig != null && (isField ? m <= FieldMetres : cell != null && IsOn(rig.Value, cell.Value)),
            };
        }

        /// <summary>`C-NW rich metals (9–16 pockets)` without the place and the ore, which stand beside it.</summary>
        private static string WithoutNames(string text, string target, string label)
        {
            if (target.Length > 0 && text.StartsWith(target + " ", StringComparison.Ordinal)) text = text.Substring(target.Length + 1);
            int at = label.Length == 0 ? -1 : text.IndexOf(" " + label, StringComparison.Ordinal);
            return (at < 0 ? text : text.Remove(at, label.Length + 1)).Trim();
        }

        private static IReadOnlyList<T> Each<T>(JsonNode rows, Func<JsonNode, T> read) => rows.AsArray()?.Select(read).ToList() ?? (IReadOnlyList<T>)Array.Empty<T>();
        private static IReadOnlyList<string> Words(JsonNode rows) => rows.AsArray()?.Select(row => row.AsString(string.Empty)).Where(word => word.Length > 0).ToList();
        private static int? Number(JsonNode value) => value.IsNumber ? value.AsInt() : (int?)null;
        private static long? Whole(JsonNode value) => value.IsNumber ? value.AsLong() : (long?)null;
        private static string Said(JsonNode of, string key) => of.Str(key, string.Empty).Trim() is { Length: > 0 } words ? words : null;
        private static (int X, int Y)? CellOf(JsonNode cell) => cell.AsArray() is { Count: >= 2 } at ? (at[0].AsInt(), at[1].AsInt()) : ((int, int)?)null;

        /// <summary>
        /// What the last core of this rig told, or null. An older server has it in the log alone, and there it is the newest line of a core at that hole.
        /// </summary>
        internal TacSimCoreTold CoreOf(Rig rig, TacSimCoreAsk ask)
        {
            if (rig?.Core != null || ask == null || rig?.Slot != Addressed) return rig?.Core;
            string head = string.Format(CultureInfo.InvariantCulture, "Rig {0} cored {1}:", rig.Slot, ask.Addr);
            return Log.LastOrDefault(line => line.Text.StartsWith(head, StringComparison.Ordinal)) is { } told ? TacSimCoreTold.Of(ask.Addr, told.Text) : null;
        }
    }
}
