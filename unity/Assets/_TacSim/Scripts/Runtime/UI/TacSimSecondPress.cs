using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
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

        /// <summary>How much of the time for the second press is left, from 1 down to 0.</summary>
        public float TimeLeft => Waits ? Mathf.Clamp01((_until - Time.unscaledTime) / WindowSeconds) : 0f;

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
            if (second)
            {
                LetGo(sends);
                return true;
            }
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
                TacSimKitLook.Dress(button, waits, false, () => TimeLeft);
            });
        }

        // ── The way out of the client ──

        /// <summary>The lines that go out with this press, and in which frame.</summary>
        private static readonly List<string> Going = new List<string>();
        private static float _goingAt;
        /// <summary>The wait of an act whose button has no words of its own.</summary>
        private static readonly TacSimSecondPress Plain = new TacSimSecondPress();

        /// <summary>
        /// Lets these lines out, once each and in this frame only: the player has pressed twice for them, or typed them.
        /// </summary>
        public static void LetGo(string lines)
        {
            Going.Clear();
            Going.AddRange((lines ?? string.Empty).Split('\n').Select(line => line.Trim()));
            _goingAt = Time.unscaledTime;
        }

        /// <summary>
        /// Whether `line` was let out, or needs no second press by the server's list. A run of acts that goes out one by one
        /// asks at its start.
        /// </summary>
        public static bool MayGo(string line) =>
            TacSimServerAct.Of(line) == null || (Time.unscaledTime == _goingAt && Going.Remove(line.Trim()));

        /// <summary>
        /// Whether `line` goes out now. One that spends or ends something and that no window has asked for waits here for its
        /// second press, and <paramref name="tell"/> hears what it does (Q-53-7).
        /// </summary>
        public static bool GoesOut(string line, Action<string> tell)
        {
            if (MayGo(line)) return true;
            string sends = line.Trim();
            string does = TacSimServerAct.Of(line).Says;
            if (Plain.Press(sends, does)) return MayGo(line);
            tell($"Press again to send: {does} ({sends})");
            return false;
        }

        /// <summary>Whether `line` waits there for its second press.</summary>
        public static bool Asks(string line) => Plain.Waits && string.Equals(Plain._sends, line?.Trim(), StringComparison.Ordinal);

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

        private void ShowTotal(Text label, bool waits, string total, string rest)
        {
            if (label == null) return;
            string asks = $"CONFIRM ({total})";
            // Its row can show another amount or another listing by now, with a label of its own.
            if (waits) label.text = asks;
            else if (label.text == asks) label.text = rest;
            TacSimKitLook.Dress(label.transform.parent != null ? label.transform.parent.GetComponent<Button>() : null, waits, false, () => TimeLeft);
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
