using System.Collections.Generic;
using System.Text.RegularExpressions;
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

        /// <summary>The same for a box of many lines.</summary>
        internal static TacSimAreaField AddAreaTo(GameObject go) => (TacSimAreaField)Add(go.AddComponent<TacSimAreaField>());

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

    /// <summary>
    /// A box of many lines for words that go out as one. Enter does nothing in it, and a pasted line break or tab is a space at once, so that what stands
    /// there is what goes out. Esc is as in every field: it leaves the box, and the next one closes the window.
    /// </summary>
    internal sealed class TacSimAreaField : TacSimPlainField
    {
        /// <summary>What was pasted, or typed in one go by a way of writing that the system brings.</summary>
        protected override void Append(string input) => base.Append(OneLine(input));

        /// <summary>One letter. The engine sends Enter and Tab here too in a field of many lines.</summary>
        protected override void Append(char input)
        {
            if (input != '\n' && input != '\r' && input != '\t') base.Append(input);
        }

        internal static string OneLine(string words) => Regex.Replace(words ?? string.Empty, @" *[\r\n\t]+ *", " ");

        /// <summary>The engine selects everything when it gives the keys to the field, and the next letter would take the place of all of it. The cursor stays where it was.</summary>
        protected override void LateUpdate()
        {
            int from = selectionAnchorPosition, to = selectionFocusPosition;
            base.LateUpdate();
            if (selectionAnchorPosition == from && selectionFocusPosition == to) return;
            (selectionAnchorPosition, selectionFocusPosition) = (from, to);
        }

        /// <summary>For the tests and the pictures: as if it came from the clipboard. The engine draws the words again after each key.</summary>
        internal void Paste(string words)
        {
            Append(words);
            ForceLabelUpdate();
        }
    }
}
