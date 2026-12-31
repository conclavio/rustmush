using System.Collections.Generic;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// Every place the player can type. A field is added here as it is made, so the hotkeys are held back for it
    /// with no second list to keep, and so that Esc is the same in all of them (<see cref="TacSimPlainField"/>).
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

        /// <summary>
        /// The Esc of this frame was for a field, which has let go of the keys by now. For a window that hears Esc by itself because there is
        /// no HUD that does (<see cref="TacSimHudController.HandleEscape"/>).
        /// </summary>
        internal static bool TookEsc => _tookEscIn == Time.frameCount;
        private static int _tookEscIn = -1;
        internal static void NoteEsc() => _tookEscIn = Time.frameCount;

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

    /// <summary>
    /// The one place that says what Esc does in a field. The engine would put the old words back, and tell of them as if they were typed. Here
    /// Esc is like a click beside the field: the typed words stay, and whoever keeps them hears these and no others.
    /// </summary>
    internal class TacSimPlainField : InputField
    {
        private readonly Event _key = new Event();

        public override void OnUpdateSelected(BaseEventData eventData)
        {
            if (!isFocused || !Input.GetKeyDown(KeyCode.Escape))
            {
                base.OnUpdateSelected(eventData);
                return;
            }
            // The letters that came in the same frame count too.
            while (Event.PopEvent(_key))
                if (_key.rawType == EventType.KeyDown && _key.keyCode != KeyCode.Escape) ProcessEvent(_key);
            // A key alone changes the text and not what stands in the box.
            ForceLabelUpdate();
            TacSimTextFields.NoteEsc();
            DeactivateInputField();
            eventData.Use();
        }
    }

    /// <summary>
    /// A field whose words stay when it gets the keys. The engine selects all of them then, so that the next letter would take the
    /// place of what the player had begun.
    /// </summary>
    internal sealed class TacSimLineField : TacSimPlainField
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
