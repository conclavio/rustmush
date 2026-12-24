using TacSim.Net;
using TacSim.Space;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// Draws a button from the row of its order (doc 53 unit CL.8e, Q-53-1): on, off with the server's reason, or
    /// not there. Unity tells nobody of a click on a button that is off, so this hears that click and gives the reason.
    /// </summary>
    public sealed class TacSimOrderButton : MonoBehaviour, IPointerClickHandler
    {
        private SpaceFlightController _space;

        /// <summary>Why the order is off, or null.</summary>
        public string Reason { get; private set; }

        /// <summary>
        /// <paramref name="also"/> is false when the order would change nothing, for example a lock on the ship that
        /// is locked. With <paramref name="keepPlace"/> the button is not hidden when there is no such order: it has a place of its own, or its panel decides when to show it.
        /// </summary>
        public static void Show(Button button, SpaceFlightController space, string line, bool also = true, bool keepPlace = false) =>
            Show(button, space, new[] { line }, also, keepPlace);

        /// <summary>A button that gives several orders at once. All of them must be on.</summary>
        public static void Show(Button button, SpaceFlightController space, string[] lines, bool also = true, bool keepPlace = false) =>
            Show(button, space, space != null ? space.OrderGate(lines) : TacSimSpaceOrders.Gate(null, lines[0]), also, keepPlace);

        public static void Show(Button button, SpaceFlightController space, PortGateButton gate, bool also = true, bool keepPlace = false)
        {
            if (button == null) return;
            button.interactable = gate.Interactable && also;
            if (!keepPlace) button.gameObject.SetActive(gate.Offered);
            var self = button.GetComponent<TacSimOrderButton>();
            if (self == null) self = button.gameObject.AddComponent<TacSimOrderButton>();
            self._space = space;
            self.Reason = gate.Interactable ? null : gate.Reason;
        }

        /// <summary>The button stands for something else now, so the old reason is gone.</summary>
        public static void Clear(Button button)
        {
            var self = button.GetComponent<TacSimOrderButton>();
            if (self != null) self.Reason = null;
        }

        public void OnPointerClick(PointerEventData eventData) => Tell();

        /// <summary>Gives the reason to the player, if the order is off.</summary>
        public void Tell()
        {
            if (_space != null) _space.TellRefusal(Reason);
        }
    }
}
