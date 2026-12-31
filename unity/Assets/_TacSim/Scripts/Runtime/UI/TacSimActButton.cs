using System;
using System.Collections.Generic;
using TacSim.Net;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// One act of a feed on a button that a window already has, where <see cref="TacSimActRows"/> has no room. The first press
    /// says what the act does, the second sends it, and it goes out once: it waits until the section has been read again.
    /// </summary>
    internal sealed class TacSimActButton
    {
        private readonly Button _button;
        private readonly Text _label;
        private readonly TacSimSecondPress _twice;
        private readonly Func<PortSectionView> _view;
        private readonly Action<string> _send;
        private readonly TacSimSentWords _sent = new TacSimSentWords((_, _) => new List<string>());

        /// <param name="view">The section that the act waits for.</param>
        /// <param name="send">Sends a command and asks again for what it changes.</param>
        public TacSimActButton(Button button, TacSimSecondPress twice, Func<PortSectionView> view, Action<string> send)
        {
            _button = button;
            _label = button.GetComponentInChildren<Text>();
            _twice = twice;
            _view = view;
            _send = send;
        }

        public TacSimAct Act { get; private set; }

        /// <summary>
        /// What stands beside the button, in plain text: what the second press sends, or why the button is off. Empty for
        /// nothing.
        /// </summary>
        public string Line => Act == null || !Act.Offered ? string.Empty
            : !Act.IsOn ? (string.IsNullOrEmpty(Act.Reason) ? string.Empty : $"{Act.Label}: {Act.Reason}")
            : _twice.IsArmed(Act.Command, Act.Names) ? $"Press again to send: {Act.Names}"
            : string.Empty;

        /// <summary>Another character plays.</summary>
        public void Forget() => _sent.Forget();

        /// <summary>Draws the button from the act, or takes it away when there is none.</summary>
        public void Show(TacSimAct act)
        {
            Act = act;
            var view = _view();
            _sent.Settle(view);
            bool isOut = _sent.IsOut(view);
            bool offered = act != null && act.Offered;
            _button.gameObject.SetActive(offered);
            if (!offered) return;
            _button.interactable = act.IsOn && !isOut;
            bool armed = !isOut && act.IsOn && _twice.IsArmed(act.Command, act.Names);
            _label.text = isOut ? "SENT" : armed ? $"CONFIRM {act.Label}" : act.Label;
            TacSimKitLook.Dress(_button, armed, isOut, () => _twice.TimeLeft);
        }

        /// <param name="changed">Draws the window again, for <see cref="Line"/>.</param>
        /// <returns>Whether the act went out.</returns>
        public bool Press(Action changed)
        {
            if (Act == null || !_button.interactable || !Act.IsOn) return false;
            bool second = _twice.Press(Act.Command, Act.Names, _ => changed());
            if (second)
            {
                _send(Act.Command);
                _sent.Send(Act.Command, _view(), () => { });
            }
            changed();
            return second;
        }
    }
}
