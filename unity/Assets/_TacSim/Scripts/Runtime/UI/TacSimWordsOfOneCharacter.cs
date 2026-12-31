using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// Whose words stand in the boxes of a window. They outlive the end of a session, because the same character can come back. Another one
    /// does not find them, and cannot send them as their own.
    /// </summary>
    internal sealed class TacSimWordsOfOneCharacter
    {
        private string _whom;

        /// <summary>Empties every box of <paramref name="window"/> when another character plays than the one who wrote there, and says whether it did.</summary>
        /// <param name="now">Who plays, or null while nobody does. Then the words wait.</param>
        internal bool Follow(string now, GameObject window)
        {
            if (string.IsNullOrEmpty(now) || now == _whom) return false;
            bool isAnother = _whom != null;
            _whom = now;
            if (isAnother)
                foreach (var box in window.GetComponentsInChildren<InputField>(true)) box.text = string.Empty;
            return isAnother;
        }
    }
}
