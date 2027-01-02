using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Arena;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The steering acts of the list `More`, each against the lock.</summary>
    internal enum TacSimFightMove { Target, Face, FlankLeft, FlankRight, BreakOff, Angle, StopAndHold }

    /// <summary>
    /// The acts of a fight. Each is formed here and nowhere else, with its one id, so a key, a slot, a button, the palette and a press in the view are the same
    /// act: they send the same line and ask the same question. One that is off says why, and keeps its place.
    /// </summary>
    internal sealed partial class TacSimFight
    {
        internal const string StartupId = TacSimFightState.StartupId, GateId = TacSimFightState.GateId, NextId = TacSimFightState.NextId, PreviousId = "fight:previous", FireId = "fight:fire", VolleyId = "fight:volley", GunId = "fight:gun:",
            ScanId = "fight:scan", LockId = "fight:lock:", StopId = "fight:stop", ToId = "fight:to:", MoveId = "fight:move:", JammerId = "fight:jammer", ConcedeId = "fight:concede", AbortId = "fight:abort",
            CameraId = "fight:camera", OpticsId = "fight:optics", ExitId = "fight:exit", RuleLockId = "fight:rule:lock", RuleFireId = "fight:rule:fire", RulesClearId = "fight:rules:clear", RuleId = "fight:rule:",
            ProfileId = "fight:profile", PostureId = "fight:posture", WilcoId = "fight:wilco", NegativeId = "fight:negative", OrderId = "fight:order:";

        /// <summary>How long after an act an error of the server is taken to be about it.</summary>
        internal const float HearSeconds = 3f;

        /// <summary>One desk for every act of the screen. Nothing in a fight moves for a first press, so that an armed act holds no shot back.</summary>
        internal TacSimKitDesk Acts { get; }
        internal TacSimActRefusals Refusals { get; }

        /// <summary>The line of an act, for the one who sends it.</summary>
        internal event Action<string> OnVerb;
        internal event Action OnCamera, OnOptics;

        private (string Id, float At) _went;
        /// <summary>Which control asked about a neutral. It is the one that waits, and any of them is the answer.</summary>
        private string _askedBy;
        private (string Words, int Presses) _refusedLater;
        /// <summary>An act that another window or a press in the view gave while it was off. It is formed anew at each draw, so its reason is the one of now.</summary>
        private (Func<TacSimAct> Act, float At, int Presses)? _off;

        /// <summary>What the server refused, whole, until the next press of anything: at once as a line, or a moment later in a frame. Null for nothing.</summary>
        internal string Notice => (_went.Id != null ? Refusals.Of(_went.Id) : null) ?? (_refusedLater.Words is { Length: > 0 } words && _refusedLater.Presses == TacSimKitDesk.Presses ? words : null);

        /// <summary>Why the act that was given last is off, for a moment and only while that is so. It is the client's own word and no refusal. Null for nothing.</summary>
        internal string WhyOff => _off is { } off && off.Presses == TacSimKitDesk.Presses && Time.unscaledTime - off.At <= HearSeconds ? off.Act()?.Reason : null;

        private static bool IsShot(string id) => id == FireId || id == VolleyId || id.StartsWith(GunId, StringComparison.Ordinal);

        private void Send(string lines)
        {
            string id = Acts.Pressing ?? string.Empty;
            // One question for all that fire. What is pressed second goes out.
            if (IsShot(id) && Arena != null && !Arena.MayFireAtLock())
            {
                _askedBy = id;
                Touch();
                return;
            }
            if (IsShot(id)) _askedBy = null;
            _went = (id, Time.unscaledTime);
            Refusals.Went(id, lines);
            foreach (string line in lines.Split('\n')) OnVerb?.Invoke(line);
            Touch();
        }

        /// <summary>The sentence over the fire row while a neutral is asked about, or null.</summary>
        internal string NeutralAsks => _askedBy != null && Arena?.NeutralAskLeft != null && Frame?.Lock is { } one ? TacSimFightWords.IsNeutral(one.Name) : null;

        /// <summary>What the second press of the act does that waits for it, as a whole sentence, or null. It takes the line of alerts.</summary>
        internal string Asks
        {
            get
            {
                if (Frame == null) return null;
                foreach (var act in new[] { Exit, Concede, Abort }.Concat(Contacts.Select(Lock)))
                    if (Acts.IsArmed(act)) return act.Names;
                return null;
            }
        }

        /// <summary>What waits for its second press ends the player's part in the match, or the match.</summary>
        internal bool AsksToEnd => Frame != null && new[] { Exit, Concede, Abort }.Any(Acts.IsArmed);

        /// <summary>The act that an alert offers, by its id, or null.</summary>
        internal TacSimAct ActOf(string id) => id switch { StartupId => Startup, GateId => Gate, NextId => Next, _ => null };

        /// <summary>The machine drives to this place now.</summary>
        internal bool DrivesTo(TacSimFightMapData.Place place) => Frame?.Goal is { } goal && goal == place.Cell;

        // ---- Why one is off ----------------------------------------------------------------------------------

        private static string First(params string[] reasons) => reasons.FirstOrDefault(reason => !string.IsNullOrEmpty(reason));
        private string WhyWreck => Frame == null || Frame.IsWreck ? TacSimFightWords.OwnWreck : null;
        private TacSimFightFrame.Contact Target => Frame?.Lock;

        private string WhyNoTarget => Target == null ? TacSimFightWords.NoTarget : Target.IsWreck ? TacSimFightWords.IsWreck(Target.Name) : Target.Side == TacSimFightSide.Friend ? TacSimFightWords.IsFriend(Target.Name) : null;

        /// <summary>It never had any, or all that it had are shot off. Null while one is left.</summary>
        private string WhyNoGuns => State.Guns.Count == 0 && !(Frame?.Guns.Count > 0) ? TacSimFightWords.NoGuns : Frame?.Guns.Count == 0 ? TacSimFightWords.AllLost : null;

        private string WhyNoShot(TacSimGunNow gun) => First(State.WhyNoPower, gun?.Word == TacSimGunWord.Lost ? TacSimFightWords.WhyNot(gun, Frame) : null,
            WhyNoTarget, gun == null ? null : TacSimFightWords.WhyNot(gun, Frame));

        private TacSimAct Act(string id, string label, string command, string why = null, string names = null, string cap = null, string asks = null, TacSimKitKind kind = TacSimKitKind.Normal)
        {
            why = First(Frame == null ? TacSimFightWords.NotSeated : null, why);
            var act = new TacSimAct { Id = id, Label = label, Command = why == null ? command : null, Reason = why, Names = why == null ? names : null, Cap = cap, Kind = kind, IsKeyOff = KeysAreTaken };
            if (asks != null) act.Asks = asks;
            return act;
        }

        // ---- Guns --------------------------------------------------------------------------------------------

        private TacSimAct Shot(TacSimAct act)
        {
            if (act.Id == _askedBy) act.Waits = Arena?.NeutralAskLeft;
            return act;
        }

        /// <summary>A bare `FIRE` fires the main gun, by the rule of the server, and so does the space key. It is never on its way: the press stays as often as the finger wants.</summary>
        internal TacSimAct Fire => Shot(Act(FireId, "Fire", "fire", State.Guns.Count == 0 ? TacSimFightWords.NoGuns : First(State.WhyNoPower, WhyNoGuns, WhyNoShot(State.Main)), cap: "Space"));
        internal TacSimAct Volley => Shot(Act(VolleyId, "Volley", "fire all", State.Guns.Count == 0 ? TacSimFightWords.NoGuns : First(State.WhyNoPower, WhyNoGuns, WhyNoTarget, State.Guns.Any(gun => gun.CanFire) ? null : TacSimFightWords.NoGunNow), cap: "G"));

        /// <summary>The gun of a slot, from 1. Its key is the number of the slot, whatever else there is.</summary>
        internal TacSimAct Shoot(int number) => !(Gun(number) is { } gun) ? null
            : Shot(WithNumber(Act(GunId + gun.Id, TacSimFightWords.Gun(gun.Id), $"fire {gun.Id}", WhyNoShot(gun), cap: number.ToString(CultureInfo.InvariantCulture))));

        private TacSimAct WithNumber(TacSimAct act)
        {
            act.IsKeyOff |= NumbersRest;
            return act;
        }

        /// <summary>For a second after the fight has appeared the numbers do nothing.</summary>
        internal bool NumbersRest => Time.unscaledTime - _shownAt < KeysRest;

        internal TacSimAct Gate => Frame?.FireIsFree == false ? Act(GateId, "Free fire", "fire free", WhyNoGate, cap: "F") : Act(GateId, "Hold fire", "fire hold", WhyNoGate, cap: "F");
        private string WhyNoGate => First(WhyWreck, WhyNoGuns);

        internal TacSimAct Startup
        {
            get
            {
                var act = Act(StartupId, "Startup", "startup", WhyWreck, cap: "Z", kind: TacSimKitKind.Bright);
                act.Offered = Frame?.Power == TacSimFightPower.Off;
                act.GoesOnce = true;
                return act;
            }
        }

        // ---- Sensors -----------------------------------------------------------------------------------------

        internal TacSimAct Scan => Act(ScanId, "Scan", $"scan {Target?.Name}", First(WhyWreck, Target == null ? TacSimFightWords.NoTarget : Target.IsWreck ? TacSimFightWords.Is(Target) : null), cap: "N");
        internal TacSimAct Next => Step(NextId, "Next", 1);
        internal TacSimAct Previous => Step(PreviousId, "Previous", -1);
        private TacSimAct Step(string id, string label, int way) => Act(id, label, $"lock {TacSimContacts.Next(Frame, way)?.Name}", First(WhyWreck, TacSimContacts.WhyNoNext(Frame)), cap: way > 0 ? "Tab" : null, kind: way > 0 && Target == null ? TacSimKitKind.Leads : TacSimKitKind.Normal);

        internal TacSimAct Lock(string name) => TacSimContacts.Named(Frame, name) is { } one ? Lock(one) : Act(LockId + name, name, null, TacSimFightWords.NoTarget);

        /// <summary>
        /// Any contact that is no wreck. It asks first where a standing rule of the player would fire at whatever is locked, and this one is a friend or a neutral. A rule
        /// that this client sets fires at hostile ones alone, so only a typed one can do that.
        /// </summary>
        private TacSimAct Lock(TacSimFightFrame.Contact one)
        {
            bool wouldFire = Frame.FireIsFree != false && one.Side is TacSimFightSide.Friend or TacSimFightSide.Neutral && Frame.Rules.Any(rule => rule.Fires && rule.Aim == "lock");
            return Act(LockId + one.Name, one.Name, $"lock {one.Name}", First(WhyWreck, one.IsWreck ? TacSimFightWords.Is(one) : one.Id == Frame.LockId ? $"{one.Name} is locked." : null),
                names: wouldFire && Frame.FireIsFree != false ? TacSimFightWords.RuleWouldFire(one.Name) : null);
        }

        internal TacSimAct Jammer
        {
            get
            {
                bool isOn = Frame?.JammerOn == true;
                var act = Act(JammerId, isOn ? "Jammer off" : "Jammer on", isOn ? "emcon off" : "emcon on", First(WhyWreck, Frame?.JammerOn == null ? TacSimFightWords.NoJammer : null), cap: "M");
                act.Offered = Frame?.JammerOn != null;
                return act;
            }
        }

        // ---- The drive ---------------------------------------------------------------------------------------

        private string WhyNoDrive => State.WhyNoDrive;
        internal TacSimAct Stop => Act(StopId, "Stop", "speed 0", WhyNoDrive, cap: "X");

        internal TacSimAct DriveTo(string letter)
        {
            var place = Ground?.Places.FirstOrDefault(one => string.Equals(one.Letter, letter, StringComparison.OrdinalIgnoreCase));
            return Act(ToId + letter, letter, $"drive {place?.Letter ?? letter}", First(WhyNoDrive, place == null ? TacSimFightWords.AskingForMap : null));
        }

        internal TacSimAct DriveTo(int x, int y) => Act($"{ToId}{x},{y}", TacSimFightWords.Square((x, y)), string.Format(CultureInfo.InvariantCulture, "drive {0},{1}", x, y), First(WhyNoDrive, Ground == null ? TacSimFightWords.AskingForMap : null));

        private static int Turned(float degrees) => (Mathf.RoundToInt(degrees) % 360 + 360) % 360;

        internal TacSimAct Move(TacSimFightMove move)
        {
            string id = MoveId + move, needs = Target == null ? TacSimFightWords.NeedsTarget : null;
            if (move == TacSimFightMove.StopAndHold) return Act(id, "Stop and hold", Frame?.Guns.Count > 0 ? "speed 0\nfire hold" : "speed 0", State.WhyNoPower);
            if (move == TacSimFightMove.Target)
                return Act(id, "Drive to the target", Target?.Cell is { } cell ? string.Format(CultureInfo.InvariantCulture, "drive {0},{1}", cell.X, cell.Y) : null, First(WhyNoDrive, needs, Target?.Cell == null ? TacSimFightWords.NotOnMap : null));
            float bearing = Target?.BearingDeg ?? 0;
            // Away from it, or past it, is for one that could be a target.
            string noFoe = Target != null && (Target.IsWreck || Target.Side is TacSimFightSide.Friend or TacSimFightSide.Neutral) ? TacSimFightWords.Is(Target) : null;
            var (label, to, why) = move switch
            {
                TacSimFightMove.Face => ("Face", bearing, (string)null),
                TacSimFightMove.FlankLeft => ("Flank left", bearing - 45f, noFoe),
                TacSimFightMove.FlankRight => ("Flank right", bearing + 45f, noFoe),
                TacSimFightMove.BreakOff => ("Break off", bearing + 180f, noFoe),
                _ => ("Angle the armor", bearing + AngleOff(bearing, HeadingDeg ?? 0f), null),
            };
            return Act(id, label, string.Format(CultureInfo.InvariantCulture, "HEADING {0} QUIET", Turned(to)), First(WhyNoDrive, needs, Target?.BearingDeg == null ? TacSimFightWords.NotOnMap : null, why));
        }

        /// <summary>60° off the target, to the side that the hull is nearer to already. Which side is the stronger one is for the player to know.</summary>
        internal static float AngleOff(float bearing, float heading) => Mathf.Abs(Mathf.DeltaAngle(heading, bearing + 60f)) <= Mathf.Abs(Mathf.DeltaAngle(heading, bearing - 60f)) ? 60f : -60f;

        // ---- What is seen, and the way out -------------------------------------------------------------------

        internal TacSimAct Camera => new TacSimAct { Id = CameraId, Label = "Camera", Cap = "V", IsKeyOff = KeysAreTaken, Local = () => OnCamera?.Invoke() };
        internal TacSimAct Optics => new TacSimAct { Id = OpticsId, Label = "Optics", Cap = "Q", IsKeyOff = KeysAreTaken, Local = () => OnOptics?.Invoke() };

        /// <summary>
        /// It cannot be undone, so it asks, and says what follows by the place. In a field there is no pod to step out of. It has no key.
        /// </summary>
        internal TacSimAct Exit
        {
            get
            {
                string call = Frame?.Callsign, scored = Frame?.ShipSim?.Drill != null ? TacSimFightWords.NotScored : string.Empty;
                // No mind flies a wreck on.
                string names = State.Where != TacSimFightWhere.Bay ? Frame?.IsWreck == true ? TacSimFightWords.LeavesOthers : TacSimFightWords.LeavesCenter(call)
                    : (Frame?.ShipSim?.Others switch { true => TacSimFightWords.LeavesOthers, false => TacSimFightWords.LeavesAndEnds, _ => TacSimFightWords.Leaves(call) }) + scored;
                return Act(ExitId, "Exit", "exit", State.Where == TacSimFightWhere.Field ? TacSimFightWords.NotInField : null, names, kind: TacSimKitKind.Destructive);
            }
        }

        /// <summary>
        /// What becomes of the machine when the player leaves the game now. Aboard a ship the server takes whoever goes out of the pod, and ends the match of the last one.
        /// In the center the mind of the machine flies on and `BOARD` in the team room takes it back. In a field the server seats the pilot again by itself. No mind flies a wreck.
        /// </summary>
        internal string FateOfUnit => TacSimFightState.WhereIs(Frame, Room) switch
        {
            TacSimFightWhere.Center => Frame?.IsWreck == true ? TacSimFightWords.QuitsOthers : TacSimFightWords.QuitsToMind,
            TacSimFightWhere.Field => Frame?.IsWreck == true ? TacSimFightWords.OwnWreck : TacSimFightWords.QuitsField,
            _ => FateInBay,
        };

        private string FateInBay => Frame?.ShipSim?.Others switch { true => TacSimFightWords.QuitsOthers, false => TacSimFightWords.QuitsAndEnds, _ => TacSimFightWords.QuitsPod };

        /// <summary>Under `Exit`, while it stands at rest.</summary>
        internal string ExitMeans => State.Where == TacSimFightWhere.Bay && Frame?.ShipSim?.Others == false ? "ends it" : "for good";

        /// <summary>In the center for who leads the side, whoever flies with them and also out of a wreck. Aboard for every pilot.</summary>
        internal TacSimAct Concede => InSimulator(Act(ConcedeId, "Concede", "sim concede", names: TacSimFightWords.GivesUp(TacSimFightWords.Side(Frame?.Party)), asks: "Confirm concede", kind: TacSimKitKind.Destructive), State.Where == TacSimFightWhere.Bay || Frame?.Leads == true);
        internal TacSimAct Abort => InSimulator(Act(AbortId, "Abort the match", "sim abort", names: TacSimFightWords.EndsForAll, asks: "Confirm abort", kind: TacSimKitKind.Destructive), true);

        private TacSimAct InSimulator(TacSimAct act, bool isOffered)
        {
            act.Offered = isOffered && State.Where != TacSimFightWhere.Field;
            return act;
        }

        // ---- Rules and the mind ------------------------------------------------------------------------------

        private IReadOnlyList<TacSimFightFrame.Rule> Rules => Frame?.Rules ?? Array.Empty<TacSimFightFrame.Rule>();

        /// <summary>The slots of the core that no rule has, or null while nobody knows the core.</summary>
        internal int? FreeSlots => Frame?.Mind?.Core is { Length: > 0 } core && core != "0" && TacSimReference.At("cores")[core]["condition_slots"] is { IsNumber: true } slots ? Math.Max(0, slots.AsInt() - Rules.Count) : (int?)null;

        private string WhyNoSlots(int needs) => FreeSlots is { } free && free < needs ? TacSimFightWords.NeedsSlots(needs, free) : null;
        private static string Off(TacSimFightFrame.Rule rule) => $"MIND RULE {rule.Slot} OFF";

        internal TacSimAct RuleLock => Rules.FirstOrDefault(rule => rule.Locks) is { } rule
            ? Act(RuleLockId, "Remove the lock rule", Off(rule), WhyWreck, cap: "L")
            : Act(RuleLockId, "Lock by rule", "LOCK nearest WHEN nolock", First(WhyWreck, WhyNoSlots(1)), cap: "L");

        /// <summary>It sets the rule and nothing else: a player who holds fire goes on holding it, and the line of alerts says that the rules wait.</summary>
        internal TacSimAct RuleFire
        {
            get
            {
                var fires = Rules.Where(rule => rule.Fires).ToList();
                // `FIRE ALL OFF` takes the rules that hold fire as well, and each line counts against a limit of the arena.
                if (fires.Count > 0) return Act(RuleFireId, $"Remove {TacSimFightWords.Count(fires.Count, "fire rule")}", Rules.Any(rule => rule.Holds) ? string.Join("\n", fires.Select(Off)) : "FIRE ALL OFF", WhyWreck, cap: "Shift F");
                int needs = Frame?.Guns.Count ?? 0;
                return Act(RuleFireId, $"Fire by rule at {Percent}%", $"FIRE ALL WHEN odds >= {Percent} AND target = best_hostile", First(WhyWreck, WhyNoGuns, WhyNoSlots(needs)), cap: "Shift F");
            }
        }

        internal TacSimAct Rule(int slot) => Act(RuleId + slot, "Remove", $"MIND RULE {slot} OFF", WhyWreck);

        internal TacSimAct RulesClear
        {
            get
            {
                var lines = Rules.Where(rule => !rule.Fires && !rule.Holds).Select(Off).ToList();
                if (Rules.Any(rule => rule.Fires || rule.Holds)) lines.Insert(0, "FIRE ALL OFF");
                var act = Act(RulesClearId, "Remove all", string.Join("\n", lines), WhyWreck);
                act.Offered = Rules.Count > 0;
                return act;
            }
        }

        private string WhyBuiltIn => Frame?.Mind == null || Frame.Mind.IsBuiltIn ? TacSimFightWords.BuiltInMind : null;

        internal TacSimAct Profile(string name)
        {
            long? wait = Frame?.Mind?.NextSwitchAtMs - Clock.Arena(Now);
            return Act(ProfileId, name, $"MIND PROFILE {name}", First(WhyWreck, WhyBuiltIn, Frame?.Mind?.Profile == name ? TacSimFightWords.FliesNow : null, wait > 0L ? TacSimFightWords.NextSwitch(wait.Value) : null));
        }

        internal TacSimAct Posture(string word) => Act(PostureId, word, $"MIND POSTURE {word}", First(WhyWreck, WhyBuiltIn, Frame?.Posture == word ? TacSimFightWords.FliesNow : null));

        // ---- Orders ------------------------------------------------------------------------------------------

        private (TacSimFightFrame Of, ArenaDetachmentState Read)? _detachment;

        /// <summary>The practice detachment, or null without one and for one that cannot be read.</summary>
        internal ArenaDetachmentState Detachment
        {
            get
            {
                if (Frame?.Detachment == null) return null;
                if (_detachment?.Of != Frame) _detachment = (Frame, ArenaDetachmentState.TryDecode(Frame.Detachment, out var read) ? read : null);
                return _detachment.Value.Read;
            }
        }

        /// <summary>There is a detachment, and nobody can read it.</summary>
        internal bool IsUnreadable => Frame?.Detachment != null && Detachment == null;

        /// <summary>The player gives the orders of the detachment.</summary>
        internal bool LeadsDetachment => Detachment is { } all && all.Slots.Any(slot => slot.Slot == all.LeaderSlot && slot.Callsign == Frame.Callsign);

        private TacSimAct Answer(string id, string label, string word, string cap, Func<ArenaDetachmentState, string> line)
        {
            var order = Detachment?.MyOrder;
            return Act(id, label, Detachment == null ? null : line(Detachment), First(WhyWreck, order == null || string.IsNullOrEmpty(line(Detachment)) ? TacSimFightWords.NoOrder : null, order?.Response == word ? TacSimFightWords.ThatIsYourAnswer : null), cap: cap);
        }

        internal TacSimAct Wilco => Answer(WilcoId, "Wilco", "wilco", "Y", all => all.WilcoCommand);
        internal TacSimAct Negative => Answer(NegativeId, "Negative", "negative", "Shift N", all => all.NegativeCommand);

        /// <summary>Why nobody here can give an order now, or null.</summary>
        internal string WhyNoOrders => First(WhyWreck, IsUnreadable ? TacSimFightWords.NotReadable : null,
            Detachment != null ? LeadsDetachment ? null : TacSimFightWords.OnlyLeader : Frame?.Command == null ? TacSimFightWords.NobodyToOrder : null);

        /// <summary>How an order begins, as the server sent it for a detachment, byte for byte. While one stands nothing else is ever in its place.</summary>
        private string Whom => Frame?.Detachment != null
            ? SlotPicked == null ? Detachment?.AllOrderPrefill : Detachment?.Slots.FirstOrDefault(slot => slot.Slot.ToString(CultureInfo.InvariantCulture) == SlotPicked)?.OrderPrefill ?? Detachment?.AllOrderPrefill
            : SquadPicked is { } squad && Frame?.Command?.Squads.Any(one => one.Id == squad) == true ? $"ORDER {squad} " : "ORDER ALL ";

        /// <param name="what">`engage`, `advance`, `hold`, `screen`, `withdraw`, `support` or `release`.</param>
        /// <param name="with">The letter of a place for `advance`, and the callsign for `support`. The others take it from the frame.</param>
        internal TacSimAct Order(string what, string with = null)
        {
            string foe = Target is { IsWreck: false, Side: TacSimFightSide.Hostile } ? Target.Name : null;
            int heading = Turned(HeadingDeg ?? 0f);
            var (label, arg, why, mayHold) = what switch
            {
                "engage" => ("Engage", foe, null, true),
                "advance" => ("Advance to", with, with == null ? TacSimFightWords.NoPlace : null, false),
                "hold" => ("Hold", null, null, false),
                "screen" => (string.Format(CultureInfo.InvariantCulture, "Screen {0:000}°", heading), heading.ToString(CultureInfo.InvariantCulture), null, true),
                "withdraw" => ("Withdraw", null, null, true),
                "support" => ("Support", with, with == null ? TacSimFightWords.NoUnit : null, true),
                "release" => ("Release", (string)null, (string)null, false),
                _ => throw new ArgumentException($"{what} is no order."),
            };
            if (mayHold && TheyHoldFire) arg = $"{arg} HOLD FIRE".Trim();
            return Act(OrderId + what, label, TacSimGroundCombatTactics.FormatSquadOrderCommand(Whom, what, arg), First(WhyNoOrders, why));
        }

        // ---- The other ways in -------------------------------------------------------------------------------

        /// <summary>A number of the quick bar. 1 to 3 fire the gun of that slot, and no other one does anything.</summary>
        /// <returns>False when this key does nothing now.</returns>
        internal bool Press(int number) => number >= 1 && number <= 3 && !NumbersRest && Go(Shoot(number));

        private bool Go(TacSimAct act)
        {
            if (!IsShown || !Acts.CanGo(act)) return false;
            Acts.Press(act);
            return true;
        }

        /// <summary>The camera and the optics send nothing and ask nothing, so they work also while the HUD is hidden for a picture.</summary>
        private bool Sees(TacSimAct act)
        {
            if (IsShown) return Go(act);
            if (Frame == null || act.IsKeyOff) return false;
            act.Local();
            return true;
        }

        /// <summary>A key of the fight, but for those that drive and the numbers.</summary>
        internal bool PressKey(KeyCode key, bool shift) => key switch
        {
            KeyCode.Space => Go(Fire),
            KeyCode.G => Go(Volley),
            KeyCode.Tab => Go(shift ? Previous : Next),
            KeyCode.F => Go(shift ? RuleFire : Gate),
            KeyCode.N => Go(shift ? Negative : Scan),
            KeyCode.Y => Go(Wilco),
            KeyCode.L => Go(RuleLock),
            KeyCode.M => Go(Jammer),
            KeyCode.Z => Go(Startup),
            KeyCode.X => Go(Stop),
            KeyCode.V => Sees(Camera),
            KeyCode.Q => Sees(Optics),
            _ => false,
        };

        /// <summary>
        /// A line that another window, or a press in the view, would send: it is the act of this screen, with its reasons and its question. True when it was taken, also
        /// when nothing went out. What the player types goes its own way.
        /// </summary>
        internal bool TakesVerb(string verb)
        {
            if (!IsShown || string.IsNullOrWhiteSpace(verb)) return false;
            var words = verb.Trim().Split(' ').Where(word => word.Length > 0).ToArray();
            string rest = string.Join(" ", words.Skip(1));
            switch (words[0].ToLowerInvariant())
            {
                case "exit" when words.Length == 1: return Took(() => Exit);
                case "startup" when words.Length == 1: return Took(() => Startup);
                case "scan" when words.Length == 1 || rest.Equals(Target?.Name, StringComparison.OrdinalIgnoreCase): return Took(() => Scan);
                case "lock" when words.Length == 2: return Took(() => Lock(words[1]));
                case "drive" when words.Length == 2:
                    return Took(words[1].Split(',') is { Length: 2 } at && int.TryParse(at[0], out int x) && int.TryParse(at[1], out int y) ? () => DriveTo(x, y) : () => DriveTo(words[1].ToUpperInvariant()));
                case "fire" when words.Length == 1: return Took(() => Fire);
                case "fire" when words.Length == 2:
                    string gun = words[1].ToLowerInvariant();
                    if (gun == "all") return Took(() => Volley);
                    if (gun == "hold" || gun == "free") return Gate.Reason == null && Gate.Command != $"fire {gun}" || Took(() => Gate);
                    int slot = State.Guns.ToList().FindIndex(one => one.Id == gun);
                    return slot >= 0 && Took(() => Shoot(slot + 1));
                // Alone it turns the jammer over, as the key does.
                case "emcon" when words.Length == 1: return Took(() => Jammer);
                case "order": return TakesOrder(words);
                // Both end the match for others too, so they ask from everywhere. Where the screen does not offer them, the server says why.
                case "sim" when rest.Equals("concede", StringComparison.OrdinalIgnoreCase): return Concede.Offered && Took(() => Concede);
                case "sim" when rest.Equals("abort", StringComparison.OrdinalIgnoreCase): return Abort.Offered && Took(() => Abort);
                default: return false;
            }
        }

        /// <summary>The act as another window gives it: it goes as if it were pressed here, and one that is off says why on the line of alerts, for as long as that holds.</summary>
        internal bool Took(Func<TacSimAct> form)
        {
            var act = form();
            _off = null;
            if (act != null && Acts.CanGo(act)) Acts.Press(act);
            else if (act?.Reason != null) _off = (form, Time.unscaledTime, TacSimKitDesk.Presses);
            Touch();
            return true;
        }

        /// <summary>`ORDER ALL HOLD` and `ORDER red-2 ADVANCE B` of another window. In a detachment it goes to the slots that the player picked, by the line of the server.</summary>
        private bool TakesOrder(string[] words)
        {
            // It has the line of the server already.
            if (words.Length < 3 || words[1].StartsWith("DT:", StringComparison.OrdinalIgnoreCase)) return false;
            string what = words[2].ToLowerInvariant();
            if (Array.IndexOf(new[] { "engage", "advance", "hold", "screen", "withdraw", "support", "release" }, what) < 0) return false;
            if (Frame.Detachment == null) SquadPicked = words[1].Equals("all", StringComparison.OrdinalIgnoreCase) ? null : words[1].ToLowerInvariant();
            return Took(() => Order(what, words.Length > 3 ? words[3].ToUpperInvariant() : null));
        }
    }
}
