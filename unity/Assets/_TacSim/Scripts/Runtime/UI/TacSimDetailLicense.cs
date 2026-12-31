using System;
using TacSim.Core;
using TacSim.Net;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The prospecting license in the detail window, for the vehicle bay and the prospector (doc 53 unit CL.39): whether the
    /// player has one, and the button that buys a term. The twin of `LicenseStrip.svelte`.
    /// </summary>
    internal sealed class TacSimDetailLicense
    {
        /// <summary>The label of the button in a window that has the license.</summary>
        public const string Buy = "BUY LICENSE";

        private readonly TacSimHudController _hud;
        private readonly Func<TacSimCharterFeeds> _charter;
        private readonly TacSimSecondPress _twice;
        private Button _shown;
        private TacSimActButton _button;
        private string _above = string.Empty;

        public TacSimDetailLicense(TacSimHudController hud, Func<TacSimCharterFeeds> charter)
        {
            _hud = hud;
            _charter = charter;
            _twice = new TacSimSecondPress(() => IsOpen);
        }

        public bool IsOpen => _shown != null && _hud.IsDetailModalOpen;

        private PortSectionView View => _charter()?.License ?? PortSectionView.Loading;

        /// <summary>The detail window has just been filled. It may have no such button.</summary>
        public void Open()
        {
            // To drop the wait draws, and the window has other words by now.
            _shown = null;
            _twice.Disarm();
            _shown = _hud.DetailModalButton(Buy);
            _above = _hud.DetailModalWords;
            _button = _shown == null ? null : new TacSimActButton(_shown, _twice, () => View, command =>
            {
                _hud.SendCommand(command);
                _charter()?.AskLicense();
            });
            Draw();
        }

        /// <summary>The window has other words above the license now.</summary>
        public void Under(string words)
        {
            _above = words;
            Draw();
        }

        public void Draw()
        {
            if (!IsOpen) return;
            var view = View;
            _button.Show(view.Data == null ? null : TacSimTreasury.LicenseAct(view.Data));
            string words = MushProtocol.EscapeUnityRichText(TacSimTreasury.LicenseLine(view));
            string line = _button.Line;
            if (line.Length > 0) words += $"\n<color=#FFDF9E>{MushProtocol.EscapeUnityRichText(line)}</color>";
            _hud.SetDetailModalWords($"{_above}\n\n{words}");
        }

        public bool Press() => IsOpen && _button.Press(Draw);
    }
}
