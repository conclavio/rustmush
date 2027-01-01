using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The band of the quest over all pages of the sailing plan: what the quest wants now, and its one act. The tracker stands behind the window.
    /// It says the same as the band over the Exchange (<see cref="TacSimTradeCall.OnSailing"/>).
    /// </summary>
    internal sealed class TacSimSailingCall : ITacSimSailingBand
    {
        /// <summary>The name of the band and of its button in the scene.</summary>
        internal const string Name = "SailingCall", ActName = "SailingCallAct";

        private readonly TacSimHudController _hud;
        private readonly TacSimCallBand _band;

        internal TacSimSailingCall(TacSimHudController hud, RectTransform into, Font font)
        {
            _hud = hud;
            _band = new TacSimCallBand(hud, into, font, Name, ActName, Send, () => hud.Sailing?.Draw());
        }

        /// <summary>What it says now, or null.</summary>
        internal TacSimTradeCall Call => _band.Call;
        internal TacSimKitButton Button => _band.Button;
        public string Words => _band.Words;

        /// <summary>Sends the line of its act. What is done outside of the window closes it first.</summary>
        internal void Send(string line)
        {
            if (line == "+ship/leave" || line == TacSimRecoverRig.Command) _hud.CloseTradeTerminal();
            _hud.SendCommand(line);
        }

        public float Draw(TacSimSailingPage page, float width) => _band.Draw(TacSimTradeCall.OnSailing(_hud, page), width);
    }
}
