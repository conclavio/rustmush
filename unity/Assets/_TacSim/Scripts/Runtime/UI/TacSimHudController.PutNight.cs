namespace TacSim.UI
{
    /// <summary>The page Tonight of the tab Sailing plan.</summary>
    public sealed partial class TacSimHudController
    {
        internal TacSimNightView NightPage { get; private set; }

        private void PutNight() => Sailing.Put(TacSimSailingPage.Tonight, NightPage = new TacSimNightView(this, Sailing.Into, _uiFont));

        /// <summary>Opens it, from a run or from everywhere.</summary>
        /// <param name="runKey">The run that the player has opened, or null: then the page keeps what it has.</param>
        /// <param name="backAt">The hour as the player typed it on the other page, or nothing.</param>
        /// <param name="backAtUtc">The moment that it was then. The text alone would be read anew, as the next such hour from now on.</param>
        internal void OpenTonight(string runKey = null, string backAt = null, long? backAtUtc = null)
        {
            if (_boundTradeState != null) NightPage?.Take(runKey, backAt, backAtUtc);
            OpenSailing(TacSimSailingPage.Tonight);
        }
    }
}
