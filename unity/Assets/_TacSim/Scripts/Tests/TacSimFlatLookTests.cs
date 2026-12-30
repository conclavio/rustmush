using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The palette, and the flat boxes with a line of whole pixels. The boxes are drawn here from their mesh as a graphics card
    /// does it: a pixel belongs to a quad that covers its middle.
    /// </summary>
    public sealed class TacSimFlatLookTests
    {
        private static readonly Color DarkBlue = new Color(0.12f, 0.24f, 0.36f);
        private readonly List<GameObject> _made = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var one in _made) UnityEngine.Object.DestroyImmediate(one);
            _made.Clear();
            TacSimUiTheme.ResetForTests();
        }

        // ---- palette ----

        [Test]
        public void ColorsOnAPanelAreMixedAsTheBoardsAre()
        {
            // rgba(170,195,225,.16) on rgb(9,14,21), and rgba(108,199,230,.14).
            Assert.AreEqual("#232B36", Hex(TacSimPalette.Hairline));
            Assert.AreEqual("#172832", Hex(TacSimPalette.SelectedFill));
            foreach (var role in new[] { TacSimPalette.Hairline, TacSimPalette.ControlBorder, TacSimPalette.Track, TacSimPalette.SelectedFill, TacSimPalette.QuestFill, TacSimPalette.HostileFill })
                Assert.AreEqual(1f, role.a);
        }

        [TestCase(0.92f)]
        [TestCase(0.95f)]
        [TestCase(0.60f)]
        public void AnAlphaOverTheWorldLooksInLinearLightAsItDoesOnTheBoard(float alpha)
        {
            const float world = 0.35f, dark = 0.05f;
            float linear = TacSimPalette.LinearAlpha(new Color(dark, dark, dark), alpha, world);
            Assert.Greater(linear, alpha);
            Assert.Less(linear, 1f);
            float shown = Mathf.Pow(linear * Mathf.Pow((dark + 0.055f) / 1.055f, 2.4f) + (1f - linear) * Mathf.Pow((world + 0.055f) / 1.055f, 2.4f), 1f / 2.4f) * 1.055f - 0.055f;
            Assert.AreEqual(alpha * dark + (1f - alpha) * world, shown, 0.004f);
        }

        [Test]
        public void LinearAlphaKeepsItsEnds()
        {
            Assert.AreEqual(0f, TacSimPalette.LinearAlpha(Color.black, 0f, 0.35f), 0.0001f);
            Assert.AreEqual(1f, TacSimPalette.LinearAlpha(Color.black, 1f, 0.35f), 0.0001f);
            Assert.AreEqual(0.5f, TacSimPalette.LinearAlpha(new Color(0.35f, 0.35f, 0.35f), 0.5f, 0.35f), "a color on itself");
            Assert.AreEqual(21f, TacSimPalette.Contrast(Color.black, Color.white), 0.01f);
        }

        // ---- old colors ----

        /// <summary>Every color that a window writes into its code.</summary>
        private static List<Color> LiteralColors()
        {
            string folder = Path.GetDirectoryName(TacSimDeadControlTests.RepoPath("unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs"));
            var number = @"\s*([\d.]+)f?\s*";
            var literal = new Regex($@"new (?:UnityEngine\.)?Color\({number},{number},{number}(?:,{number})?\)");
            var found = new List<Color>();
            foreach (string file in Directory.GetFiles(folder, "*.cs"))
                foreach (Match m in literal.Matches(File.ReadAllText(file)))
                {
                    float Part(int i) => m.Groups[i].Success ? float.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture) : 1f;
                    found.Add(new Color(Part(1), Part(2), Part(3), Part(4)));
                }
            return found.Distinct().ToList();
        }

        [Test]
        public void WordsCanBeReadOnWhatEveryOldColorBecomes()
        {
            var all = LiteralColors();
            Assert.Greater(all.Count, 1500, "the colors of the windows were not found");
            var bad = new List<string>();
            void Check(string what, Color old, TacSimSkin skin)
            {
                foreach (var one in new[] { skin, skin.Touched(false), skin.Touched(true) })
                    foreach (var words in new[] { Color.white, TacSimPalette.Text })
                        if (TacSimPalette.Contrast(one.Fill, words) < 4.5f) bad.Add($"{what} {Hex(old)} -> {Hex(one.Fill)}");
            }
            foreach (var old in all)
            {
                foreach (var made in new[] { old, DarkBlue, Color.black, Color.white }) Check("button", old, TacSimSkin.ForButton(old, made));
                Check("field", old, TacSimSkin.ForField(old));
                if (TacSimSkin.ForPanel(old, old) is { } panel) Check("panel", old, panel);
            }
            CollectionAssert.IsEmpty(bad);
        }

        private static IEnumerable<TestCaseData> Buttons()
        {
            TestCaseData Is(string what, Color old, TacSimSkin skin) => new TestCaseData(old, skin).SetName("AnOldButtonColorHasItsRole: " + what);
            yield return Is("a plain button", new Color(0.18f, 0.36f, 0.50f), TacSimSkin.Button);
            yield return Is("teal, as Cargo", new Color(0.16f, 0.44f, 0.42f), TacSimSkin.Button);
            yield return Is("gray", new Color(0.24f, 0.28f, 0.34f), TacSimSkin.Button);
            yield return Is("purple", new Color(0.36f, 0.26f, 0.42f), TacSimSkin.Button);
            yield return Is("orange that is no quest", new Color(0.42f, 0.24f, 0.16f), TacSimSkin.Button);
            yield return Is("Buy", new Color(0.14f, 0.52f, 0.36f), TacSimSkin.Good);
            yield return Is("Close", new Color(0.46f, 0.16f, 0.18f), TacSimSkin.Bad);
            yield return Is("Journal", new Color(0.56f, 0.40f, 0.12f), TacSimSkin.Quest);
            yield return Is("Accept quest", new Color(0.72f, 0.50f, 0.12f), TacSimSkin.StrongQuest);
            yield return Is("bright cyan", new Color(0.20f, 0.58f, 0.74f), TacSimSkin.Selected);
        }

        [TestCaseSource(nameof(Buttons))]
        public void AnOldButtonColorHasItsRole(Color old, TacSimSkin skin) => Assert.AreEqual(skin, TacSimSkin.ForButton(old, old));

        [Test]
        public void AColorThatIsSetLaterShowsWhatIsOnAndWhatIsOff()
        {
            var tab = Button(DarkBlue);
            var skin = tab.GetComponent<TacSimChrome>();
            var image = tab.GetComponent<Image>();
            TacSimSkin Now(Color set)
            {
                image.color = set;
                return skin.SkinFor(image.color, 100f, 30f);
            }
            Assert.AreEqual(TacSimSkin.Selected, Now(new Color(0.16f, 0.42f, 0.56f)), "an active tab of the studio");
            Assert.AreEqual(TacSimSkin.Button, Now(DarkBlue));
            Assert.AreEqual(TacSimSkin.LitButton, Now(new Color(0.64f, 0.30f, 0.14f)), "auto-fire is on");
            Assert.AreEqual(TacSimSkin.StrongBad, Now(new Color(0.76f, 0.16f, 0.16f)), "armed");

            var sell = Button(new Color(0.14f, 0.52f, 0.36f)).GetComponent<TacSimChrome>();
            Assert.AreEqual(TacSimSkin.OffButton, sell.SkinFor(new Color(0.25f, 0.25f, 0.28f), 100f, 30f));
        }

        [Test]
        public void APanelIsAPanelACardOrARow_AndABarKeepsItsColor()
        {
            TacSimSkin? Of(float r, float g, float b, float a) => TacSimSkin.ForPanel(new Color(r, g, b, a), new Color(r, g, b, a));
            Assert.AreEqual(TacSimSkin.Panel, Of(0.03f, 0.06f, 0.11f, 0.98f));
            Assert.AreEqual(TacSimSkin.Card, Of(0.05f, 0.10f, 0.16f, 0.94f));
            Assert.AreEqual(TacSimSkin.HighCard, Of(0.16f, 0.22f, 0.28f, 0.96f));
            Assert.AreEqual(TacSimSkin.Quest, Of(0.24f, 0.18f, 0.05f, 0.96f));
            Assert.AreEqual(TacSimSkin.Good, Of(0.08f, 0.26f, 0.24f, 0.96f));
            Assert.AreEqual(TacSimSkin.NotedCard, Of(0.28f, 0.20f, 0.12f, 0.96f));
            Assert.AreEqual(TacSimSkin.StrongBad, Of(0.54f, 0.10f, 0.12f, 0.95f));
            Assert.IsNull(Of(0.24f, 0.88f, 0.56f, 0.95f));
            Assert.AreEqual(TacSimSkin.Selected, TacSimSkin.ForPanel(new Color(0.16f, 0.44f, 0.58f, 0.96f), new Color(0.07f, 0.13f, 0.20f, 0.92f)));

            // The ground shows through the list of contacts, and still does.
            var glass = Of(0.03f, 0.07f, 0.12f, 0.45f).Value;
            Assert.AreEqual(0.45f, glass.Fill.a);
            Assert.AreEqual(0.70f, glass.Ring.a, 0.001f);
            Assert.AreEqual(0f, Of(0.10f, 0.20f, 0.30f, 0.20f).Value.Ring.a, "a tint has no line");
        }

        // ---- boxes ----

        [Test]
        public void TheLineIsWholePixelsOnEverySideAtEveryScale(
            [Values(0.75f, 0.85f, 1f, 1.2f, 1.25f, 1.6f, 2f)] float scale,
            [Values(0f, 0.3f, 0.5f)] float at)
        {
            var image = Panel(new Color(0.03f, 0.06f, 0.11f, 0.98f), 60f, 40f, scale);
            var drawn = Draw(image, scale, at);
            int width = TacSimChrome.LineWidth(scale);
            Assert.GreaterOrEqual(width, 1);

            Color32 line = TacSimPalette.Hairline, fill = TacSimPalette.PanelFill;
            foreach (var across in new[] { drawn.Row(drawn.Height / 2), drawn.Column(drawn.Width / 2) })
            {
                string got = string.Concat(across.Select(p => p.Count == 0 ? ' ' : Same(p.Last(), line) ? 'l' : Same(p.Last(), fill) ? 'f' : '?')).Trim();
                StringAssert.IsMatch($"^l{{{width}}}f+l{{{width}}}$", got);
            }
            // Nothing is drawn twice, which a see-through panel would show as a seam.
            Assert.IsFalse(drawn.All.Any(p => p.Count(c => Same(c, fill)) > 1));
            // Round corners: the first pixel is empty.
            Assert.IsTrue(drawn.Corner.All(c => c.a < 80), "the corner is not round");
        }

        [Test]
        public void TheFourCornersAreTheSame()
        {
            var drawn = Draw(Panel(DarkBlue, 60f, 40f, 1f), 1f, 0f);
            string At(int x, int y) => string.Join(" ", drawn.All[(y + drawn.Margin) * drawn.Width + x + drawn.Margin].Select(c => $"{Hex(c)}{c.a:X2}"));
            for (int y = 0; y < 20; y++)
                for (int x = 0; x < 30; x++)
                    foreach (string other in new[] { At(59 - x, y), At(x, 39 - y), At(59 - x, 39 - y) })
                        Assert.AreEqual(At(x, y), other, $"{x} {y}");
        }

        [Test]
        public void ARoundCornerGoesOnFromBothLines()
        {
            for (int line = 1; line <= TacSimChromeTexture.WidestLine; line++)
                for (int radius = 2; radius <= TacSimChromeTexture.LargestRadius; radius++)
                {
                    Assert.Greater(TacSimChromeTexture.Cover(radius - 1, 0, radius, line), 0.85f, $"{radius} {line}");
                    Assert.Greater(TacSimChromeTexture.Cover(0, radius - 1, radius, line), 0.85f, $"{radius} {line}");
                    Assert.AreEqual(1f, TacSimChromeTexture.Cover(radius, 0, radius, line), 0.001f, "the texel beside it is the line itself");
                    Assert.AreEqual(0f, TacSimChromeTexture.Cover(-1, radius, radius, 0), 0.001f, "nothing outside");
                }
        }

        [Test]
        public void OnlyTheMeshCarriesTheLine_AndAllBoxesShareOneTexture()
        {
            var root = Track(new GameObject("Hud"));
            root.AddComponent<TacSimHudController>().BuildHud();
            var skinned = root.GetComponentsInChildren<TacSimChrome>(true).Select(c => c.GetComponent<Image>()).ToList();
            Assert.Greater(skinned.Count, 500);
            Assert.AreEqual(1, skinned.Select(i => i.sprite.texture).Distinct().Count());
            Assert.IsEmpty(root.GetComponentsInChildren<Outline>(true));
            // What a layout asks of these Images is what it was.
            CollectionAssert.AreEquivalent(new[] { 12f, 14f }, skinned.Select(i => i.sprite.border.x).Distinct());
            Assert.IsTrue(root.GetComponentsInChildren<Canvas>(true).All(c => c.vertexColorAlwaysGammaSpace), "dark colors need it");

            var plain = Button(DarkBlue);
            Assert.AreEqual(0, plain.transform.childCount);
        }

        [Test]
        public void ThePointerMakesTheButtonLighter_AndItsLineKeepsItsColor()
        {
            var button = Button(new Color(0.72f, 0.50f, 0.12f));
            var image = button.GetComponent<Image>();
            var chrome = button.GetComponent<TacSimChrome>();
            var touch = button.GetComponent<TacSimButtonTouch>();
            TacSimSkin Now() => chrome.SkinFor(image.color, 100f, 30f);
            var rest = Now();
            touch.OnPointerEnter(null);
            var over = Now();
            touch.OnPointerDown(null);
            var held = Now();
            Assert.Greater(over.Fill.r, rest.Fill.r);
            Assert.Greater(held.Fill.r, over.Fill.r);
            foreach (var one in new[] { rest, over, held }) Assert.Greater(one.Ring.r, one.Ring.b + 0.2f, "amber stays amber");
            touch.OnPointerUp(null);
            touch.OnPointerExit(null);
            Assert.AreEqual(rest, Now());

            button.interactable = false;
            touch.OnPointerEnter(null);
            Assert.AreEqual(rest, Now(), "a button that is off does not answer");

            // A ColorBlock multiplies the line too. White changes nothing, and a gray only darkens.
            var colors = button.colors;
            foreach (var one in new[] { colors.normalColor, colors.highlightedColor, colors.pressedColor, colors.selectedColor }) Assert.AreEqual(Color.white, one);
            Assert.AreEqual(colors.disabledColor.r, colors.disabledColor.b);
            Assert.Less(colors.disabledColor.r, 1f);
        }

        [Test]
        public void BothWaysToTintAButtonLookTheSame()
        {
            foreach (bool block in new[] { true, false })
            {
                var button = Button(new Color(0.46f, 0.16f, 0.18f), block);
                Assert.AreEqual(TacSimSkin.Bad, button.GetComponent<TacSimChrome>().SkinFor(button.GetComponent<Image>().color, 100f, 30f));
            }
            var main = Button(new Color(0.16f, 0.42f, 0.28f));
            TacSimUiTheme.ApplyButtonChrome(main.GetComponent<Image>(), main, new Color(0.16f, 0.42f, 0.28f), accent: true);
            Assert.AreEqual(TacSimSkin.StrongGood, Skin(main.GetComponent<Image>()), "the main act of a window");
        }

        [Test]
        public void BarsTilesAndADimmedScreenAreNoPanels()
        {
            var green = new Color(0.14f, 0.46f, 0.34f);
            var bar = Panel(green, 100f, 20f, 1f, "HullFill");
            Assert.AreEqual(new TacSimSkin(green, Color.clear), Skin(bar));
            var thin = Panel(new Color(0.08f, 0.14f, 0.20f), 100f, 8f, 1f);
            Assert.AreEqual(new TacSimSkin(thin.color, Color.clear), Skin(thin), "a track");

            var tile = Button(green).GetComponent<Image>();
            TacSimUiTheme.KeepColor(tile);
            Assert.AreEqual(new TacSimSkin(green, TacSimPalette.ControlBorder), Skin(tile));

            var dim = Panel(new Color(0.01f, 0.03f, 0.06f, 0.84f), 1600f, 900f, 1f);
            Assert.AreEqual(new TacSimSkin(TacSimPalette.WorldDim, Color.clear), Skin(dim));
            Assert.AreEqual(4, Mesh(dim).currentVertCount, "one square without corners or a line");

            var strip = Panel(new Color(0.32f, 0.88f, 1f), 100f, 3f, 1f, "TopAccent");
            Assert.IsFalse(strip.enabled, "the colored strip on top of a window is gone");
        }

        [Test]
        public void AnImageThatGotAnotherPictureIsLeftAlone()
        {
            var image = Panel(DarkBlue, 60f, 40f, 1f);
            image.sprite = Sprite.Create(new Texture2D(4, 4), new Rect(0f, 0f, 4f, 4f), Vector2.zero);
            var mesh = new VertexHelper();
            mesh.AddVert(Vector3.zero, Color.white, new Vector4(0f, 0f, 0f, 0f));
            image.GetComponent<TacSimChrome>().ModifyMesh(mesh);
            Assert.AreEqual(1, mesh.currentVertCount);
        }

        [Test]
        public void TheBoughtIconsOfGoodsStay()
        {
            var bought = Sprite.Create(new Texture2D(64, 64), new Rect(0f, 0f, 64f, 64f), Vector2.zero);
            var catalog = ScriptableObject.CreateInstance<TacSimAssetCatalog>();
            catalog.iconMetals = bought;
            TacSimUiTheme.BindCatalog(catalog);
            Assert.AreSame(bought, TacSimUiTheme.GetCommodityIcon("metals", out var tint));
            Assert.AreEqual(Color.white, tint);
        }

        // ---- helpers ----

        private GameObject Track(GameObject one)
        {
            _made.Add(one);
            return one;
        }

        private Image Panel(Color color, float width, float height, float scale, string name = "Box")
        {
            var canvas = Track(new GameObject("Canvas", typeof(RectTransform), typeof(Canvas)));
            canvas.GetComponent<Canvas>().scaleFactor = scale;
            var box = new GameObject(name, typeof(RectTransform), typeof(Image));
            box.transform.SetParent(canvas.transform, false);
            box.GetComponent<RectTransform>().sizeDelta = new Vector2(width, height);
            var image = box.GetComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(image, color);
            return image;
        }

        private Button Button(Color color, bool tintViaColorBlock = true)
        {
            var go = Track(new GameObject("Btn", typeof(RectTransform), typeof(Image), typeof(Button)));
            TacSimUiTheme.ApplyButtonChrome(go.GetComponent<Image>(), go.GetComponent<Button>(), color, tintViaColorBlock);
            return go.GetComponent<Button>();
        }

        private static TacSimSkin Skin(Image image) => image.GetComponent<TacSimChrome>()
            .SkinFor(image.color, image.rectTransform.rect.width, image.rectTransform.rect.height);

        private static VertexHelper Mesh(Image image)
        {
            var mesh = new VertexHelper();
            image.GetComponent<TacSimChrome>().ModifyMesh(mesh);
            return mesh;
        }

        private static bool Same(Color32 a, Color32 b) => a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a;

        private static string Hex(Color color)
        {
            Color32 c = color;
            return $"#{c.r:X2}{c.g:X2}{c.b:X2}";
        }

        /// <summary>For each pixel, what was drawn on it, in order.</summary>
        private sealed class Drawn
        {
            public int Width, Height, Margin;
            public List<Color32>[] All;
            public IEnumerable<List<Color32>> Row(int y) => Enumerable.Range(0, Width).Select(x => All[y * Width + x]);
            public IEnumerable<List<Color32>> Column(int x) => Enumerable.Range(0, Height).Select(y => All[y * Width + x]);
            public List<Color32> Corner => All[Margin * Width + Margin];
        }

        /// <param name="at">Where the box stands between two pixels.</param>
        private static Drawn Draw(Image image, float scale, float at)
        {
            var mesh = Mesh(image);
            var texels = image.sprite.texture.GetPixels32();
            int size = image.sprite.texture.width;
            var box = image.rectTransform.rect;
            const int margin = 2;
            var drawn = new Drawn { Width = Mathf.RoundToInt(box.width * scale) + 6, Height = Mathf.RoundToInt(box.height * scale) + 6, Margin = margin };
            drawn.All = Enumerable.Range(0, drawn.Width * drawn.Height).Select(_ => new List<Color32>()).ToArray();
            float X(UIVertex v) => (v.position.x - box.xMin) * scale + at + margin;
            float Y(UIVertex v) => (v.position.y - box.yMin) * scale + at + margin;
            for (int q = 0; q < mesh.currentVertCount; q += 4)
            {
                UIVertex low = default, high = default;
                mesh.PopulateUIVertex(ref low, q);
                mesh.PopulateUIVertex(ref high, q + 2);
                float x0 = X(low), x1 = X(high);
                float y0 = Y(low), y1 = Y(high);
                for (int y = 0; y < drawn.Height; y++)
                    for (int x = 0; x < drawn.Width; x++)
                    {
                        float px = x + 0.5f, py = y + 0.5f;
                        if (px < x0 || px >= x1 || py < y0 || py >= y1) continue;
                        float u = Mathf.Lerp(low.uv0.x, high.uv0.x, (px - x0) / (x1 - x0)), v = Mathf.Lerp(low.uv0.y, high.uv0.y, (py - y0) / (y1 - y0));
                        var texel = texels[(int)(v * size) * size + (int)(u * size)];
                        if (texel.a == 0) continue;
                        var color = low.color;
                        color.a = (byte)(color.a * texel.a / 255);
                        drawn.All[y * drawn.Width + x].Add(color);
                    }
            }
            return drawn;
        }
    }
}
