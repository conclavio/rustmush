using System;
using System.Collections.Generic;
using System.Linq;

namespace TacSim.World
{
    /// <summary>What the card of a rig is about. The first that is true counts, in this order.</summary>
    internal enum TacSimGroundKind { NoMap, Away, Plan, Parking, ComingIn, InBay, Run, Busy, Stuck, HopperFull, HoldFull, OnReading, Elsewhere }

    /// <summary>What slot 3 would do where the rig stands.</summary>
    internal enum TacSimDrillAct { Cycle, Core }

    /// <summary>The room that an act of the drill needs, in whole tonnes, and what there is. Unknown never takes anything away.</summary>
    internal readonly struct TacSimDrillRoom
    {
        internal readonly TacSimDrillAct Act;
        internal readonly int NeedsT;
        internal readonly int? HopperT, HoldT;
        /// <summary>The server said that the hopper takes no more. It counts the volume too, which this client does not see.</summary>
        private readonly bool _saidFull;

        internal TacSimDrillRoom(TacSimDrillAct act, int needsT, int? hopperT, int? holdT, bool saidFull) => (Act, NeedsT, HopperT, HoldT, _saidFull) = (act, needsT, hopperT, holdT, saidFull);

        internal bool IsHopperShort => _saidFull || HopperT < NeedsT;
        internal bool IsHoldShort => HoldT < NeedsT;
    }

    /// <summary>
    /// The one answer to what stands on the ground: pure, out of the map, the rig board and the clock. The card of the rig draws it, and the line of what
    /// goes on and the slots ask it, so no two parts say different things of one rig.
    /// </summary>
    internal sealed class TacSimGroundState
    {
        /// <summary>A line of the card.</summary>
        internal readonly struct Line
        {
            internal readonly string Words;
            /// <summary>It is about the quest, so the diamond stands before it.</summary>
            internal readonly bool IsOfQuest;
            internal Line(string words, bool isOfQuest = false) => (Words, IsOfQuest) = (words, isOfQuest);
        }

        /// <summary>All that the state is worked out from.</summary>
        internal struct Input
        {
            /// <summary>The newest map around a rig, or null before the first one, and why the newest answer has none.</summary>
            internal TacSimSiteView Site;
            internal string Refused;
            /// <summary>The picked rig.</summary>
            internal int Slot;
            internal TacSimRigBoard Board;
            /// <summary>Where `port.operations` has the rig: `bay`, `ground`, `away` or empty.</summary>
            internal string Place;
            /// <summary>The ship, by its name, or empty.</summary>
            internal string Ship;
            /// <summary>The ore that the step of the quest needs, as `carbon`, or empty.</summary>
            internal string QuestFamily;
            internal long NowUtc;
            /// <summary>The second of the game at which the connection was lost, while it is. Times stand still then.</summary>
            internal double? StillAt;
        }

        internal const string AskingForMap = "Asking for the map.";
        /// <summary>The acts of the card, by the ids that they have on the desk of the ground.</summary>
        internal const string PlanAct = "plan:open", ClearAct = "plan:clear", StopAct = "rig:stop", DumpAct = "rig:dump", MoreAct = "rig:more";

        internal TacSimGroundKind Kind { get; private set; }
        internal TacSimGroundWords.RigNow Rig { get; private set; }
        /// <summary>The small word over the title, and what stands at the right of it: a time that is left, `0:09 left`, or the end of a plan.</summary>
        internal string Kicker { get; private set; } = string.Empty;
        internal string Aside { get; private set; } = string.Empty;
        internal string Title { get; private set; } = string.Empty;
        internal IReadOnlyList<Line> Lines { get; private set; } = Array.Empty<Line>();
        /// <summary>The ores of the pocket, as pills, in the order of the server. One ore has none: its name stands in the title.</summary>
        internal IReadOnlyList<string> Ores { get; private set; } = Array.Empty<string>();
        /// <summary>The line of a plan that has ended, which stands under the state with its own button, or null.</summary>
        internal string EndedPlan { get; private set; }
        /// <summary>Which acts the card has now. Whether one is on is for the act itself to say.</summary>
        internal IReadOnlyList<string> Acts { get; private set; } = Array.Empty<string>();
        /// <summary>The reading under the rig, or null.</summary>
        internal TacSimSiteView.Row Here { get; private set; }
        /// <summary>The map is older than a refusal, or nobody answered yet.</summary>
        internal bool IsOld { get; private set; }

