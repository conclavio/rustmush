#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the ship bay and the core shop.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] BayPictures() => new[]
        {
            Works("trade-bay", "[SHIP BAY & ORDNANCE]", "[SHIP BAY & ORDNANCE]", Take("port.industry", "port_industry_bay.json", "bay", "orders")),
            Works("trade-bay-workshop", "[SHIP BAY & ORDNANCE]", "[SHIP BAY & ORDNANCE]", stage =>
            {
                stage.Server.Frames["port.industry hull_id"] = RecordedPortServer.Sample("port_industry_workshop.json");
                stage.Take("port.industry", "port_industry_workshop.json", "bay");
            }),
            Works("trade-cores", "[GOVERNED CORE SHOP]", "[GOVERNED CORE SHOP]", stage =>
            {
                stage.Take("port.industry", "port_industry_core_shop.json", "core_shop");
                stage.Take("port.operations", "port_operations_end_user.json", "end_user");
            }, "Core Shop"),
        };
    }
}
#endif
