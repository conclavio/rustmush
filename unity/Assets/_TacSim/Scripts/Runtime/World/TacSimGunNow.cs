using System;
using System.Collections.Generic;
using System.Linq;

namespace TacSim.World
{
    /// <summary>What a gun can do now, the first that holds: an order of the words and no judgment.</summary>
    internal enum TacSimGunWord { Lost, Empty, OutOfReach, TooHot, Loads, Ready }

    /// <summary>A gun in its slot, as it is now.</summary>
    internal sealed class TacSimGunNow
    {
        internal string Id { get; private set; } = string.Empty;
        internal TacSimGunWord Word { get; private set; }
        /// <summary>What is left of the loading, for <see cref="TacSimGunWord.Loads"/> alone.</summary>
        internal long LeftMs { get; private set; }
        /// <summary>Null of one that is lost.</summary>
        internal TacSimFightFrame.Gun Gun { get; private set; }
        /// <summary>A bare `FIRE` fires it, and so does the space key.</summary>
        internal bool IsMain { get; private set; }
        /// <summary>It waits for nothing. Whether there is something to shoot at is another question.</summary>
        internal bool CanFire => Word == TacSimGunWord.Ready;

        /// <summary>The one function that says what holds a gun back.</summary>
        internal static TacSimGunNow Of(string id, TacSimFightFrame frame, TacSimFightClock clock, double now)
        {
            var gun = frame?.Guns.FirstOrDefault(one => one.Id == id);
            var said = new TacSimGunNow { Id = id, Gun = gun, IsMain = gun != null && ReferenceEquals(gun, frame.MainGun) };
            if (gun == null || frame.IsWreck) (said.Word, said.IsMain) = (TacSimGunWord.Lost, false);
            else if (gun.Rounds == 0 && gun.RoundsMax > 0) said.Word = TacSimGunWord.Empty;
            else if (frame.Lock != null && !gun.IsInReach && gun.ReachM is { } reach && frame.LockRangeM > reach) said.Word = TacSimGunWord.OutOfReach;
            else if (frame.Heat is { } heat && gun.HeatPerShot is { } shot && heat.Now + shot > heat.Most) said.Word = TacSimGunWord.TooHot;
            else if (!gun.IsReady && gun.ReadyInMs is { } wait && clock.Left(wait, now) is > 0L and var left) (said.Word, said.LeftMs) = (TacSimGunWord.Loads, left);
            else said.Word = TacSimGunWord.Ready;
            return said;
        }

        /// <summary>
        /// Which guns stand in the slots: those of the first frame in the order of the feed, and one that leaves the feed keeps its slot. It is for the
        /// slots alone, and never says which gun fires.
        /// </summary>
        internal sealed class Memory
        {
            private readonly List<string> _ids = new List<string>();
            private (long Match, string Callsign)? _of;

            internal IReadOnlyList<string> Slots => _ids;

            internal void Hear(TacSimFightFrame frame)
            {
                if (frame == null)
                {
                    Forget();
                    return;
                }
                if (_of != (frame.Match, frame.Callsign))
                {
                    _ids.Clear();
                    _of = (frame.Match, frame.Callsign);
                }
                _ids.AddRange(frame.Guns.Select(gun => gun.Id).Where(id => !_ids.Contains(id)).ToList());
            }

            /// <summary>The player has left the controls. What was shot off before is not known any more when they come back.</summary>
            internal void Forget()
            {
                _ids.Clear();
                _of = null;
            }
        }
    }
}
