#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the core shop. <see cref="BayPictures"/> puts them behind its own.</summary>
    internal static partial class ScreenPictures
    {
        private static ScreenPicture[] CorePictures() => new[]
        {
            SectionIn("room.c01_berth_gallery", "trade-cores", TacSimWorksSection.CoreShop, "Reserved Mind core, Class II", Cores),
            Section("cores-away", TacSimWorksSection.CoreShop, "Fittings are signed at the Basin fitting shop.", CoresAway),
        };

        private static void Cores(ScreenStage stage)
        {
            stage.Take("port.industry", "port_industry_core_shop.json", "core_shop");
            stage.Take("port.operations", "port_operations_end_user.json", "end_user");
            // The time that an offer has left goes by the hour of its own answer.
            stage.Server.Frames["port.industry"]["now_ic"] = JsonNode.FromLong(173_244);
        }

        /// <summary>The player is in the Exchange Hall: the two sentences of the server for that (`hardware/counter.rs`, `hardware/sale`).</summary>
        private static void CoresAway(ScreenStage stage)
        {
            Cores(stage);
            var shop = stage.Server.Frames["port.industry"]["core_shop"];
            shop["fit"]["hulls"] = JsonNode.NewArray();
            shop["fit"]["can_fit"] = JsonNode.FromBool(false);
            shop["fit"]["fit_blocked_text"] = JsonNode.FromString("Fittings are signed at the Basin fitting shop.");
            shop["cores"][0]["sell_blocked_text"] = JsonNode.FromString("The fitting shop buys cores only across its own counter.");
        }
    }
}
#endif
