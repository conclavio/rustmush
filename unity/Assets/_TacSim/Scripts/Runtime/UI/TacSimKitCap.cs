using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>The cap of a key before the name of an act. While the key does nothing it is dim, in the same place and as wide.</summary>
    internal sealed class TacSimKitCap
    {
        internal const float Size = 22f;
        private const float Air = 10f;

        private readonly Text _letters;
        private readonly TacSimChrome _chrome;
        private readonly Color? _ink;
        private float _scale;

        /// <param name="ink">For a key that says more than its name, such as red for one that is short of something.</param>
        internal TacSimKitCap(Transform parent, Font font, string key, Color? ink = null)
        {
            _ink = ink;
            Root = TacSimBarParts.Cap(parent, font, key, out float width, Size, ink);
            _letters = Root.GetComponentInChildren<Text>();
            _chrome = Root.GetComponent<TacSimChrome>();
            (Width, _scale) = (width, _letters.pixelsPerUnit);
        }

        internal RectTransform Root { get; }
        internal string Key => _letters.text;
        internal float Width { get; private set; }
        internal bool IsDim { get; private set; }

        /// <summary>Another key.</summary>
        internal void Say(string key)
        {
            if (_letters.text == key && _scale == _letters.pixelsPerUnit) return;
            _letters.text = key;
            (Width, _scale) = (Mathf.Max(Size, Mathf.Ceil(_letters.preferredWidth) + Air), _letters.pixelsPerUnit);
        }

        internal void Dim(bool on)
        {
            if (IsDim == on) return;
            IsDim = on;
            _letters.color = on ? TacSimPalette.TextOff : _ink ?? TacSimPalette.Text;
            _chrome.Wear(on ? new TacSimSkin(TacSimSkin.Button.Fill, TacSimPalette.Hairline) : _ink is { } line ? new TacSimSkin(TacSimSkin.Button.Fill, line) : (TacSimSkin?)null);
        }
    }
}