        private static string S(int slot) => $"Rig {slot}";

        /// <summary>What slot 3 would do there: one core at the trial site and in a pocket that nobody of this player has read, else a run.</summary>
        internal static TacSimDrillAct NextDrill(TacSimSiteView site, TacSimSiteView.Rig rig) =>
            site != null && (site.IsTrial || rig?.Cell != null && rig.TellsOres && rig.Ores == null) ? TacSimDrillAct.Core : TacSimDrillAct.Cycle;

        /// <summary>A core asks for its whole room before it starts. A cycle of a pocket takes what is left there, so only less than a tonne stops it for sure.</summary>
        internal static TacSimDrillRoom RoomFor(TacSimDrillAct act, TacSimSiteView site, TacSimSiteView.Rig rig, TacSimCoreAsk ask = null) =>
            new TacSimDrillRoom(act, act == TacSimDrillAct.Core ? CoreT(site?.IsTrial == true) : 1, rig?.HopperRoomT, site?.RoomT, ask?.Full != null);

        /// <summary>A core from unread ground, and a plan, need the room of the richest cycle.</summary>
        internal static int CoreT(bool isTrial) => isTrial ? TacSimReference.Constant("core_room_t") : TacSimReference.At("tools", "drill", "yield_t").AsObject().Values.Max(yield => yield.AsInt());

        internal static TacSimGroundState Of(Input of)
        {
            var it = new TacSimGroundState { Rig = new TacSimGroundWords.RigNow(of.Slot, of.Site, of.Board, of.Place), IsOld = of.Refused != null };
            if (of.Site == null) return it.Says(TacSimGroundKind.NoMap, "The ground", string.IsNullOrEmpty(of.Refused) ? AskingForMap : of.Refused);
            it.Here = of.Site.Addressed == of.Slot ? of.Site.Here : null;
            it.Draw(of);
            return it;
        }

        private TacSimGroundState Says(TacSimGroundKind kind, string kicker, string title, params Line[] lines)
        {
            (Kind, Kicker, Title, Lines) = (kind, kicker, title, lines.Where(line => !string.IsNullOrEmpty(line.Words)).ToList());
            return this;
        }

