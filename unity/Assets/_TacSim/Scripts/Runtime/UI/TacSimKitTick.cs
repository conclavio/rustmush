using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    internal enum TacSimTick
    {
        Off, On,
        /// <summary>It cannot be picked now. A sentence of the owner says why.</summary>
        Cannot,
        /// <summary>It was picked and has gone out, and no answer has come.</summary>
        Sent
    }

    /// <summary>
    /// A box that is ticked or not, for a row of a table that can be picked beside others. Each state has a shape of its own, so that none rests on
    /// its color: empty, with a tick, without a line, and dashed. It takes no press: the row does.
    /// </summary>
    internal sealed class TacSimKitTick
    {
        internal const float Size = 18f;
        internal const string Name = "Tick", MarkName = "TickMark";
        private const float Radius = 3f, Mark = 16f, Line = 1.5f;

        private readonly TacSimChrome _chrome;
        private readonly Image _mark;

        internal TacSimKitTick(Transform parent)
        {
            Root = TacSimLogPanel.Framed(parent, Name, Radius, TacSimBarParts.Clear, TacSimPalette.ControlBorder);
            Root.anchorMin = Root.anchorMax = Root.pivot = Vector2.up;
            Root.sizeDelta = new Vector2(Size, Size);
            _chrome = Root.GetComponent<TacSimChrome>();
            Root.GetComponent<Image>().raycastTarget = false;
            _mark = TacSimPanelShapes.Put(Root, TacSimPanelShape.Check, Mark, TacSimPalette.Cyan);
            _mark.name = MarkName;
            TacSimPanelColumn.Stand(_mark.rectTransform, (Size - Mark) / 2f, (Size - Mark) / 2f, Mark, Mark);
        }

        internal RectTransform Root { get; }
        internal TacSimTick State { get; private set; }

        internal static string WordsOf(TacSimTick state) => state == TacSimTick.On ? "[x]" : state == TacSimTick.Sent ? "[sent]" : state == TacSimTick.Cannot ? "[-]" : "[ ]";

        internal void Show(TacSimTick state)
        {
            State = state;
            bool isOn = state == TacSimTick.On, isSent = state == TacSimTick.Sent;
            TacSimKitWords.Switch(_mark, isOn || isSent);
            _mark.color = isSent ? TacSimPalette.TextMuted : TacSimPalette.Cyan;
            _chrome.Wear(state == TacSimTick.Cannot ? new TacSimSkin(TacSimPalette.Raised(0.08f), TacSimBarParts.Clear)
                : isOn ? new TacSimSkin(TacSimPalette.SelectedFill, TacSimPalette.Cyan, Line)
                : new TacSimSkin(TacSimBarParts.Clear, isSent ? TacSimPalette.Cyan : TacSimPalette.Raised(0.60f), Line), isSent);
        }
    }
}
