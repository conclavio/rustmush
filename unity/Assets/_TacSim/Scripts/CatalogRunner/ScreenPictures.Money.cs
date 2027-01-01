#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
namespace TacSim.Tests
{
    /// <summary>The pictures of the money in the trade terminal: accounts, signatures, debts, things and vaults.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] MoneyPictures() => new[]
        {
            Trade("trade-debts", "History", "Debt #52", "Debt #52", null, "TradeTab_History"),
            Trade("coop-treasury", "History", "MONEY SET ASIDE", null, null, "TradeTab_History", "Treasury"),
            Trade("coop-vaults", "History", "VAULTS", null, Take("port.finance", "port_finance_lost_ship.json", "vaults", "lots"), "TradeTab_History", "Assets", "Vaults"),
            Trade("coop-assets", "History", "sextant (#835)", null, Take("port.finance", "port_finance_assets.json", "assets"), "TradeTab_History", "Assets"),
            Trade("coop-loans", "History", "UNIT GRANTS", "UNIT GRANTS", Take("port.fleet", "port_fleet_grants.json", "unit_grants"), "TradeTab_History", "Assets"),
        };
    }
}
#endif