        private void Draw(Input of)
        {
            var (site, rig, row) = (of.Site, Rig, Rig.Row);
            double? now = of.StillAt ?? of.Board?.Clock.Now;
            string left = rig.Doing?.TimeLeft(now) ?? string.Empty;
            string onGround = "On the ground";
            if (rig.IsAway || !rig.IsKnown)
            {
                Says(TacSimGroundKind.Away, rig.IsAway ? "Away" : onGround, rig.IsAway ? $"{S(of.Slot)} is not on this site." : $"Nobody has said where rig {of.Slot} is.");
                return;
            }
            if (rig.WorksPlan)
            {
                var plan = rig.Plan;
                bool parks = plan?.IsParking == true;
                string until = TacSimGroundWords.Hour(plan?.DeadlineIc, now, of.NowUtc);
                string then = !parks && plan?.Next.Count > 1 ? $"then {plan.Next[1]}" : null;
                string act = TacSimGroundWords.Act(rig);
                Says(parks ? TacSimGroundKind.Parking : TacSimGroundKind.Plan, "The plan works the rig", plan == null || plan.Text.Length == 0 ? $"{S(of.Slot)} works a plan." : plan.Text,
                    new Line(then), new Line(act.Length == 0 ? null : left.Length == 0 ? act : $"{act}, {left}"));
                Aside = until == null ? string.Empty : $"until {until}";
                Acts = new[] { ClearAct, StopAct, DumpAct };
                return;
            }
            if (rig.Doing?.Kind is "recover" or "unload" or "launch")
            {
                string takes = row?.Queued == null || rig.Doing.Kind != "recover" || TacSimIcRate.IsStopped ? null : $"Unloading takes {TacSimGroundWords.Real(TacSimReference.Constant("unload_ic_secs"))}.";
                Says(TacSimGroundKind.ComingIn, rig.Doing.Kind == "launch" ? "Going out" : "Coming home", rig.Doing.Words, new Line(rig.Doing.Kind == "recover" ? row?.Queued : null), new Line(takes));
                Aside = left;
                return;
            }
            if (!rig.IsOut && rig.Doing == null)
            {
                bool isKnown = rig.IsInBay;
                Says(TacSimGroundKind.InBay, isKnown ? "In the bay" : onGround, !isKnown ? $"Nobody has said where rig {of.Slot} is." : rig.UnloadsNext ? "Unloads next" : "Ready to launch",
                    new Line($"Charge {TacSimGroundWords.Charge(row?.ChargePct).Words.Replace("charge ", string.Empty)}"), new Line($"Hopper {TacSimGroundWords.Hopper(row)}"));
                Acts = isKnown ? new[] { PlanAct, MoreAct } : Array.Empty<string>();
                Ends(row);
                return;
            }
            if (rig.IsRun)
            {
                var (run, doing) = (rig.Run, rig.Doing);
                string ore = run?.Ore is { Length: > 0 } told ? told : doing.RunOre;
                string title = $"{(ore.Length > 0 ? TacSimGroundWords.Capital(ore) : "Ore")}{(run?.Addr.Length > 0 ? $" at {run.Addr}" : string.Empty)}{(doing.Cycles > 0 ? $" · cycle {doing.Cycle} of {doing.Cycles}" : string.Empty)}";
                string needs = TacSimGroundWords.Ore(of.QuestFamily);
                bool isWrong = needs.Length > 0 && ore.Length > 0 && ore != needs;
                Says(TacSimGroundKind.Run, "The run", title, new Line(run?.IsStopping == true ? "It stops after this cycle." : null),
                    new Line(isWrong ? $"The run drills {ore}. The step needs {needs}." : null, isOfQuest: true), new Line("When the run is over the rig waits here. Bring it in to unload."));
                Aside = left;
                Acts = new[] { StopAct, PlanAct, DumpAct, MoreAct };
                return;
            }
            if (rig.Doing != null)
            {
                // Without a cell it can still be on the ramp.
                Says(TacSimGroundKind.Busy, row?.Cell == null ? "Out" : onGround, TacSimGroundWords.Act(rig));
                Aside = left;
                Acts = new[] { PlanAct, DumpAct, MoreAct };
                return;
            }
            Ends(row);
            if (rig.IsStuck)
            {
                Says(TacSimGroundKind.Stuck, "Parked", $"{S(of.Slot)} cannot come in by itself.", new Line(site.Addressed == of.Slot ? site.Log.LastOrDefault()?.Text : null));
                Acts = new[] { MoreAct };
                return;
            }
            Acts = new[] { PlanAct, DumpAct, MoreAct };
            var home = HomeLines(rig, now, of.NowUtc);
            var room = RoomFor(NextDrill(site, row), site, row, rig.Ask);
            if (room.IsHopperShort || room.IsHoldShort)
            {
                bool isHopper = room.IsHopperShort;
                int? leftT = isHopper ? room.HopperT : room.HoldT;
                string title = leftT > 0 && leftT < room.NeedsT ? $"The {(isHopper ? "hopper" : "hold")} has {leftT} t of room. A core needs {room.NeedsT} t." : $"The {(isHopper ? "hopper" : "hold")} is full";
                // The server can count a hopper as full by its volume.
                string why = !isHopper ? leftT > 0 ? null : TacSimGroundWords.HoldHasNoRoom(of.Ship) : rig.Ask?.Full != null && !(room.HopperT < room.NeedsT) ? rig.Ask.Full : TacSimGroundWords.Hopper(row);
                Says(isHopper ? TacSimGroundKind.HopperFull : TacSimGroundKind.HoldFull, onGround, title, home.Prepend(new Line(why)).ToArray());
                return;
            }
            string square = row?.Cell is { } cell ? $"At square ({cell.X}, {cell.Y})" : "On the ground";
            bool isRead = Here != null || row?.Ores != null;
            Ores = !site.IsTrial && row?.Ores?.Count > 1 ? row.Ores : Array.Empty<string>();
            string only = Ores.Count == 0 && row?.Ores?.Count == 1 ? $", {TacSimGroundWords.Ore(row.Ores[0])}" : string.Empty;
            string barren = row?.Ores?.Count == 0 && Here?.IsField != false ? "Your reading of this pocket is barren." : null;
            string unread = row?.TellsOres == true && row.Ores == null ? "No reading here. A core tells what the pocket has." : null;
            Says(isRead ? TacSimGroundKind.OnReading : TacSimGroundKind.Elsewhere, onGround, Here != null ? At(Here) : square + only, home.Prepend(new Line(barren ?? unread)).ToArray());
        }

