using System;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>The band of the quest over the views of the Exchange. It counts the seconds that its words and the reason of its act name.</summary>
    internal sealed class TacSimTradeCallView : ITacSimTradeCall
    {
        /// <summary>The name of the band and of its button in the scene.</summary>
        internal const string Name = "TradeCall", ActName = "TradeCallAct";

        private readonly TacSimHudController _hud;
        private readonly TacSimCallBand _band;
        private (TacSimTradeView View, float Width) _drawn;

        /// <param name="send">Sends the line of an act.</param>
        internal TacSimTradeCallView(TacSimHudController hud, RectTransform into, Font font, Action<string> send)
        {
            _hud = hud;
            _band = new TacSimCallBand(hud, into, font, Name, ActName, send, Redraw);
            _band.Root.gameObject.AddComponent<TacSimTradeCallClock>().On = this;
        }

        /// <summary>What it says now, or null.</summary>
        internal TacSimTradeCall Call => _band.Call;
        /// <summary>The label of its act, also while it is on its way, or nothing.</summary>
        internal string ActLabel => _band.Button.Label;
        internal TacSimKitButton Button => _band.Button;
        public string Words => _band.Words;

        public float Draw(TacSimTradeView view, float width)
        {
            _drawn = (view, width);
            return _band.Draw(TacSimTradeCall.Of(_hud, view), width);
        }

        /// <summary>The reason of an act that is off can say how long that still takes, and so can the words. For those the band alone is drawn again.</summary>
        internal void Tick()
        {
            if (Call?.Act?.Reason != null) Redraw();
            else if (Call is { CountsDown: true } && IsSeen)
            {
                float height = _band.Root.sizeDelta.y;
                if (Draw(_drawn.View, _drawn.Width) != height) Redraw();
            }
        }

        private bool IsSeen => _hud.Terminal != null && _hud.Terminal.IsSeen;

        private void Redraw()
        {
            if (IsSeen) _hud.Exchange.Draw();
        }
    }

    /// <summary>Tells the band of each second.</summary>
    internal sealed class TacSimTradeCallClock : MonoBehaviour
    {
        internal TacSimTradeCallView On;
        private float _next;

        private void LateUpdate()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 1f;
            On?.Tick();
        }
    }
}
