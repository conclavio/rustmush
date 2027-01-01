using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The band of the quest under the title of every section of a desk that no step of a quest is about: what the quest wants now, and its one act. It says
    /// the same as the band over the sailing plan (<see cref="TacSimTradeCall.OnSailing"/>).
    /// </summary>
    internal sealed class TacSimQuestBand : ITacSimDeskBand
    {
        private readonly TacSimHudController _hud;
        private readonly TacSimCallBand _band;

        /// <param name="name">Of the band in the scene. Its button is called the same with `Act` behind it.</param>
        internal TacSimQuestBand(TacSimHudController hud, TacSimDeskTab tab, Font font, string name)
        {
            _hud = hud;
            _band = new TacSimCallBand(hud, tab.Host.BandInto, font, name, name + "Act", Send, tab.Draw);
            _band.Root.gameObject.AddComponent<TacSimWorksClock>().On = () =>
            {
                if (Call is { CountsDown: true }) tab.Draw();
            };
        }

        /// <summary>What it says now, or null.</summary>
        internal TacSimTradeCall Call => _band.Call;
        internal TacSimKitButton Button => _band.Button;
        public string Words => _band.Words;

        /// <summary>Sends the line of its act. What is done outside of the window closes it first.</summary>
        private void Send(string line)
        {
            if (line == "+ship/leave" || line == TacSimRecoverRig.Command) _hud.CloseTradeTerminal();
            _hud.SendCommand(line);
        }

        public float Draw(string section, float width) => _band.Draw(TacSimTradeCall.OnSailing(_hud, TacSimSailingPage.Plan), width);
    }
}
