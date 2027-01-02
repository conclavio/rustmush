#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;

namespace TacSim.Tests
{
    /// <summary>The pictures of the tab Jobs &amp; crew.</summary>
    internal static partial class ScreenPictures
    {
        private static ScreenPicture Jobs(string id, string words, Action<ScreenStage> before = null) => Trade(id, "Jobs", words, words, before, "TradeTab_Jobs");

        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] JobsPictures() => new[]
        {
            Trade("trade-jobs", "Jobs", "Haul 19", null, null, "TradeTab_Jobs"),
            Jobs("trade-jobs-work", "Haul 18"),
            Jobs("trade-jobs-crew", "Rook Adeyemi", Take("port.jobs", "port_jobs_crew.json", "crew_for_hire", "crew")),
            Jobs("trade-jobs-passengers", "Leila Mensah"),
            Jobs("trade-jobs-salvage", "[SALVAGE CLAIMS", stage =>
            {
                stage.Take("port.operations", "port_operations_salvage.json", "salvage");
                stage.Take("port.operations", "port_operations_used_hulls.json", "used_hulls");
            }),
        };
    }
}
#endif
