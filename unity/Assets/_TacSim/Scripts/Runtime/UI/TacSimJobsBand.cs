using System;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The band of the quest under the title of every section of the jobs. A step that is done with a job of the board comes first (<see cref="TacSimJobsCall"/>), and else it
    /// says the same as the band over the sailing plan.
    /// </summary>
    internal sealed class TacSimJobsBand : ITacSimDeskBand
    {
        private readonly TacSimHudController _hud;
        private readonly TacSimJobsState _jobs;
        private readonly TacSimCallBand _band;

        /// <param name="name">Of the band in the scene. Its button is called the same with `Act` behind it.</param>
        internal TacSimJobsBand(TacSimHudController hud, TacSimDeskTab tab, TacSimJobsState jobs, Font font, string name)
        {
            (_hud, _jobs) = (hud, jobs);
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

        public float Draw(string section, float width)
        {
            Enum.TryParse(section, out TacSimJobsSection open);
            return _band.Draw(TacSimJobsCall.Of(_hud, _jobs, open) ?? TacSimTradeCall.OnSailing(_hud, TacSimSailingPage.Plan), width);
        }
    }
}
