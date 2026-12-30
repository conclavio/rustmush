using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// Every place the player can type. A field is added here as it is made, so the hotkeys are held back for it
    /// with no second list to keep. The Content Studio keeps its own.
    /// </summary>
    public static class TacSimTextFields
    {
        private static readonly List<InputField> _all = new List<InputField>();

        public static InputField AddTo(GameObject go) => Add(go.AddComponent<InputField>());

        /// <summary>The same for a field whose words stay when it gets the keys.</summary>
        internal static InputField AddLineTo(GameObject go) => Add(go.AddComponent<TacSimLineField>());

        private static InputField Add(InputField field)
        {
            _all.Add(field);
            return field;
        }

        public static bool AnyFocused
        {
            get
            {
                _all.RemoveAll(field => field == null);
                foreach (var field in _all)
                    if (field.isFocused) return true;
                return false;
            }
        }
    }

    /// <summary>
    /// A field whose words stay when it gets the keys. The engine selects all of them then, so that the next letter would take the
    /// place of what the player had begun.
    /// </summary>
    internal sealed class TacSimLineField : InputField
    {
        /// <summary>The engine gives the keys to the field in here. Only that moves the cursor at the end of a frame.</summary>
        protected override void LateUpdate()
        {
            int from = selectionAnchorPosition, to = selectionFocusPosition;
            base.LateUpdate();
            if (selectionAnchorPosition != from || selectionFocusPosition != to) MoveTextEnd(shift: false);
        }
    }
}
