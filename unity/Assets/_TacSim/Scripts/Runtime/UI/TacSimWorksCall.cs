using System;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The band of the quest under the title of every section of the works: what the quest wants now, and its one act. The act is that of the order
    /// itself, on the one desk of the tab, so the band, the strip and the list have one state of it (<see cref="TacSimTradeCall.OnWorks"/>).
    /// </summary>
    internal sealed class TacSimWorksCall : ITacSimDeskBand
    {
        /// <summary>The name of the band and of its button in the scene.</summary>
        internal const string Name = "WorksCall", ActName = "WorksCallAct";

        private readonly TacSimHudController _hud;
        private readonly TacSimWorksOrders _orders;
        private readonly TacSimCallBand _band;

        internal TacSimWorksCall(TacSimHudController hud, TacSimWorksOrders orders, Font font)
        {
            (_hud, _orders) = (hud, orders);
            _band = new TacSimCallBand(hud.Works.Host.BandInto, font, Name, ActName, hud.Works.Acts);
            _band.Root.gameObject.AddComponent<TacSimWorksClock>().On = () =>
            {
                if (Call is { CountsDown: true }) _hud.Works.Draw();
            };
        }

        /// <summary>What it says now, or null.</summary>
        internal TacSimTradeCall Call => _band.Call;
        internal TacSimKitButton Button => _band.Button;
        public string Words => _band.Words;

        public float Draw(string section, float width) => _band.Draw(TacSimTradeCall.OnWorks(_hud, _hud.Works.Section, _orders.Open), width);
    }

    /// <summary>Tells a part of the works of each second while it can be seen.</summary>
    internal sealed class TacSimWorksClock : MonoBehaviour
    {
        internal Action On;
        private float _next;

        private void LateUpdate()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 1f;
            On?.Invoke();
        }
    }
}
