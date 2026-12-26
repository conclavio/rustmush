using TacSim.UI;

namespace TacSim.World
{
    /// <summary>
    /// The clock of the game, in its seconds. The server says it now and then: with each room, and with the map of a site while a
    /// rig drives. Between two of them it runs on here, at the rate of the game.
    /// </summary>
    public sealed class TacSimGameClock
    {
        /// <summary>A reading that is this far behind is of a clock that was stopped or set back, and not one that came late.</summary>
        private const double SetBack = 3600;

        private (double Ic, float At)? _read;

        /// <summary>Null while nobody has said.</summary>
        public double? Now => _read == null ? (double?)null : _read.Value.Ic + (Time.unscaledTime - _read.Value.At) * TacSimVoidOffer.IcRate;

        /// <summary>
        /// The server says the time. A reading is old by the way that it had to come, and by the frame in which it waited, and
        /// never early. So of two the later one is right.
        /// </summary>
        public void Read(double ic)
        {
            if (Now - ic >= SetBack) _read = null;
            AtLeast(ic);
        }

        /// <summary>Something has begun at this time, so it is not earlier now.</summary>
        public void AtLeast(double ic)
        {
            if (!(Now >= ic)) _read = (ic, Time.unscaledTime);
        }

        public void Clear() => _read = null;
    }
}
