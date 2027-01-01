using System;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// How large the interface is drawn, and the smallest window. The screens are designed on a board of 1600 by 900
    /// (`docs/interface/11-unity-hud-assessment.md`). At 100% one unit of the board is one pixel, so 100% fills the smallest window. A larger scale
    /// needs a window that still holds a whole board.
    /// </summary>
    public static class TacSimScreenFit
    {
        public const int BoardWidth = 1600;
        public const int BoardHeight = 900;
        /// <summary>What Windows needs around the picture of a window: the edges, and the title with the taskbar.</summary>
        private const int FrameWidth = 16;
        private const int FrameHeight = 90;
        public const int MinPct = 75;
        public const int MaxPct = 200;
        /// <summary>The choice that follows the window: always the largest scale that shows a whole board.</summary>
        public const int FollowsWindow = 0;

        /// <summary>The largest scale at which the window holds a whole board. A window under the smallest one has less than 100.</summary>
        public static int LargestPct(int windowWidth, int windowHeight)
        {
            if (windowWidth <= 0 || windowHeight <= 0) return 100;
            long pct = Math.Min(windowWidth * 100L / BoardWidth, windowHeight * 100L / BoardHeight);
            return (int)Math.Max(25L, Math.Min(MaxPct, pct));
        }

        /// <summary>The scale to draw with, from what the player chose. The choice stays when a smaller window cannot hold it.</summary>
        public static int PctFor(int chosen, int windowWidth, int windowHeight)
        {
            int largest = LargestPct(windowWidth, windowHeight);
            return chosen == FollowsWindow ? largest : Math.Min(Mathf.Clamp(chosen, MinPct, MaxPct), largest);
        }

        /// <summary>
        /// 1600 by 900, or what the frame of the window and the taskbar leave of a smaller monitor. There the board is drawn smaller. A
        /// maximized window is not under this, so nothing takes it out of that.
        /// </summary>
        public static TacSimResolutionChoice SmallestWindow(int monitorWidth, int monitorHeight) => new TacSimResolutionChoice(
            monitorWidth > 0 ? Math.Min(BoardWidth, monitorWidth - FrameWidth) : BoardWidth,
            monitorHeight > 0 ? Math.Min(BoardHeight, monitorHeight - FrameHeight) : BoardHeight);

        /// <summary>Whether a window of 1600 by 900 fits on the monitor. Where it does not, the client starts in full screen.</summary>
        public static bool HoldsBoard(int monitorWidth, int monitorHeight)
        {
            var smallest = SmallestWindow(monitorWidth, monitorHeight);
            return smallest.Width == BoardWidth && smallest.Height == BoardHeight;
        }

        public static void Set(CanvasScaler scaler, float scale)
        {
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ConstantPixelSize;
            bool other = scaler.scaleFactor != scale;
            scaler.scaleFactor = scale;
            // Else Unity turns the colors to linear light in 8 bits, where the dark ones of the palette all fall on two or three steps.
            var canvas = scaler.GetComponent<Canvas>();
            if (canvas != null)
            {
                canvas.vertexColorAlwaysGammaSpace = true;
                // The scaler tells it only in its next frame, and what is drawn again below would still be drawn at the scale of before.
                if (other) canvas.scaleFactor = scale;
            }
            if (!other) return;
            var texts = scaler.GetComponent<TacSimTextsAtScale>();
            if (texts == null) texts = scaler.gameObject.AddComponent<TacSimTextsAtScale>();
            texts.DrawAgain();
            // The lines are whole pixels, so each scale has a mesh of its own.
            foreach (var chrome in scaler.GetComponentsInChildren<TacSimChrome>(true)) chrome.Redraw();
        }
    }

    /// <summary>
    /// Draws all texts of a canvas again at another scale of the screen. The engine does that for new words or a new box alone, and the letters of
    /// before would only be made larger, and blurred.
    /// </summary>
    internal sealed class TacSimTextsAtScale : MonoBehaviour
    {
        /// <summary>What stands at the right or in the middle has its new place only after the next frame, and the letters stand on whole pixels of that.</summary>
        private const int Frames = 2;
        private int _left;

        /// <summary>Now, and once more when all has its new place.</summary>
        internal void DrawAgain()
        {
            _left = Frames;
            enabled = true;
            Draw();
        }

        private void LateUpdate() => Follow();

        internal void Follow()
        {
            if (_left > 0 && --_left == 0) Draw();
            if (_left == 0) enabled = false;
        }

        private void Draw()
        {
            foreach (var text in GetComponentsInChildren<Text>()) text.SetVerticesDirty();
        }
    }
}
