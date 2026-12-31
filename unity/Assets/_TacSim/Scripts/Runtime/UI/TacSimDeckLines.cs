using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// Draws the walls of a deck, the box of the player and that of the quest, and the stairs, as one mesh. Each line is a number of whole
    /// pixels wide, so that it is as sharp and as bright everywhere at every scale of the interface.
    /// </summary>
    internal sealed class TacSimDeckLines : BaseMeshEffect
    {
        private const float Line = 1.5f, HullLine = 1f;
        /// <summary>In pixels, as in <see cref="TacSimChrome"/>: a line whose edges lie just on the middle of a pixel is drawn twice or not at all.</summary>
        private const float OffTheMiddle = 0.037f;
        private const float Corner = 3f;

        private DeckPicture _picture;
        private string _here;
        private string _quest;
        private readonly HashSet<string> _open = new HashSet<string>();

        /// <summary>The image that the lines are drawn on. It fills the picture and takes no press.</summary>
        internal static TacSimDeckLines Make(Transform parent)
        {
            var box = TacSimBarParts.Box(parent, "DeckLines");
            var image = box.gameObject.AddComponent<Image>();
            image.sprite = TacSimChromeTexture.Panel;
            image.raycastTarget = false;
            return box.gameObject.AddComponent<TacSimDeckLines>();
        }

        /// <param name="open">The rooms with a step of the quest that is still to be done. They have the box of the quest as well.</param>
        internal void Show(DeckPicture picture, string here, string quest, IEnumerable<string> open = null)
        {
            _picture = picture;
            _here = here;
            _quest = quest;
            _open.Clear();
            if (open != null) _open.UnionWith(open);
            if (graphic != null) graphic.SetVerticesDirty();
        }

        /// <summary>Whether the room has the amber box. That of the player is cyan before all.</summary>
        internal bool HasQuestBox(string room) => room != _here && (room == _quest || _open.Contains(room));

        internal static int Pixels(float units, float scale) => Mathf.Max(1, Mathf.FloorToInt(units * scale + 0.5f));

        public override void ModifyMesh(VertexHelper vh)
        {
            if (!isActiveAndEnabled) return;
            vh.Clear();
            if (_picture == null) return;
            var canvas = graphic.canvas;
            Draw(vh, canvas != null && canvas.scaleFactor > 0.01f ? canvas.scaleFactor : 1f);
        }

        private void Draw(VertexHelper vh, float scale)
        {
            float pixel = 1f / scale, shift = OffTheMiddle * pixel;
            var room = graphic.rectTransform.rect;
            // The picture counts from its upper left corner down.
            float X(float x) => room.xMin + shift + x;
            float Y(float y) => room.yMax + shift - y;
            float half = Pixels(Line, scale) * pixel * 0.5f;

            void Bar(Vector2 from, Vector2 to, Color color) => TacSimChrome.Solid(vh,
                X(Mathf.Min(from.x, to.x)) - half, Y(Mathf.Max(from.y, to.y)) - half, X(Mathf.Max(from.x, to.x)) + half, Y(Mathf.Min(from.y, to.y)) + half, color);

            void Box(Rect place, Color? fill, Color line, float width)
            {
                var box = new Rect(X(place.xMin), Y(place.yMax), place.width, place.height);
                int corner = Mathf.Clamp(Pixels(Corner, scale), 1, TacSimChromeTexture.LargestRadius);
                if (fill is { } color) TacSimChrome.Fill(vh, box, color, corner, pixel);
                TacSimChrome.Ring(vh, box, line, corner, Mathf.Min(Pixels(width, scale), TacSimChromeTexture.WidestLine), pixel, 0f);
            }

            foreach (var (from, to) in _picture.Walls) Bar(from, to, TacSimPalette.Wall);
            foreach (var cell in _picture.Cells)
            {
                if (cell.Id == _here) Box(cell.Box, TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.16f), TacSimPalette.Cyan, Line);
                else if (HasQuestBox(cell.Id)) Box(cell.Box, null, TacSimPalette.Amber, Line);
                else if (_picture.IsHull) Box(cell.Box, null, TacSimPalette.Track, HullLine);
            }
            foreach (var stair in _picture.Stairs)
            {
                const float step = TacSimDeckLayout.StairWidth / 3f, rise = TacSimDeckLayout.StairHeight / 2f;
                var at = stair.At + new Vector2(0f, TacSimDeckLayout.StairHeight);
                foreach (var way in new[] { new Vector2(step, 0f), new Vector2(0f, -rise), new Vector2(step, 0f), new Vector2(0f, -rise), new Vector2(step, 0f) })
                {
                    Bar(at, at + way, TacSimPalette.TextMuted);
                    at += way;
                }
            }
        }
    }
}
