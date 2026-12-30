using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The one texture of all boxes: a white field, and a corner for each radius and each width of a line. One texel is
    /// one pixel of the screen, and is not smoothed, so a corner is as sharp as the lines that meet it at every UI scale.
    /// </summary>
    internal static class TacSimChromeTexture
    {
        internal const int LargestRadius = 12;
        internal const int WidestLine = 2;
        internal const int Size = 128;
        /// <summary>In the middle of the white field.</summary>
        internal const float White = 0.125f;
        private const int Field = 32;
        /// <summary>A corner and one texel around it, which goes on with the shape, for a pixel that falls on the edge.</summary>
        private const int Cell = 16;
        private const int CellsInRow = Size / Cell;

        private static Texture2D _texture;
        private static Sprite _panel;
        private static Sprite _control;

        /// <summary>For a panel. Its borders are only for the layout, where an Image asks for the size of them, and are as before.</summary>
        internal static Sprite Panel => _panel != null ? _panel : _panel = Cut("TacSimFlat_Panel", 14f);
        internal static Sprite Control => _control != null ? _control : _control = Cut("TacSimFlat_Control", 12f);

        internal static bool Has(Sprite sprite) => sprite != null && (sprite == _panel || sprite == _control);

        internal static Texture2D Texture => _texture != null ? _texture : _texture = Draw();

        /// <summary>Where the lower left corner of this radius is, from 0 to 1. A line of width 0 is the fill.</summary>
        internal static Rect Corner(int radius, int line)
        {
            var at = CellOf(radius, line);
            return new Rect((at.x + 1f) / Size, (at.y + 1f) / Size, (float)radius / Size, (float)radius / Size);
        }

        private static Vector2 CellOf(int radius, int line)
        {
            int cell = line * LargestRadius + radius - 1;
            return new Vector2(cell % CellsInRow * Cell, Field + cell / CellsInRow * Cell);
        }

        /// <summary>How much of a pixel the shape covers. The pixel is counted from the corner of the box.</summary>
        internal static float Cover(int x, int y, int radius, int line)
        {
            float dx = radius - x - 0.5f;
            float dy = radius - y - 0.5f;
            float outX = Mathf.Max(dx, 0f), outY = Mathf.Max(dy, 0f);
            float beyond = Mathf.Sqrt(outX * outX + outY * outY) + Mathf.Min(Mathf.Max(dx, dy), 0f) - radius;
            float fill = Mathf.Clamp01(0.5f - beyond);
            return line == 0 ? fill : fill - Mathf.Clamp01(0.5f - beyond - line);
        }

        private static Texture2D Draw()
        {
            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, false)
            {
                name = "TacSimFlat",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            var pixels = new Color32[Size * Size];
            for (int y = 0; y < Field; y++)
                for (int x = 0; x < Field; x++)
                    pixels[y * Size + x] = new Color32(255, 255, 255, 255);
            for (int line = 0; line <= WidestLine; line++)
                for (int radius = 1; radius <= LargestRadius; radius++)
                {
                    var at = CellOf(radius, line);
                    for (int y = -1; y <= radius; y++)
                        for (int x = -1; x <= radius; x++)
                            pixels[((int)at.y + 1 + y) * Size + (int)at.x + 1 + x] =
                                new Color32(255, 255, 255, (byte)Mathf.RoundToInt(255f * Cover(x, y, radius, line)));
                }
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            return texture;
        }

        private static Sprite Cut(string name, float border)
        {
            var sprite = Sprite.Create(
                Texture,
                new Rect(0f, 0f, Field, Field),
                new Vector2(0.5f, 0.5f),
                100f,
                0u,
                SpriteMeshType.FullRect,
                new Vector4(border, border, border, border));
            sprite.name = name;
            return sprite;
        }
    }
}
