using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// How much of something is left, in three steps of a fixed length, for a thing that nobody knows in percent. The word beside it says the same.
    /// </summary>
    internal sealed class TacSimKitSteps
    {
        internal const int Most = 3;
        internal const float Step = 16f, Height = 5f, Gap = 2f, Width = Most * Step + (Most - 1) * Gap;

        private readonly Image[] _steps = new Image[Most];

        internal TacSimKitSteps(Transform parent, string name = "KitSteps")
        {
            Root = TacSimKitChoices.Root(parent, name);
            Root.sizeDelta = new Vector2(Width, Height);
            for (int i = 0; i < Most; i++)
            {
                _steps[i] = TacSimBarParts.Box(Root, $"Step{i + 1}").gameObject.AddComponent<Image>();
                _steps[i].raycastTarget = false;
                TacSimKitWords.Stand(_steps[i].rectTransform, i * (Step + Gap), 0f, Step, Height);
            }
        }

        internal RectTransform Root { get; }
        internal int Left { get; private set; }

        /// <param name="left">From 3, all of it, down to 0.</param>
        internal void Show(int left)
        {
            Left = Mathf.Clamp(left, 0, Most);
            for (int i = 0; i < Most; i++) _steps[i].color = i < Left ? TacSimPalette.TextSecondary : TacSimPalette.Track;
        }
    }
}
