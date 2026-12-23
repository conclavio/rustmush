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

        public static InputField AddTo(GameObject go)
        {
            var field = go.AddComponent<InputField>();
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
}
