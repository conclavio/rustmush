using System;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// Words that went out from a box as one line, where no feed lists them afterwards. They stay in the box until the game shows that it took
    /// them, which the owner says with <see cref="Taken"/>. A line of the server with the tag of an error is a refusal. Where a feed has the
    /// words, <see cref="TacSimSentWords"/> is the better one, because it asks.
    /// </summary>
    internal sealed class TacSimSentLine
    {
        internal const float AnswerSeconds = PortFeedStore.AnswerMs / 1000f;
        internal const string ErrorTag = "error";

        private Action _taken;
        private float _until;
        private bool _told;

        /// <summary>It is on its way, so it does not go out again.</summary>
        internal bool IsOut => _taken != null && Time.unscaledTime < _until;
        /// <summary>Nobody answered in time. It may have been taken.</summary>
        internal bool IsUnsure => _taken != null && !IsOut;

        /// <param name="taken">Empties the box.</param>
        internal void Send(Action taken) => (_taken, _until, _told) = (taken, Time.unscaledTime + AnswerSeconds, false);

        /// <summary>The game shows that it has it. That can also come late.</summary>
        internal void Taken()
        {
            var taken = _taken;
            Forget();
            taken?.Invoke();
        }

        /// <summary>A line that the server says to the player's own command.</summary>
        /// <returns>True when it refuses the words. They stay in the box, and can go out again.</returns>
        internal bool Hear(in TacSimLogLine line)
        {
            if (!IsOut || line.Source != LogSource.System || line.Topic != ErrorTag) return false;
            Forget();
            return true;
        }

        /// <summary>True once, when the time for an answer is over.</summary>
        internal bool RanOut()
        {
            if (!IsUnsure || _told) return false;
            return _told = true;
        }

        internal void Forget() => _taken = null;
    }
}
