using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    internal enum TacSimPanelShape { Check, ChevronLeft, ChevronRight, ChevronDown, ChevronUp, ThinRing, ThinDashedRing, Disc, Ring }

    /// <summary>
    /// The shapes of the side panel, which are larger than those of <see cref="TacSimBarParts"/> and have thinner lines. Corners of a
    /// box end at 12 pixels, so what has to be round at every size of the interface is one of these.
    /// </summary>
    internal static class TacSimPanelShapes
    {
        private const int Size = 64;
        private static readonly Dictionary<TacSimPanelShape, Sprite> Made = new Dictionary<TacSimPanelShape, Sprite>();

        internal static Sprite Of(TacSimPanelShape shape)
        {
            if (Made.TryGetValue(shape, out var made) && made != null) return made;
            // It is drawn at a third of its size at 100%, so it needs its smaller copies.
            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, true) { name = $"TacSimPanelShape_{shape}", filterMode = FilterMode.Trilinear, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[Size * Size];
            for (int y = 0; y < Size; y++)
                for (int x = 0; x < Size; x++)
                    pixels[y * Size + x] = new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * Covered(shape, x, y)));
            texture.SetPixels32(pixels);
            texture.Apply(true, false);
            made = Sprite.Create(texture, new Rect(0f, 0f, Size, Size), new Vector2(0.5f, 0.5f), 100f);
            Made[shape] = made;
            return made;
        }

        /// <summary>One in its own object, of this size, at the upper left corner of what it is in. It takes no mouse.</summary>
        internal static Image Put(Transform parent, TacSimPanelShape shape, float size, Color color)
        {
            var image = TacSimBarParts.Box(parent, shape.ToString()).gameObject.AddComponent<Image>();
            image.sprite = Of(shape);
            image.color = color;
            image.raycastTarget = false;
            TacSimKitWords.Stand(image.rectTransform, 0f, 0f, size, size);
            return image;
        }

        /// <summary>How much of a pixel the shape covers, from 4 by 4 points in it, so that its edge is smooth.</summary>
        internal static float Covered(TacSimPanelShape shape, int x, int y)
        {
            int inside = 0;
            for (int part = 0; part < 16; part++)
                if (Has(shape, (x + (part % 4 + 0.5f) / 4f) / Size * 2f - 1f, (y + (part / 4 + 0.5f) / 4f) / Size * 2f - 1f)) inside++;
            return inside / 16f;
        }

        /// <summary>Whether the shape has this point. The middle is 0, the edges are at 1, and y goes up.</summary>
        private static bool Has(TacSimPanelShape shape, float x, float y)
        {
            float far = Mathf.Sqrt(x * x + y * y);
            switch (shape)
            {
                // The path of the board: 5, 9.4 to 7.7, 12.1 to 13.2, 6.4 in a square of 18.
                case TacSimPanelShape.Check: return Near(x, y, -0.444f, -0.044f, -0.144f, -0.344f) <= 0.115f || Near(x, y, -0.144f, -0.344f, 0.467f, 0.289f) <= 0.115f;
                case TacSimPanelShape.ChevronDown: return IsChevron(x, y);
                case TacSimPanelShape.ChevronUp: return IsChevron(x, -y);
                case TacSimPanelShape.ChevronRight: return IsChevron(y, -x);
                case TacSimPanelShape.ChevronLeft: return IsChevron(y, x);
                case TacSimPanelShape.ThinRing: return far <= 0.98f && far >= 0.845f;
                // 1.5 wide at 14.
                case TacSimPanelShape.Ring: return far <= 0.98f && far >= 0.765f;
                case TacSimPanelShape.ThinDashedRing:
                    float turn = Mathf.Atan2(y, x) / (Mathf.PI * 0.25f) + 8f;
                    return far <= 0.98f && far >= 0.845f && turn - Mathf.Floor(turn) < 0.6f;
                default: return far <= 0.98f;
            }
        }

        /// <summary>One that points down: 4, 7 to 9, 12 to 14, 7 in a square of 18.</summary>
        private static bool IsChevron(float x, float y) => Near(Mathf.Abs(x), y, 0f, -0.333f, 0.556f, 0.222f) <= 0.111f;

        /// <summary>How far the point is from the line between two others.</summary>
        private static float Near(float x, float y, float fromX, float fromY, float toX, float toY)
        {
            float wayX = toX - fromX, wayY = toY - fromY;
            float at = Mathf.Clamp01(((x - fromX) * wayX + (y - fromY) * wayY) / (wayX * wayX + wayY * wayY));
            float dx = x - fromX - at * wayX, dy = y - fromY - at * wayY;
            return Mathf.Sqrt(dx * dx + dy * dy);
        }
    }
}
