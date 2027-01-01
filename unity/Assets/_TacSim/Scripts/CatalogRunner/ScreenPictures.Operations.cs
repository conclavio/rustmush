#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the operations, of the posture, and of what leaves the tab.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] OperationsPictures() => new[]
        {
            Works("trade-operations", "hold the refinery", null, null, "Operations"),
            Works("trade-posture", "a mind flies her on RETURN.", "[POSTURE & CAPTIVES]", null, "Posture"),
            Works("trade-captives", "Yara has no way off this ground", "Cedar (#894)", Take("port.fleet", "port_fleet_captives.json", "captives"), "Posture"),
            Works("trade-bench", "Win rate 19 of 30", "[PROVE #9]", null, "Mind Bench", "REPORT"),
            Works("trade-mind-berth", "[MIND ABOARD]", "[MIND ABOARD]", Take("port.fleet", "port_fleet_held.json", "hulls"), "Ship Mind"),
            Works("trade-atlas", "Cycle Route", null, null, "Atlas/Clock"),
        };
    }
}
#endif
