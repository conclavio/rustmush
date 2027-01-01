using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// The acts of the picked rig. Each is formed here and nowhere else, with its one id, so a key, a slot and a button on a card are the same act: they send
    /// the same line once, and all read `Sent`. An act that the rule of the server takes away is off and keeps its name; why stands once, on the line of
    /// what goes on.
    /// </summary>
    internal sealed partial class TacSimGround
    {
        internal const string ScanId = "rig:scan", SoundId = "rig:sound", QuietId = "rig:sound-quiet", MineId = "rig:mine", DeeperId = "rig:deeper", LeaveId = "rig:leave", AskId = "rig:ask", ClaimsId = "rig:claims",
            UnloadId = "rig:unload", HomeId = "rig:recover", LaunchId = "rig:launch", DriveId = "rig:drive:", PostureId = "rig:posture", PickId = "rig:pick:", CameraId = "rig:camera", BackId = "rig:back", CloseId = "rig:close", FilePlanId = "plan:file", StepButtonId = "quest:step";

        /// <summary>One desk for every act of the screen.</summary>
        internal TacSimKitDesk Acts { get; }
        /// <summary>What the server said against an act, whole, until the next press.</summary>
        internal TacSimActRefusals Refusals { get; }

        private void Send(string line)
        {
            string id = Acts.Pressing ?? string.Empty;
            _went = (id, Slot, RigNow(Slot).Ask?.Yes);
            Refusals.Went(id, line);
            _hud.SendCommand(line);
        }

        /// <summary>The last order of the screen: its act, the rig, and the question that stood there then.</summary>
        private (string Id, int Slot, string Yes) _went;

        /// <summary>The act that the server refused, or null. It holds until the next press.</summary>
        internal string RefusedId => _went.Id != null && _went.Slot == Slot && Refusals.Of(_went.Id) != null ? _went.Id : null;
        /// <summary>What the server said against the next core. It is about that question alone, so it goes with the frame that has another one.</summary>
        internal string DrillRefusal => RefusedId == DeeperId && RigNow(Slot).Ask?.Yes == _went.Yes ? Refusals.Of(DeeperId) : null;

        private string Tv(string rest) => $"+tv/{Slot} {rest}";

        /// <summary>The server has said something of this rig: what was sent to it has been read.</summary>
        internal void HearStatus(int slot)
        {
            if (slot != Slot) return;
            foreach (string id in new[] { ScanId, SoundId, QuietId, MineId, DeeperId, UnloadId, HomeId, LaunchId, TacSimGroundState.StopAct, TacSimGroundState.DumpAct, TacSimGroundState.ClearAct, FilePlanId, TowId, ReleaseId, LoadId, StepButtonId }) Acts.WasRead(id);
            foreach (var row in Site?.Rows ?? Array.Empty<TacSimSiteView.Row>()) Acts.WasRead(DriveId + row.Target);
            foreach (var thing in Site?.OnGround ?? Array.Empty<TacSimSiteView.Thing>())
                if (thing.Number is { } number)
                {
                    Acts.WasRead($"{PickUpId}{number}");
                    Acts.WasRead($"{ScrapId}{number}");
                }
            Touch();
        }

        // ---- Why one is off ---------------------------------------------------------------------------------

        /// <summary>The ship has a clearance and the rig is in the bay, so the ramp is up.</summary>
        private string WhyTheRampIsUp => RigNow(Slot).IsInBay && _hud.Trade is { } trade && trade.HasActiveVoyage ? TacSimGroundWords.Cleared(ShipName, trade.VoyageDestination) : null;

        /// <summary>What the rules of the rig board say against an order: a rig does one thing at a time, and an open field holds most of it.</summary>
        private string WhyHeld(string order) => Board?.Refuses(order) != null ? TacSimGroundWords.Holds(RigNow(Slot)) : Board?.FieldRefuses(order)?.Line;

        private string WhyAway => RigNow(Slot).IsAway ? $"Rig {Slot} is not on this site." : null;

        /// <summary>Without any map the client does not know what it would order.</summary>
        internal string WhyBlind => Site != null ? null : string.IsNullOrEmpty(Refused) ? TacSimGroundState.AskingForMap : Refused;

        /// <summary>Why the picked rig cannot drive to a place that the player points at, on the map or on the ground, or null. What the rig does now is asked by the gate of every order.</summary>
        internal string WhyNoDrive => First(WhyBlind, WhyAway, WhyTheRampIsUp);

        private static string First(params string[] reasons) => reasons.FirstOrDefault(reason => !string.IsNullOrEmpty(reason));

        private TacSimAct Act(string id, string label, string rest, string why = null, string names = null, TacSimKitKind kind = TacSimKitKind.Normal, string asks = null)
        {
            string order = Tv(rest);
            why = First(WhyBlind, WhyAway, WhyHeld(order), why);
            var act = new TacSimAct { Id = id, Label = label, Command = why == null ? order : null, Reason = why, GoesOnce = true, Names = why == null ? names : null, Kind = kind, IsOfQuest = id == StepId };
            if (asks != null) act.Asks = asks;
            return act;
        }

        private TacSimAct Here(string id, string label, Action press, string why = null) => new TacSimAct { Id = id, Label = label, Local = why == null ? press : null, Reason = why, IsOfQuest = id == StepId };

        // ---- The acts ----------------------------------------------------------------------------------------

        /// <summary>From the bay too: the rig goes down the ramp first.</summary>
        internal TacSimAct Scan => Act(ScanId, "Scan", "scan go", WhyTheRampIsUp);
        internal TacSimAct Sound => Act(SoundId, "Sound", "sound go", WhyTheRampIsUp);
        internal TacSimAct SoundQuietly => Act(QuietId, "quietly", "sound quiet go", WhyTheRampIsUp);

        private TacSimDrillRoom Room => TacSimGroundState.RoomFor(TacSimGroundState.NextDrill(Site, Rig), Site, Rig, RigNow(Slot).Ask);
        /// <summary>The tonnes that are free for the drill, when they are fewer than a cycle can bring. The server takes the run, and it brings what fits.</summary>
        internal int? LittleRoomT => Math.Min(Room.HopperT ?? int.MaxValue, Room.HoldT ?? int.MaxValue) is var least && least < TacSimGroundState.CoreT(false) ? least : (int?)null;

        /// <summary>A core at the trial site, and in any pocket that this player has not read. Else a run.</summary>
        internal bool IsCore => TacSimGroundState.NextDrill(Site, Rig) == TacSimDrillAct.Core;

        /// <summary>Slot 3 without a question. The ore always goes out by name. A claim never takes it away: the server lets some mine there who do not hold it.</summary>
        internal TacSimAct Mine
        {
            get
            {
                var (rig, now, room) = (Rig, RigNow(Slot), Room);
                string ore = IsCore ? Tab.Length > 0 ? Tab : null : Ore, at = State.Here is { IsField: false } here ? here.Target : null;
                string sentence = !room.IsHopperShort && !room.IsHoldShort ? null
                    : IsCore && Site?.IsTrial != true ? $"{room.NeedsT} t of room needed to core an unread pocket; the hopper or the hold has less."
                    : room.IsHopperShort ? now.Ask?.Full ?? $"The hopper has less than {room.NeedsT} t of room. Bring the rig in first." : TacSimGroundWords.HoldHasNoRoom(ShipName);
                string why = now.IsInBay ? $"Rig {Slot} is in the bay. It drills only on a pocket."
                    : State.Here?.IsWorkedOut == true ? $"{at} is worked out."
                    : rig?.ChargePct == 0 ? "The charge is 0%. The drill needs some."
                    : rig?.Ores?.Count == 0 ? $"Your reading{(at == null ? " here" : $" of {at}")} is barren: nothing to mine here."
                    : sentence ?? (ore == null ? "Pick an ore." : null);
                // While it drills the slot has the name of what it drills, whichever tab is open.
                string words = now.IsRun && now.Doing.RunOre.Length > 0 ? now.Doing.RunOre : ore == null ? string.Empty : TacSimGroundWords.Ore(ore);
                return Act(MineId, now.IsCore || IsCore && !now.IsRun ? "Core" : $"Mine {words}".TrimEnd(), $"mine {ore} go", why);
            }
        }

        /// <summary>The next core of the same hole, by the line of the server, byte for byte. Null without a question. It has one press: the risk stands beside it.</summary>
        internal TacSimAct Deeper
        {
            get
            {
                if (RigNow(Slot).Ask is not { } ask) return null;
                string why = First(ask.Yes.Length > 0 ? WhyHeld(ask.Yes) : ask.Full ?? ask.Question,
                    Site?.RoomT < TacSimGroundState.CoreT(isTrial: true) ? TacSimGroundWords.HoldHasNoRoom(ShipName) : null);
                return new TacSimAct { Id = DeeperId, Label = "Go deeper", Command = why == null ? ask.Yes : null, Reason = why, GoesOnce = true };
            }
        }

        /// <summary>`82%` or `up to 82%`, and null where no percent holds: after somebody else has drilled there, and while the drill is cool.</summary>
        internal string Risk => RigNow(Slot).Ask is { } ask && ask.CrushPct > 0 && (ask.Yes.Length > 0 || ask.Full != null) ? $"{(ask.IsUpTo ? "up to " : string.Empty)}{ask.CrushPct}%" : null;

        /// <summary>The ore that the next core of the hole brings, as `metals`, or null while nobody can say. It is that of the order of the server, and not that of the open tab.</summary>
        internal string HoleGives
        {
            get
            {
                if (RigNow(Slot).Ask is not { } ask) return null;
                if (ask.Yes.Length > 0) return Site?.Families.FirstOrDefault(family => ask.Yes.StartsWith(Tv($"mine {family} at="), StringComparison.Ordinal));
                // With a full hopper there is a next core. After somebody else has drilled there, there is none.
                return ask.Full != null && Rig?.Ores?.Count == 1 ? Rig.Ores[0] : null;
            }
        }

        internal TacSimAct LeaveIt => Here(LeaveId, "Leave it", Leave);
        internal TacSimAct ShowTheQuestion => Here(AskId, "Show the question", ShowQuestion);
        /// <summary>A find of a core that left no question: it has been read.</summary>
        internal TacSimAct CloseFind => Here(CloseId, "Close", Leave);
        internal TacSimAct Claims => Here(ClaimsId, "Claims", _hud.OpenClaims);

        internal TacSimAct Unload => Act(UnloadId, "Unload", "unload go", !RigNow(Slot).IsInBay ? TacSimGroundWords.InTheBay : Rig?.HopperKg == 0L ? "the hopper is empty" : null);
        internal TacSimAct Home => Act(HomeId, "Bring the rig in", "recover go");
        internal TacSimAct Launch => Act(LaunchId, "Launch", "launch go", WhyTheRampIsUp);

        internal TacSimAct Dump
        {
            get
            {
                var rig = Rig;
                string load = rig?.HopperKg is { } kg ? $"{TacSimGroundWords.Tonnes(kg)} t" : null;
                string names = load == null ? "empties the hopper onto the site. It cannot be taken back."
                    : rig.WorthCr > 0 ? string.Format(CultureInfo.InvariantCulture, "{0}, about {1:#,0} cr. It cannot be taken back.", load, rig.WorthCr) : $"empties {load} onto the site. It cannot be taken back.";
                return Act(TacSimGroundState.DumpAct, "Dump the hopper", "dump go", rig?.HopperKg == 0L ? "the hopper is empty" : null, names, TacSimKitKind.Destructive, "Confirm dump");
            }
        }

        /// <summary>It ends the run after this cycle, and the cycle keeps its ore. So it has one press.</summary>
        internal TacSimAct Stop => Act(TacSimGroundState.StopAct, "Stop the run", "mine stop", RigNow(Slot).Run?.IsStopping == true ? "It stops after this cycle." : null, kind: TacSimKitKind.Destructive);

        internal TacSimAct PlanForm
        {
            get
            {
                var rig = RigNow(Slot);
                return Here(TacSimGroundState.PlanAct, "Plan", () => Plans = true, First(WhyBlind, rig.WorksPlan ? TacSimGroundWords.PlanHolds : null, WhyTheRampIsUp,
                    Site?.RoomT < TacSimGroundState.CoreT(isTrial: false) ? $"{TacSimGroundWords.HoldOf(ShipName)} has no unreserved room for another cycle; a plan would only park." : null));
            }
        }

        /// <summary>It clears a plan that works, and takes the line of one that has ended off the card.</summary>
        internal TacSimAct ClearPlan => Act(TacSimGroundState.ClearAct, State.EndedPlan != null ? "Close" : "Clear the plan", "plan clear", kind: State.EndedPlan != null ? TacSimKitKind.Normal : TacSimKitKind.Destructive);

        /// <summary>Null on the row where the rig stands, and on one that is worked out.</summary>
        internal TacSimAct DriveTo(TacSimSiteView.Row row) => row.IsHere || row.IsWorkedOut ? null : Act(DriveId + row.Target, "Drive", $"drive {row.Target} go", IsOfAnotherPick ? "The map is being read." : WhyTheRampIsUp);

        internal TacSimAct Posture(string posture) => new TacSimAct { Id = PostureId, Label = posture, Command = Tv($"posture {posture}"), GoesOnce = true, After = () => _hud.Overlays?.AskForRigsAgain() };

        /// <summary>It asks for the map around that rig, and sends no order.</summary>
        internal TacSimAct Pick(int slot) => Here(PickId + slot, $"Rig {slot}", () => Surface?.SelectRigSlot(slot), RigNow(slot).IsAway ? $"Rig {slot} is not on this site." : null);
        internal void PickTab(string family) => _hud.SendCommand($"surface:family:{family}");

        internal TacSimAct ToggleCamera => Here(CameraId, "Camera", () => _hud.SendCommand(Camera));
        /// <summary>It closes the view and sends nothing. The rigs go on with what they do.</summary>
        internal TacSimAct BackToTheShip => Here(BackId, "Back to the ship", () => _hud.SendCommand(LeaveGround));

        // ---- The step of the quest --------------------------------------------------------------------------

        /// <summary>The next step of the quest on this ground, or null: none, one that waits, or one that would lead away from a drill that asks.</summary>
        internal TacSimPadAct? Step
        {
            get
            {
                if (_hud.QuestJournal == null || AsksNow) return null;
                return _hud.QuestJournal.TryGetPadStep(out var step, out _) && step.Command.Length > 0 && !step.AtHelm ? step : (TacSimPadAct?)null;
            }
        }

        /// <summary>The ore that the quest still has to mine, or nothing.</summary>
        internal string NeedsOre => _hud.QuestJournal != null && _hud.QuestJournal.TryGetActiveSurfaceMiningStatus(out var quest) && quest.HasMineStep && !quest.MineDone ? quest.RecommendedFamily ?? string.Empty : string.Empty;

        /// <summary>
        /// The id of the act in sight that does the step, or null. That act has the diamond and keeps its look, and then no amber button stands anywhere.
        /// A step of another rig, and one to a row that is not in the open tab, have none.
        /// </summary>
        internal string StepId
        {
            get
            {
                if (!(Step is { } step) || !step.Command.StartsWith(Tv(string.Empty), StringComparison.Ordinal)) return null;
                switch (step.Step)
                {
                    case TacSimPadStep.Scan: return ScanId;
                    case TacSimPadStep.Sound: return SoundId;
                    case TacSimPadStep.Recover: return HomeId;
                    case TacSimPadStep.Mine: return RigNow(Slot).Ask == null && Ore != null && Ore == QuestFamily ? MineId : null;
                    case TacSimPadStep.Drive:
                        // The form of a plan covers the rows.
                        return IsOfAnotherPick || Plans ? null : Site?.Rows.Where(row => !row.IsHere && !row.IsWorkedOut && Tv($"drive {row.Target} go") == step.Command).Select(row => DriveId + row.Target).FirstOrDefault();
                    default: return null;
                }
            }
        }

        internal bool IsInSight(string actId) => actId != null && actId == StepId;

        /// <summary>The step as the one amber button, where no act in sight does it, or null.</summary>
        internal TacSimAct StepAct
        {
            get
            {
                if (!(Step is { } step) || StepId != null) return null;
                string why = Board?.Refuses(step.Command)?.Line is { } line ? line + "." : Board?.FieldRefuses(step.Command)?.Line;
                return new TacSimAct { Id = StepButtonId, Label = step.Said, Command = why == null ? step.Command : null, Reason = why, GoesOnce = true, Kind = TacSimKitKind.Quest, IsOfQuest = true };
            }
        }
    }
}
