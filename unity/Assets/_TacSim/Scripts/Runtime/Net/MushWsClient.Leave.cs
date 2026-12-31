using System;

namespace TacSim.Net
{
    /// <summary>
    /// The clean way out. The server hears the line QUIT, runs what was sent before it, says goodbye and closes, so that nobody
    /// stands in the world without a player for the minutes that it keeps a lost connection. A close that was asked for so is no
    /// lost connection: nothing connects again, and no word of an error comes.
    /// </summary>
    public sealed partial class MushWsClient
    {
        /// <summary>How long the client waits for the goodbye.</summary>
        internal const double LeaveWaitMs = 2000.0;

        private readonly Func<double> _nowMs;
        private double _leaveUntilMs = -1.0;

        public bool IsLeaving => _leaveUntilMs >= 0.0;

        /// <summary>How long until the client tries a lost connection again, or less than 0 while it waits for nothing.</summary>
        public double SecondsToNextTry =>
            State == MushWsConnectionState.Reconnecting && _nextReconnectAtMonotonicSec > 0.0 ? _nextReconnectAtMonotonicSec - MonotonicSeconds() : -1.0;

        /// <summary>
        /// Ends the session. <see cref="OnFatalSessionEnded"/> tells when it has ended: after the server's goodbye, when the
        /// wait for it is over, or at once while there is no connection.
        /// </summary>
        public void Leave()
        {
            if (IsLeaving) return;
            if (!IsConnected)
            {
                EndLeaving(string.Empty);
                return;
            }
            _leaveUntilMs = _nowMs() + LeaveWaitMs;
            SendLine("QUIT");
        }

        private void EndLeaving(string goodbye)
        {
            Disconnect();
            OnFatalSessionEnded?.Invoke(goodbye);
        }
    }
}
