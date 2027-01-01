#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
namespace TacSim.Tests
{
    /// <summary>The pictures of prices, listings and lots in the trade terminal.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] PricesPictures() => new[]
        {
            Trade("trade-listings", "History", "Choose what to sell", "[MY ASK #88]", null, "TradeTab_History", "Post Ask"),
            Trade("trade-listings-confirm", "History", "CONFIRM WITHDRAW", "[MY ASK #88]", null, "TradeTab_History", "WITHDRAW"),
            new ScreenPicture
            {
                Id = "trade-listings-refused", At = "trade History", Words = "Too many requests.",
                Go = Ways(Press(Board), stage => { stage.Server.Refusal = "Too many requests. Wait a moment."; stage.PressNamed("TradeTab_History"); }),
            },
            Trade("trade-history", "History", "24-WEEK HOUSE SERIES", null, null, "TradeTab_History"),
            Trade("trade-depth", "History", "[PUBLIC DEPTH", "[PUBLIC DEPTH", null, "TradeTab_History"),
        };
    }
}
#endif
