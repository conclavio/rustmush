using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>The client is written in IBM Plex, and each weight of it is a file of its own.</summary>
    public sealed class TacSimFontsTests
    {
        private GameObject _root;

        [SetUp]
        public void SetUp()
        {
            // CI's stand-in for the engine loads no files.
            TacSimFonts.LoadFrom(file => new Font { name = file });
            _root = new GameObject("Fonts", typeof(RectTransform));
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
            TacSimFonts.LoadFrom(null);
        }

        private Text Make(string words, int size, FontStyle style) =>
            TacSimFonts.CreateText(_root.transform, "Text", null, words, size, style, TextAnchor.MiddleLeft, Color.white);

        [TestCase("Ready.", 14, FontStyle.Normal, "IBMPlexSans-Regular")]
        [TestCase("HOLD MASS", 11, FontStyle.Normal, "IBMPlexSans-Regular")]
        [TestCase("Filter hold...", 13, FontStyle.Italic, "IBMPlexSans-Italic")]
        [TestCase("Buy 10 provisions", 12, FontStyle.Bold, "IBMPlexSans-SemiBold")]
        [TestCase("HOLD MASS", 13, FontStyle.Bold, "IBMPlexSans-SemiBold")]
        [TestCase("HOLD MASS", 12, FontStyle.Bold, "IBMPlexSansCondensed-SemiBold")]
        [TestCase("0/5", 12, FontStyle.Bold, "IBMPlexSans-SemiBold")]
        [TestCase("Port exchange", 17, FontStyle.Bold, "IBMPlexSansCondensed-SemiBold")]
        public void TheFaceFollowsFromTheSizeTheStyleAndTheWords(string words, int size, FontStyle style, string file)
        {
            var text = Make(words, size, style);
            Assert.AreEqual((file, FontStyle.Normal, size, words), (text.font.name, text.fontStyle, text.fontSize, text.text), "the engine would thicken or slant the letters itself");
            Assert.AreEqual(words == "HOLD MASS" && size == 12 ? TacSimFonts.CaptionTracking : 0f, ((TacSimText)text).Tracking);
        }

        [Test]
        public void TheWordsOfAButtonAreNoCaption()
        {
            _root.AddComponent<Button>();
            Assert.AreEqual("IBMPlexSans-SemiBold", Make("REFRESH", 12, FontStyle.Bold).font.name);
        }

        [Test]
        public void ACaptionThatBecomesASentenceLosesItsAir()
        {
            var text = (TacSimText)Make("CARGO PORTFOLIO", 11, FontStyle.Bold);
            text.text = "PORTFOLIO: Paid 600.00cr. Press one to plot the course:";
            Assert.AreEqual(("IBMPlexSans-SemiBold", 0f), (text.font.name, text.Tracking));
            text.text = "HOLD";
            Assert.AreEqual(("IBMPlexSansCondensed-SemiBold", TacSimFonts.CaptionTracking), (text.font.name, text.Tracking));
            TacSimFonts.Wear(text, TacSimFace.Readout);
            text.text = "12 t";
            Assert.AreEqual("IBMPlexMono-SemiBold", text.font.name, "a face that was asked for by its name stays");
        }

        [Test]
        public void BoldLettersAreNotMadeBoldOnceMore()
        {
            const string words = "<color=#FFFFFF><b>HOLD:</b></color> 3 t";
            var text = (TacSimText)Make(words, 12, FontStyle.Bold);
            Assert.AreEqual((words, "<color=#FFFFFF>HOLD:</color> 3 t"), (text.text, text.Drawn));
            TacSimFonts.Dress(text, FontStyle.Normal);
            Assert.AreEqual(words, text.Drawn, "here the mark is all that makes them bold");
        }

        [Test]
        public void TheRegularFileNamesTheBoldOne()
        {
            // Without this the engine thickens the letters of each <b> in a sentence itself, and they look smeared.
            string At(string file) => File.ReadAllText(Path.Combine(RecordedPortServer.Root(FontFile.Folder + "OFL.txt"), FontFile.Folder + file + ".ttf.meta"));
            string bold = Regex.Match(At("IBMPlexSans-Bold"), "guid: ([0-9a-f]{32})").Groups[1].Value;
            StringAssert.Contains(bold, At("IBMPlexSans-Regular"));
        }

        [Test]
        public void ANewStyleIsANewFace()
        {
            var text = (TacSimText)Make("HOLD MASS", 12, FontStyle.Bold);
            TacSimFonts.Dress(text, FontStyle.Normal);
            Assert.AreEqual(("IBMPlexSans-Regular", FontStyle.Normal, 0f), (text.font.name, text.fontStyle, text.Tracking));
        }

        [Test]
        public void WithoutTheFilesTheTextIsAsItWas()
        {
            TacSimFonts.LoadFrom(_ => null);
            var given = new Font { name = "Given" };
            var text = (TacSimText)TacSimFonts.CreateText(_root.transform, "Text", given, "HOLD MASS", 12, FontStyle.Bold, TextAnchor.UpperRight, Color.red);
            Assert.AreSame(given, text.font);
            Assert.AreEqual((FontStyle.Bold, 0f, 0f, 1f), (text.fontStyle, text.Tracking, text.LineSlack, text.lineSpacing));
            Assert.AreEqual((TextAnchor.UpperRight, Color.red), (text.alignment, text.color));
            Assert.IsFalse(TacSimFonts.Wear(text, TacSimFace.Code));
            Assert.AreSame(given, text.font);
            Assert.IsNotNull(TacSimFonts.Base);
        }

        [Test]
        public void EachFileIsAskedForOnce()
        {
            var asked = new List<string>();
            TacSimFonts.LoadFrom(file => { asked.Add(file); return null; });
            for (int i = 0; i < 3; i++) Make("Ready.", 14, FontStyle.Normal);
            CollectionAssert.AreEqual(new[] { "IBMPlexSans-Regular" }, asked);
        }

        [Test]
        public void EveryTextOfTheClientIsInPlex()
        {
            using var stage = new ScreenStage(ScreenPictures.All.First(one => one.Id == "cockpit-seat"));
            stage.Pass(ScreenStage.SettleMs);
            var texts = new MonoBehaviour[] { stage.Hud, stage.Minds, stage.Studio }.SelectMany(part => part.GetComponentsInChildren<Text>(true)).ToList();
            Assert.Greater(texts.Count, 1000);
            var others = texts.Where(text => !text.font.name.StartsWith("IBMPlex", StringComparison.Ordinal) || text.fontStyle != FontStyle.Normal);
            CollectionAssert.IsEmpty(others.Select(text => $"{text.transform.parent.name}: {text.font.name} {text.fontStyle} {text.text}").Distinct());

            var typed = new Dictionary<string, object> { ["_chatInput"] = stage.Hud, ["_rhaiSourceInput"] = stage.Minds, ["_rawJsonInput"] = stage.Studio };
            foreach (var (field, window) in typed)
            {
                var box = (InputField)window.GetType().GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
                Assert.AreEqual("IBMPlexMono-Regular", box.textComponent.font.name, field);
            }
        }

        [Test]
        public void TheFilesAreThereWithTheirLicense_AndAreWhatTheClientTakesThemFor()
        {
            string license = FontFile.Folder + "OFL.txt";
            StringAssert.Contains("SIL OPEN FONT LICENSE", File.ReadAllText(Path.Combine(RecordedPortServer.Root(license), license)).ToUpperInvariant());
            Assert.AreEqual(Enum.GetValues(typeof(TacSimFace)).Length, TacSimFonts.Files.Length);
            foreach (string name in TacSimFonts.Files.Distinct())
            {
                var file = new FontFile(name);
                Assert.AreEqual(TacSimFonts.PlexLine, file.Line, 0.001f, name);
                Assert.AreEqual(name.EndsWith("SemiBold", StringComparison.Ordinal) ? 600 : name.EndsWith("Medium", StringComparison.Ordinal) ? 500 : 400, file.Weight, name);
                Assert.AreEqual(1, "0123456789".Select(file.Advance).Distinct().Count(), $"a figure of {name} would jump when it changes");
            }
        }

        [Test]
        public void TheEditorLoadsTheFiles()
        {
            if (string.IsNullOrEmpty(Application.dataPath)) Assert.Ignore("CI's stand-in for the engine loads no files.");
            TacSimFonts.LoadFrom(null);
            foreach (TacSimFace face in Enum.GetValues(typeof(TacSimFace))) Assert.IsTrue(TacSimFonts.Of(face) != null, face.ToString());
        }

        /// <summary>The engine takes these from a font of the system, as it did before for most of them. Add one only after a look at it in the client.</summary>
        private const string FromTheSystem = "▁▂▃▄▅▆▇█▲▶▸▼▾◀◆○●★✗";

        [Test]
        public void ACharacterThatPlexLacksIsAKnownOne()
        {
            var faces = TacSimFonts.Files.Distinct().Select(name => new FontFile(name)).ToList();
            const string one = "unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimFonts.cs";
            string folder = Path.GetDirectoryName(Path.Combine(RecordedPortServer.Root(one), one));
            var unknown = new SortedSet<string>(StringComparer.Ordinal);
            foreach (string path in Directory.GetFiles(folder, "*.cs"))
                foreach (string line in File.ReadAllLines(path).Where(line => !line.TrimStart().StartsWith("//", StringComparison.Ordinal)))
                    foreach (Match words in Regex.Matches(line, "\"(?:\\\\.|[^\"\\\\])*\"|'(?:\\\\.|[^'\\\\])+'"))
                    {
                        string said = Regex.Replace(words.Value, @"\\u([0-9a-fA-F]{4})", code => ((char)Convert.ToInt32(code.Groups[1].Value, 16)).ToString());
                        foreach (char letter in said.Where(letter => letter > 160 && letter != 0xFFFF && FromTheSystem.IndexOf(letter) < 0))
                            if (!faces.All(face => face.Has(letter))) unknown.Add($"{letter} (U+{(int)letter:X4}) in {Path.GetFileName(path)}");
                    }
            CollectionAssert.IsEmpty(unknown);
        }

        // --- The air between the letters of a caption ---

        /// <summary>Letters of 10 pixels, laid out in these lines. The engine counts one place more, for the caret at the end.</summary>
        private static (string words, List<UICharInfo> letters, List<UILineInfo> lines) Laid(params string[] lines)
        {
            string words = string.Concat(lines);
            var starts = new List<UILineInfo>();
            int at = 0;
            foreach (string line in lines)
            {
                starts.Add(new UILineInfo { startCharIdx = at });
                at += line.Length;
            }
            bool tag = false;
            var letters = new List<UICharInfo>();
            foreach (char letter in words)
            {
                tag |= letter == '<';
                letters.Add(new UICharInfo { charWidth = tag || letter == '\n' ? 0f : 10f });
                tag &= letter != '>';
            }
            letters.Add(new UICharInfo());
            return (words, letters, starts);
        }

        private static float[] Shifts(float anchor, params string[] lines)
        {
            var (words, letters, starts) = Laid(lines);
            return TacSimText.Shifts(words, letters, starts, 2f, anchor).Take(words.Length).ToArray();
        }

        [Test]
        public void TheAirMovesEachLetter_AndTheLineStaysOnItsEdge()
        {
            CollectionAssert.AreEqual(new[] { 0f, 2f, 4f, 6f }, Shifts(0f, "HOLD"));
            CollectionAssert.AreEqual(new[] { -3f, -1f, 1f, 3f }, Shifts(0.5f, "HOLD"));
            CollectionAssert.AreEqual(new[] { -6f, -4f, -2f, 0f }, Shifts(1f, "HOLD"));
        }

        [Test]
        public void EachLineOfWrappedWordsIsMovedByItself()
        {
            // The space at the end of the first line does not show, so the line ends before it.
            CollectionAssert.AreEqual(new[] { -4f, -2f, 0f, 0f, -2f, 0f }, Shifts(1f, "TAX ", "ON"));
            CollectionAssert.AreEqual(new[] { 0f, 2f, 0f, 0f, 2f }, Shifts(0f, "AB\n", "CD"));
        }

        [Test]
        public void OnlyALineWithASpaceIsBrokenForItsAir()
        {
            Assert.AreEqual(6 * 10f + 5 * 2f, Widest("TAX ON "));
            Assert.AreEqual(0f, Widest("VOLATILES"), "its last letters would go to the next line");
        }

        private static float Widest(params string[] lines)
        {
            var (words, letters, starts) = Laid(lines);
            return TacSimText.WidestWithSpaces(words, letters, starts, 2f);
        }

        [Test]
        public void MarkupTakesNoAir()
        {
            var shifts = Shifts(0f, "A<b>B</b>C");
            Assert.AreEqual((0f, 2f, 4f), (shifts[0], shifts[4], shifts[9]));
        }

        [TestCase("AB CD", 6, new[] { 0, 1, 2, 3, 4, -1 })]
        [TestCase("AB CD", 4, new[] { 0, 1, 3, 4 })]
        [TestCase("AB CD", 2, new[] { 0, 1 })]
        [TestCase("ABCD", 4, new[] { 0, 1, 2, 3 })]
        public void AQuadIsFoundWhetherOrNotTheEngineDrawsSpaces(string words, int quads, int[] letters) =>
            CollectionAssert.AreEqual(letters, TacSimText.LetterOfQuad(words, Laid(words).letters, quads));

        [TestCase(0f, 12f, 0f)]
        [TestCase(0.08f, 8f, 1f)]
        [TestCase(0.08f, 12f, 1f)]
        [TestCase(0.08f, 24f, 2f)]
        public void TheAirIsInWholePixels(float tracking, float size, float air) => Assert.AreEqual(air, TacSimText.Air(tracking, size));

        /// <summary>The words "97" and "cr a tonne" in boxes of one odd size: the engine gives the corner of the first letter, which is ten pixels over the line for one and seven for the other.</summary>
        [Test]
        public void WordsBesideEachOtherStandOnOneLine_WhateverTheirFirstLetterIs()
        {
            foreach (float line in new[] { 100f, 100.5f, 101.5f, 100.49999f, 100.50001f, 100.3f, 100.7f })
            {
                var lines = new[] { 10f, 7f, 8f }.Select(high => TacSimText.WholePixel(new Vector2(40f, line + high)).y - high).Distinct().ToList();
                Assert.AreEqual(1, lines.Count, $"{line}");
                Assert.LessOrEqual(Mathf.Abs(lines[0] - line), 0.52f);
            }
            // The first letter of one word begins at its box, and that of another a pixel further in.
            foreach (float left in new[] { 38.5f, 39.5f })
                Assert.AreEqual(new Vector2(left + 0.5f, 100f), TacSimText.WholePixel(new Vector2(left, 100.5f)));
        }

        [Test]
        public void ACaptionIsAsMuchWiderAsItsAir()
        {
            var text = (TacSimText)Make("MASS IN T", 12, FontStyle.Bold);
            float air = text.preferredWidth;
            text.Tracking = 0f;
            Assert.AreEqual(8f, air - text.preferredWidth, 0.01f, "a pixel between each two of its nine letters");
        }
    }
}
