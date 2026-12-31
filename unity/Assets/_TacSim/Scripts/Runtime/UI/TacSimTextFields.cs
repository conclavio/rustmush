using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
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

        public static InputField AddTo(GameObject go) => Add(go.AddComponent<TacSimPlainField>());

        /// <summary>The same for a field whose words stay when it gets the keys.</summary>
        internal static InputField AddLineTo(GameObject go) => Add(go.AddComponent<TacSimLineField>());

        private static InputField Add(InputField field)
        {
            _all.Add(field);
            return field;
        }

        public static bool AnyFocused => Focused != null;

        /// <summary>The field that has the keys, or null.</summary>
        internal static InputField Focused
        {
            get
            {
                _all.RemoveAll(field => field == null);
                return _all.Find(field => field.isFocused);
            }
        }
    }

    /// <summary>In every field inside of this, Esc leaves the field and the typed words stay.</summary>
    internal sealed class TacSimEscKeepsWords : MonoBehaviour { }

    /// <summary>
    /// The engine takes the typed words back on Esc. Inside of <see cref="TacSimEscKeepsWords"/> it does not: Esc is like a click beside the
    /// field there, and whoever keeps the words hears what the player typed.
    /// </summary>
    internal sealed class TacSimPlainField : InputField
    {
        private readonly Event _key = new Event();

        public override void OnUpdateSelected(BaseEventData eventData)
        {
            if (!isFocused || !Input.GetKeyDown(KeyCode.Escape) || GetComponentInParent<TacSimEscKeepsWords>() == null)
            {
                base.OnUpdateSelected(eventData);
                return;
            }
            // The letters that came in the same frame count too.
            while (Event.PopEvent(_key))
                if (_key.rawType == EventType.KeyDown && _key.keyCode != KeyCode.Escape) ProcessEvent(_key);
            // A key alone changes the text and not what stands in the box.
            ForceLabelUpdate();
            DeactivateInputField();
            eventData.Use();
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
