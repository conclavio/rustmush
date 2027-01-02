using System;

namespace TacSim.World
{
    /// <summary>
    /// The clock of the game, in its seconds. The server says it now and then: with each room, with each answer for a window, and
    /// with the map of a site while a rig drives. Between two of them it runs on here, at the rate of the game. A frame can come
    /// late, and the clock of the game can stop, or be set back, with a restart too, and staff can let it run ahead. The second
    /// at which the server sent the frame tells a late one from the others.
    /// </summary>
    public sealed class TacSimGameClock
    {
        /// <summary>The server says whole seconds, so two readings differ by this much, in real seconds, and nobody set the clock.</summary>
        private const double Slack = 2;

        /// <summary>The second of the server, from the frame that came with the least delay, and when that was here.</summary>
        private (double Second, float At)? _server;
        /// <summary>The clock of the game at a second of the server, and its rate since then, by the newest frame that says the time.</summary>
        private (double Ic, double Second, double Rate) _game;
        private long _newest;

        /// <summary>Null while nobody has said.</summary>
        public double? Now => _server == null ? (double?)null : IcAt(ServerNow);

        private double ServerNow => _server.Value.Second + (Time.unscaledTime - _server.Value.At);

        private double IcAt(double second) => _game.Ic + (second - _game.Second) * _game.Rate;

        /// <summary>The server says the time in a frame that it sent at <paramref name="sentMs"/> of its own clock.</summary>
        public void Read(double ic, long sentMs)
        {
            double sent = sentMs / 1000.0, rate = TacSimIcRate.IsStopped ? 0 : TacSimIcRate.Now;
            double off = ic - IcAt(sent);
            bool isSet = off > 0 || off < -Slack * rate || rate != _game.Rate;
            if (_server == null || (sentMs >= _newest && isSet)) _game = (ic, sent, rate);
            _newest = _server == null ? sentMs : Math.Max(_newest, sentMs);
            // A frame is old by the way that it had to come, and by the time that it waited, and never early.
            if (_server == null || sent > ServerNow) _server = (sent, Time.unscaledTime);
        }

        /// <summary>Something has begun at this time, so it is not earlier now.</summary>
        public void AtLeast(double ic)
        {
            if (_server == null) Read(ic, 0);
            else _game.Ic += Math.Max(0, ic - Now.Value);
        }

        public void Clear() => _server = null;
    }
}
