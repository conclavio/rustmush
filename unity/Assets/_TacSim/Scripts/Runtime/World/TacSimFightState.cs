using System;
using System.Collections.Generic;
using System.Linq;

namespace TacSim.World
{
    /// <summary>Where the machine is: in a pod of the center, in a pod aboard a ship, or in an open field of the world.</summary>
    internal enum TacSimFightWhere { Center, Bay, Field }

    /// <summary>What the room says. Unknown until it has come, and then the frame alone decides.</summary>
    internal enum TacSimFightRoom { Unknown, Simulator, Elsewhere }

    /// <summary>What the line over the slots says, from the worst to the least.</summary>
    internal enum TacSimFightAlertKind { Refused, Power, Heat, Off, Move, Jammed, HoldFire, Target, Armor, Empty, Low }

    internal sealed class TacSimFightAlert
    {
        internal TacSimFightAlertKind Kind;
        internal string Text = string.Empty;
        /// <summary>The act that helps, by its id, or null.</summary>
        internal string Act;
        /// <summary>It is about harm and not about a choice of the player.</summary>
        internal bool IsBad;
    }

    /// <summary>The target card: what it is about.</summary>
    internal enum TacSimFightTarget
    {
        /// <summary>Nothing is on sensors that could be a target.</summary>
        NothingThere,
        /// <summary>Somebody is there, and nobody is locked.</summary>
        NoLock,
        Hostile, HostileUnread, NotToldApart, Friend, Neutral, Wreck
    }

    /// <summary>
    /// What stands in a fight, worked out from a frame, the ground, the room and the time. All parts of the screen ask it, so that none has a rule of its own.
    /// </summary>
    internal sealed class TacSimFightState
    {
        internal const int WarmPercent = 85, NearlyGonePercent = 25, LowPercent = 20;
        /// <summary>The ids of the acts that an alert offers. They are those of <c>TacSimFight</c>.</summary>
        internal const string StartupId = "fight:startup", GateId = "fight:gate", NextId = "fight:next";

        internal sealed class Input
        {
            internal TacSimFightFrame Frame;
            internal TacSimFightMapData Ground;
            internal TacSimFightRoom Room;
            internal TacSimFightClock Clock = new TacSimFightClock();
            internal TacSimGunNow.Memory Guns = new TacSimGunNow.Memory();
            internal double Now;
            /// <summary>What the server said against the last act, whole, or null.</summary>
            internal string Refused;
        }

        internal bool IsThere { get; private set; }
        internal TacSimFightWhere Where { get; private set; }
        internal TacSimFightPower Power { get; private set; }
        internal bool IsWreck { get; private set; }
        /// <summary>The ground has come, and is that of this match.</summary>
        internal bool HasGround { get; private set; }
        /// <summary>The guns in their slots, also those that are lost.</summary>
        internal IReadOnlyList<TacSimGunNow> Guns { get; private set; } = Array.Empty<TacSimGunNow>();
        internal TacSimGunNow Main => Guns.FirstOrDefault(gun => gun.IsMain);
        internal TacSimFightTarget Target { get; private set; }
        /// <summary>All of them, the worst first. One stands on the line, and the others are counted there.</summary>
        internal IReadOnlyList<TacSimFightAlert> Alerts { get; private set; } = Array.Empty<TacSimFightAlert>();

        /// <summary>Why neither guns nor the drive do anything, or null.</summary>
        internal string WhyNoPower => IsWreck ? TacSimFightWords.OwnWreck : Power == TacSimFightPower.Off ? TacSimFightWords.PowerOff : Power == TacSimFightPower.Starting ? TacSimFightWords.PowerStarting : null;
        /// <summary>Why it cannot drive, or null.</summary>
        internal string WhyNoDrive { get; private set; }

        internal static TacSimFightWhere WhereIs(TacSimFightFrame frame, TacSimFightRoom room) =>
            frame?.IsField == true ? TacSimFightWhere.Field : frame?.ShipSim != null ? TacSimFightWhere.Bay : room == TacSimFightRoom.Elsewhere ? TacSimFightWhere.Field : TacSimFightWhere.Center;

        internal static TacSimFightState Of(Input from)
        {
            var (frame, state) = (from.Frame, new TacSimFightState());
            if (frame == null) return state;
            state.IsThere = true;
            state.Where = WhereIs(frame, from.Room);
            (state.Power, state.IsWreck) = (frame.Power, frame.IsWreck);
            state.HasGround = from.Ground != null && from.Ground.Match == frame.Match;
            state.Guns = from.Guns.Slots.Select(id => TacSimGunNow.Of(id, frame, from.Clock, from.Now)).ToList();
            state.WhyNoDrive = state.WhyNoPower ?? (frame.IsImmobile ? TacSimFightWords.CannotMove : null);
            state.Target = TargetOf(frame);
            state.Alerts = AlertsOf(from, state).ToList();
            return state;
        }

