using System;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The one way a desk asks for a second press (ruling Q-53-7). It holds the exact command and what that
    /// command names, so the second press sends only what the first one showed. A change of either asks again,
    /// and so does the time limit. A desk calls <see cref="Disarm"/> when it closes or changes its tab, and the
    /// client drops every wait on another character. Only one press waits at a time in the whole client.
    /// The twin of `web/src/lib/tacsim/secondPress.svelte.ts`.
    /// </summary>
    public sealed class TacSimSecondPress
    {
        public const float WindowSeconds = 8f;

        private static TacSimSecondPress _waiting;

        private string _sends = string.Empty;
        private string _names = string.Empty;
        private float _until;
        private Action<bool> _show;
        private readonly Func<bool> _isOpen;
        private bool _wasOpen;

        /// <summary>
        /// <paramref name="isOpen"/> is for a window that many places can close. A press made while it is open
        /// does not outlive it.
        /// </summary>
        public TacSimSecondPress(Func<bool> isOpen = null)
        {
            _isOpen = isOpen;
        }

        /// <summary>True while a press of any kind waits here.</summary>
        public bool Waits => _waiting == this && Time.unscaledTime <= _until && (!_wasOpen || _isOpen());

        public bool IsArmed(string sends, string names = "")
        {
            return Waits && !string.IsNullOrEmpty(sends) &&
                   string.Equals(_sends, sends, StringComparison.Ordinal) &&
                   string.Equals(_names, names ?? string.Empty, StringComparison.Ordinal);
        }

        /// <summary>
        /// True on the second press of the same command for the same thing. The first press waits, and
        /// <paramref name="show"/> draws the button as waiting (true) or at rest (false).
        /// </summary>
        public bool Press(string sends, string names = "", Action<bool> show = null)
        {
            if (string.IsNullOrEmpty(sends)) return false;
            bool second = IsArmed(sends, names);
            DropWaiting();
            if (second) return true;
            _sends = sends;
            _names = names ?? string.Empty;
            _until = Time.unscaledTime + WindowSeconds;
            _show = show;
            _wasOpen = _isOpen != null && _isOpen();
            _waiting = this;
            show?.Invoke(true);
            return false;
        }

        /// <summary>The same, for a button whose label alone says that it waits.</summary>
        public bool Press(string sends, string names, Button button, string restLabel, string waitsLabel)
        {
            Text label = button != null ? button.GetComponentInChildren<Text>() : null;
            return Press(sends, names, waits =>
            {
                if (label != null) label.text = waits ? waitsLabel : restLabel;
            });
        }

        /// <summary>For an act that spends. The first press puts the total on the button.</summary>
        public bool PressToPay(string sends, string total, Text label)
        {
            string rest = label != null ? label.text : string.Empty;
            return Press(sends, total, waits => ShowTotal(label, waits, total, rest));
        }

        /// <summary>The same button, drawn again with the label that it has at rest.</summary>
        public void RedrawnToPay(string sends, string total, Text label)
        {
            string rest = label != null ? label.text : string.Empty;
            Redrawn(sends, total, waits => ShowTotal(label, waits, total, rest));
        }

        private static void ShowTotal(Text label, bool waits, string total, string rest)
        {
            if (label == null) return;
            string asks = $"CONFIRM ({total})";
            // Its row can show another amount or another listing by now, with a label of its own.
            if (waits) label.text = asks;
            else if (label.text == asks) label.text = rest;
        }

        /// <summary>A button drawn again takes over the wait of the one it replaces.</summary>
        public void Redrawn(string sends, string names, Action<bool> show)
        {
            if (!IsArmed(sends, names)) return;
            _show = show;
            show?.Invoke(true);
        }

        public void Disarm()
        {
            if (_waiting == this) DropWaiting();
        }

        /// <summary>Drops the wait of whichever desk holds it.</summary>
        public static void DropWaiting()
        {
            var was = _waiting;
            _waiting = null;
            if (was == null) return;
            var show = was._show;
            was._show = null;
            show?.Invoke(false);
        }

        /// <summary>Puts a button back at rest when its time is over.</summary>
        public static void Tick()
        {
            if (_waiting != null && !_waiting.Waits) DropWaiting();
        }
    }
}
