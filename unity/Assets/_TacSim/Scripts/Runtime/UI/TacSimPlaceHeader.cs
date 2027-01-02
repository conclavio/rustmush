using System;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// Where the player is while they walk or sit at the quiet helm, at the upper left: the port and the deck, or the ship and her berth, over the name of the
    /// place, and the time under it. It has no panel, but a soft dark behind it, for a bright room. The clocks run on between two
    /// messages of the server.
    /// </summary>
    internal sealed class TacSimPlaceHeader
    {
        internal const string Name = "PlaceHeader";
        private const float Width = TacSimFrameLayout.ColumnWidth;
        private const float KickerHeight = 16f, TitleTop = 18f, TitleHeight = 32f, LineTop = 52f, LineHeight = 17f;
        private const int TitleSize = 28, LeastTitleSize = 18;
        /// <summary>The dark is whole behind all of the words, also at the end of a long line of clocks, and fades out beside them and behind the map.</summary>
        internal const float ShadeWidth = 580f, ShadeHeight = 130f;
        private const float WholeWidth = TacSimFrameLayout.ColumnRight + 12f, WholeHeight = 94f;
        /// <summary>With this the small letters keep a contrast of 4.5 also over a white lamp.</summary>
        private const float ShadeAlpha = 0.80f;
        /// <summary>How often the words are made anew while nothing has changed: a countdown is in them.</summary>
        private const float Every = 0.25f;

        private static Sprite _shade;

        private readonly RectTransform _root;
        private readonly Text _kicker, _title, _line;
        private TacSimPlaceLine _place;
        private float _next;

        internal TacSimPlaceHeader(Transform hud, Font font)
        {
            _root = TacSimBarParts.Box(hud, Name);
            TacSimKitWords.Stand(_root, TacSimFrameLayout.SideMargin, TacSimFrameLayout.TopMargin, Width, LineTop + LineHeight);
            var shade = TacSimBarParts.Box(_root, "Shade").gameObject.AddComponent<Image>();
            shade.sprite = Shade();
            shade.raycastTarget = false;
            TacSimKitWords.Stand(shade.rectTransform, -TacSimFrameLayout.SideMargin, -TacSimFrameLayout.TopMargin, ShadeWidth, ShadeHeight);
            _kicker = Word(font, 11, TacSimFace.Label, TacSimPalette.TextOverWorld, 0f, KickerHeight);
            _title = Word(font, TitleSize, TacSimFace.Title, TacSimPalette.Text, TitleTop, TitleHeight);
            _line = Word(font, 12, TacSimFace.Code, TacSimPalette.TextOverWorld, LineTop, LineHeight);
        }

        private Text Word(Font font, int size, TacSimFace face, Color color, float top, float height)
        {
            var text = TacSimBarParts.Word(_root, font, string.Empty, size, FontStyle.Normal, TextAnchor.MiddleLeft, color);
            TacSimFonts.Wear(text, face);
            TacSimKitWords.Stand(text.rectTransform, 0f, top, Width, height);
            var shadow = text.gameObject.AddComponent<Shadow>();
            shadow.effectColor = new Color(0f, 0f, 0f, 0.7f);
            shadow.effectDistance = new Vector2(0f, -1f);
            return text;
        }

        internal void SetShown(bool shown)
        {
            if (_root.gameObject.activeSelf != shown) _root.gameObject.SetActive(shown);
        }

        /// <summary>What the header says, a line each.</summary>
        internal string Words => $"{_kicker.text}\n{_title.text}\n{_line.text}";

        /// <summary>What the header says on the ground of a site, or null while the player is anywhere else.</summary>
        internal Func<TacSimGroundHeader.Said?> OnGround;
        /// <summary>The same in a fight, or null while the player sits in none.</summary>
        internal Func<TacSimGroundHeader.Said?> InFight;

        /// <summary>The words are made anew with the next frame.</summary>
        internal void Again() => _next = float.MinValue;

        internal void Show(in TacSimPlaceLine place)
        {
            _place = place;
            _next = float.MinValue;
        }

        /// <param name="trade">Of the ship that the player is aboard, and of the clock of the game. Both can be missing.</param>
        /// <param name="helm">What stands at the helm, so that this line and the panel there say the same.</param>
        /// <param name="bound">The end of a passage that has stopped. The ship is on none then, so <paramref name="trade"/> does not name it.</param>
        internal void Refresh(TacSimTradeAndShipState trade, TacSimHelmState helm = default, Func<string> bound = null)
        {
            float now = Time.unscaledTime;
            // A clock that went back is that of the next picture.
            if (now < _next && _next - now <= Every) return;
            _next = now + Every;
            if ((InFight?.Invoke() ?? OnGround?.Invoke()) is { } ground)
            {
                WriteKicker(ground.Kicker.ToUpperInvariant());
                WriteTitle(ground.Title);
                WriteLine(ground.Line, () => ground.Shorter);
                return;
            }
            bool aboard = helm.IsQuiet || trade != null && trade.IsAboard && trade.BerthState.Length > 0;
            string where = aboard ? TacSimHelmWords.Where(helm, trade, helm.Board == TacSimHelmBoard.Stopped ? bound?.Invoke() : null) : string.Empty;
            string arrival = aboard ? TacSimHelmWords.ArrivalOf(trade, now) : string.Empty;
            WriteKicker(_place.KickerWith(where).ToUpperInvariant());
            WriteTitle(_place.Title);
            var own = Time.Now;
            double? game = trade?.Rigs.Clock.Now;
            WriteLine(_place.Title.Length == 0 ? string.Empty : _place.TimeLine(own, game, arrival), () => _place.TimeLine(own, game, arrival, withCompartment: false));
        }

        // The words as they were asked for. A text that is written, even with what it had, is laid out again.
        private string _wholeKicker = string.Empty, _wholeTitle = string.Empty, _wholeLine = string.Empty;

        private void WriteKicker(string words)
        {
            if (words == _wholeKicker) return;
            _wholeKicker = words;
            _kicker.text = Fit(_kicker, words);
        }

        /// <summary>The name of a ship is the player's own, and can be long: it gets smaller letters first, and is cut only then.</summary>
        private void WriteTitle(string words)
        {
            if (words == _wholeTitle) return;
            _wholeTitle = words;
            _title.text = words;
            _title.fontSize = TitleSize;
            while (_title.fontSize > LeastTitleSize && _title.preferredWidth > Width) _title.fontSize--;
            _title.text = Fit(_title, words);
        }

        private void WriteLine(string words, Func<string> shorter)
        {
            if (words == _wholeLine) return;
            _wholeLine = words;
            _line.text = words;
            _line.text = Fit(_line, _line.preferredWidth > Width ? shorter() : words);
        }

        internal void Forget()
        {
            Show(default);
            Refresh(null);
        }

        private static string Fit(Text on, string words) => TacSimKitWords.Cut(words, Width, part =>
        {
            on.text = part;
            return on.preferredWidth;
        });

        /// <summary>How dark it is this far from the left and from the upper edge of the screen, for light that is mixed linear.</summary>
        internal static float ShadeAt(float x, float y)
        {
            float beside = Mathf.Clamp01((ShadeWidth - x) / (ShadeWidth - WholeWidth)), under = Mathf.Clamp01((ShadeHeight - y) / (ShadeHeight - WholeHeight));
            return TacSimPalette.LinearAlpha(TacSimPalette.WorldDim, ShadeAlpha * beside * under, 0.35f);
        }

        /// <summary>Dark at the upper left, and nothing at the foot and at the right end.</summary>
        private static Sprite Shade()
        {
            if (_shade != null) return _shade;
            const int size = 32;
            var texture = new Texture2D(size, size, TextureFormat.RGBA32, false) { name = "TacSimPlaceShade", filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            var pixels = new Color32[size * size];
            var dark = TacSimPalette.WorldDim;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    Color color = dark;
                    color.a = ShadeAt(x / (size - 1f) * ShadeWidth, (1f - y / (size - 1f)) * ShadeHeight);
                    pixels[y * size + x] = color;
                }
            texture.SetPixels32(pixels);
            texture.Apply(false, false);
            _shade = Sprite.Create(texture, new Rect(0f, 0f, size, size), new Vector2(0.5f, 0.5f), 100f);
            return _shade;
        }
    }
}