        private static TacSimFightTarget TargetOf(TacSimFightFrame frame)
        {
            if (frame.IsWreck) return TacSimFightTarget.NothingThere;
            if (!(frame.Lock is { } one)) return TacSimContacts.Next(frame, 1) == null ? TacSimFightTarget.NothingThere : TacSimFightTarget.NoLock;
            if (one.IsWreck) return TacSimFightTarget.Wreck;
            return one.Side switch
            {
                TacSimFightSide.Friend => TacSimFightTarget.Friend,
                TacSimFightSide.Neutral => TacSimFightTarget.Neutral,
                TacSimFightSide.Hostile => one.Read != null ? TacSimFightTarget.Hostile : TacSimFightTarget.HostileUnread,
                _ => TacSimFightTarget.NotToldApart,
            };
        }

        /// <summary>
        /// Puts in why an act is off that another window or a press in the view has just given: under power and heat and over all the others. Where an alert says the same
        /// already, that one stands there with its act, and the line never has it twice. It comes after the rest, since the reason itself is worked out of it.
        /// </summary>
        internal void Say(string whyOff)
        {
            if (string.IsNullOrEmpty(whyOff) || whyOff == WhyNoPower && !IsWreck) return;
            var alerts = Alerts.ToList();
            int to = alerts.TakeWhile(one => one.Kind < TacSimFightAlertKind.Off).Count(), at = alerts.FindIndex(one => one.Text == whyOff);
            if (at >= 0 && at < to) return;
            var said = at >= 0 ? alerts[at] : new TacSimFightAlert { Kind = TacSimFightAlertKind.Off, Text = whyOff };
            if (at >= 0) alerts.RemoveAt(at);
            alerts.Insert(to, said);
            Alerts = alerts;
        }

        private static IEnumerable<TacSimFightAlert> AlertsOf(Input from, TacSimFightState state)
        {
            var frame = from.Frame;
            TacSimFightAlert One(TacSimFightAlertKind kind, string text, string act = null, bool isBad = true) => new TacSimFightAlert { Kind = kind, Text = text, Act = act, IsBad = isBad };
            if (!string.IsNullOrEmpty(from.Refused)) yield return One(TacSimFightAlertKind.Refused, from.Refused);
            // A wreck has nothing to look after. Its sentence stands on the card of the match.
            if (frame.IsWreck) yield break;
            if (frame.Power == TacSimFightPower.Off) yield return One(TacSimFightAlertKind.Power, TacSimFightWords.PowerOffLong, StartupId, isBad: false);
            else if (frame.Power == TacSimFightPower.Starting) yield return One(TacSimFightAlertKind.Power, TacSimFightWords.PowerStarting, isBad: false);
            bool holds = frame.FireIsFree == false;
            if (frame.Heat is { } heat)
            {
                var hot = state.Guns.FirstOrDefault(gun => gun.Word == TacSimGunWord.TooHot);
                string text = heat.IsOver ? $"Overheated: {heat.Now} of {heat.Most}." : hot != null ? TacSimFightWords.WhyNot(hot, frame) : heat.Now * 100 >= heat.Most * WarmPercent ? $"Heat {heat.Now} of {heat.Most}." : null;
                // A halt cools nothing, so it is never offered.
                if (text != null) yield return One(TacSimFightAlertKind.Heat, text, holds || frame.Guns.Count == 0 ? null : GateId);
            }
            if (frame.IsImmobile) yield return One(TacSimFightAlertKind.Move, TacSimFightWords.CannotMove);
            else if (frame.IsBlocked) yield return One(TacSimFightAlertKind.Move, "The way is blocked.");
            if (frame.ReachPercent is { } reach && reach < 100) yield return One(TacSimFightAlertKind.Jammed, $"Sight jammed, {reach}% of its reach left.");
            if (holds && frame.Guns.Count > 0)
            {
                int rules = frame.Rules.Count(rule => rule.Fires);
                yield return One(TacSimFightAlertKind.HoldFire, rules == 0 ? "Holding fire." : $"Holding fire, {TacSimFightWords.Count(rules, "rule")} wait{(rules == 1 ? "s" : string.Empty)}.", GateId, isBad: false);
            }
            string on = state.Target switch { TacSimFightTarget.Wreck => "is a wreck", TacSimFightTarget.Friend => "is a friend", TacSimFightTarget.Neutral => "is neutral", _ => null };
            if (on != null) yield return One(TacSimFightAlertKind.Target, $"{frame.Lock.Name} {on}.", TacSimContacts.Next(frame, 1) != null ? NextId : null, isBad: false);
            var thin = frame.Parts.Where(part => !part.IsGone && part.Plates.Any(plate => plate.Most > 0 && plate.Armor * 100 <= plate.Most * NearlyGonePercent)).Select(part => part.Id).ToList();
            if (thin.Count > 0)
            {
                string names = TacSimFightWords.Names(thin);
                yield return One(TacSimFightAlertKind.Armor, $"{char.ToUpperInvariant(names[0])}{names.Substring(1)} nearly gone.");
            }
            foreach (var gun in frame.Guns.Where(gun => gun.RoundsMax > 0 && gun.Rounds == 0)) yield return One(TacSimFightAlertKind.Empty, $"The {TacSimFightWords.GunInside(gun.Id)} is empty.");
            foreach (var gun in frame.Guns.Where(gun => gun.RoundsMax > 0 && gun.Rounds > 0 && gun.Rounds * 100 <= gun.RoundsMax * LowPercent))
                yield return One(TacSimFightAlertKind.Low, $"{TacSimFightWords.Gun(gun.Id)} low: {gun.Rounds} of {gun.RoundsMax}.");
        }
    }
}