        /// <summary>`At J45, fair metals`, `At N241, strong metallic, deep`, `In field C-NW, rich metals (9–16 pockets)`.</summary>
        private static string At(TacSimSiteView.Row row)
        {
            string what = row.IsWorkedOut ? "worked out" : row.Echo != null ? row.Words : WithOre(row.Words, row.Family);
            return $"{(row.IsField ? "In field" : "At")} {row.Target}{(what.Length > 0 ? $", {what}" : string.Empty)}";
        }

        private static string WithOre(string words, string family)
        {
            int at = words.IndexOf(" (", StringComparison.Ordinal);
            return at < 0 ? $"{words} {family}".Trim() : words.Insert(at, $" {family}");
        }

        /// <summary>An ended plan is no state: it stays on the rig until the next one, so it stands under whatever the rig does then.</summary>
        private void Ends(TacSimSiteView.Rig row) => EndedPlan = row?.Plan?.HasEnded == true ? row.Plan.Text : null;

        /// <summary>When the rig comes home by itself. A question that is open holds it for longer, and the next scan or sounding ends that.</summary>
        /// <param name="isShort">Without how long that is, for a place that has one line for both.</param>
        internal static IEnumerable<Line> HomeLines(TacSimGroundWords.RigNow rig, double? nowIc, long nowUtc, bool isShort = false)
        {
            if (TacSimIcRate.IsStopped) yield break;
            string hour = TacSimGroundWords.Hour(rig.HomeIc, nowIc, nowUtc);
            string day = TacSimGroundWords.Span(TacSimGroundWords.IdleIcSecs);
            if (hour == null)
            {
                // An older server does not say it, and at the trial site the rule depends on the last core.
                if (rig.Row?.TellsHome != true && !rig.IsTrial) yield return new Line($"With no order the rig comes home by itself after {day}.");
                yield break;
            }
            double left = rig.HomeIc.Value - nowIc.Value;
            if (left <= 0.0) yield return new Line("With no order the rig comes home by itself now.");
            else if (rig.Ask == null) yield return new Line($"With no order the rig comes home by itself in {TacSimGroundWords.Span(left)}, at {hour}.");
            else yield return new Line(isShort ? $"It waits until {hour}." : $"It waits for your answer until {hour}, for {TacSimGroundWords.Span(left)}.");
            if (rig.Ask != null && left > TacSimGroundWords.IdleIcSecs) yield return new Line($"{TacSimGroundWords.ShortensTheWait}{day}.");
        }
    }
}
