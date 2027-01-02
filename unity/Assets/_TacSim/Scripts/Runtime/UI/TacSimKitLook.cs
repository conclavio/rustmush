using System;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// How a button of the kit looks in each state (`docs/interface/12-unity-hud-second-round.md`, board Kit-buttons). A state shows by its
    /// words and by its shape: a filled button waits, a dashed one has gone or is unknown, and one without a line is off.
    /// </summary>
    internal static class TacSimKitLook
    {
        private static readonly Color Clear = new Color(0f, 0f, 0f, 0f);
        /// <summary>The width of the line of one that leads, at 100%. Every other line is one pixel, and two from 175% on.</summary>
        internal const float LeadsLine = 2f;

        /// <param name="onRaised">It stands on a raised card, where the fill of a button that is off would not be seen: it is as dark as the panel there.</param>
        internal static (TacSimSkin Skin, Color Words, bool Dashed) Of(TacSimKitKind kind, TacSimKitState state, bool over, bool held, bool onRaised = false)
        {
            bool ends = kind == TacSimKitKind.Destructive;
            switch (state)
            {
                case TacSimKitState.Armed:
                    return ends
                        ? (new TacSimSkin(TacSimPalette.Red, TacSimPalette.Red), TacSimPalette.OnRed, false)
                        : (new TacSimSkin(TacSimPalette.Text, TacSimPalette.Text), TacSimPalette.OnLight, false);
                case TacSimKitState.Sent: return (new TacSimSkin(Clear, TacSimPalette.Raised(0.40f)), TacSimPalette.TextMuted, true);
                case TacSimKitState.Off: return (new TacSimSkin(onRaised ? TacSimPalette.PanelSolid : TacSimPalette.Raised(0.08f), Clear), TacSimPalette.TextOff, false);
                case TacSimKitState.Unknown: return (new TacSimSkin(Clear, TacSimPalette.Raised(0.30f)), TacSimPalette.TextOff, true);
            }
            if (kind == TacSimKitKind.Quest) return Filled(TacSimPalette.Amber, TacSimPalette.OnAmber, over, held);
            if (kind == TacSimKitKind.Bright)
            {
                // It is as light as words already, so the pointer brings it to white.
                var (bright, ink, _) = Filled(TacSimPalette.Text, TacSimPalette.OnLight, false, held);
                return (over && !held ? new TacSimSkin(Color.white, Color.white) : bright, ink, false);
            }
            if (kind == TacSimKitKind.Ready) return Filled(TacSimPalette.Green, TacSimPalette.OnGreen, over, held);
            if (kind == TacSimKitKind.Way)
                return (new TacSimSkin(held ? TacSimPalette.OnPanel(TacSimPalette.Amber, 0.22f) : over ? TacSimPalette.OnPanel(TacSimPalette.Amber, 0.12f) : Clear, TacSimPalette.Amber),
                    TacSimPalette.Amber, false);
            if (kind == TacSimKitKind.Leads)
                return (new TacSimSkin(held ? TacSimPalette.Raised(0.22f) : over ? TacSimPalette.Raised(0.10f) : Clear, TacSimPalette.Text, LeadsLine), TacSimPalette.Text, false);
            var line = ends ? TacSimPalette.OnPanel(TacSimPalette.Red, 0.55f) : over || held ? TacSimPalette.Raised(0.60f) : TacSimPalette.ControlBorder;
            return (new TacSimSkin(held ? TacSimPalette.Raised(0.22f) : over ? TacSimPalette.Raised(0.10f) : Clear, line), ends ? TacSimPalette.Red : TacSimPalette.Text, false);
        }

        private static (TacSimSkin Skin, Color Words, bool Dashed) Filled(Color rest, Color words, bool over, bool held)
        {
            var fill = held ? TacSimPalette.Mix(words, 0.14f, rest) : over ? TacSimPalette.Mix(TacSimPalette.Text, 0.30f, rest) : rest;
            return (new TacSimSkin(fill, fill), words, false);
        }

        /// <summary>The line between the name and the price.</summary>
        internal static Color PriceRule(TacSimKitKind kind, TacSimKitState state)
        {
            if (state == TacSimKitState.Off) return TacSimPalette.Raised(0.16f);
            var (skin, words, _) = Of(kind, state, false, false);
            return skin.Fill.a > 0f ? TacSimPalette.Mix(words, 0.35f, skin.Fill) : TacSimPalette.Raised(0.30f);
        }

        /// <summary>The bar at the foot of a button that waits. It is opaque, since one that is see-through comes out too bright.</summary>
        internal static Color Bar(TacSimSkin on) => TacSimPalette.Mix(TacSimPalette.OnLight, 0.60f, on.Fill);

        /// <summary>
        /// Gives a button of an older window the look of one that waits or that has gone, and takes it off again. Its color and its
        /// words stay its own, and it goes back by itself when its words change. Call it after the words are written.
        /// </summary>
        /// <param name="timeLeft">From 1 down to 0, while it waits.</param>
        internal static void Dress(Button button, bool armed, bool isSent, Func<float> timeLeft)
        {
            if (button == null) return;
            var on = button.GetComponent<TacSimKitDress>();
            if (on == null)
            {
                if (!armed && !isSent || button.GetComponent<TacSimChrome>() == null) return;
                on = button.gameObject.AddComponent<TacSimKitDress>();
            }
            on.Put(armed ? TacSimKitState.Armed : isSent ? TacSimKitState.Sent : TacSimKitState.Rest, timeLeft);
        }
    }

    /// <summary>What <see cref="TacSimKitLook.Dress"/> puts on a button.</summary>
    internal sealed class TacSimKitDress : MonoBehaviour
    {
        /// <summary>Some of the older buttons have two lines of words down to their foot, which the bar may not cover.</summary>
        private const float BarHeight = 2f;

        private TacSimKitState _state;
        private Func<float> _timeLeft;
        private string _says;

        internal void Put(TacSimKitState state, Func<float> timeLeft)
        {
            if (state == TacSimKitState.Rest && _state == TacSimKitState.Rest) return;
            _state = state;
            _timeLeft = timeLeft;
            _says = Label;
            Draw();
        }

        private string Label
        {
            get
            {
                var label = GetComponentInChildren<Text>();
                return label != null ? label.text : null;
            }
        }

        private void LateUpdate() => Follow();

        internal void Follow()
        {
            if (_state == TacSimKitState.Rest) return;
            // The button of a pool can stand for another act by now.
            if (Label != _says || _state == TacSimKitState.Armed && _timeLeft() <= 0f) _state = TacSimKitState.Rest;
            else if (_state != TacSimKitState.Armed) return;
            Draw();
        }

        private void Draw()
        {
            var chrome = GetComponent<TacSimChrome>();
            var touch = GetComponent<TacSimButtonTouch>();
            // An order can go off while its button waits. Then the button looks off, and it waits again when the order comes back in time.
            if (_state == TacSimKitState.Rest || _state == TacSimKitState.Armed && !GetComponent<Button>().IsInteractable())
            {
                chrome.Wear(null);
                if (touch != null) touch.Say(null);
                return;
            }
            var (skin, words, dashed) = TacSimKitLook.Of(chrome.IsRed ? TacSimKitKind.Destructive : TacSimKitKind.Normal, _state, false, false);
            chrome.BarHeight = BarHeight;
            chrome.Wear(skin, dashed, _state == TacSimKitState.Armed ? _timeLeft() : 0f, TacSimKitLook.Bar(skin));
            if (touch != null) touch.Say(words);
        }
    }
}
