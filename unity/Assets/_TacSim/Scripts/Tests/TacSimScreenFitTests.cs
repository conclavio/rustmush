using NUnit.Framework;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>A whole board of 1600 by 900 is always on the screen, and the window is not smaller than that.</summary>
    public sealed class TacSimScreenFitTests
    {
        private GameObject _root;
        private TacSimHudController _hud;
        private TacSimDisplayOptions Options => _hud.DisplayOptions;

        [SetUp]
        public void SetUp()
        {
            Window(1920, 1080);
            _root = new GameObject("ScreenFit");
            _hud = _root.AddComponent<TacSimHudController>();
            _hud.BuildHud();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
            Window(1920, 1080);
            Screen.fullScreenMode = FullScreenMode.Windowed;
            Time.unscaledTime = 0f;
            TacSimDisplayOptions.ApplyUiScaleToAllCanvasScalers(1f);
        }

        [TestCase(1600, 900, 100)]
        [TestCase(1920, 1080, 120)]
        [TestCase(1920, 1200, 120)]
        [TestCase(2560, 1440, 160)]
        [TestCase(3440, 1440, 160)]
        [TestCase(3840, 2160, 200)]
        [TestCase(1366, 768, 85)]
        [TestCase(0, 0, 100)]
        public void LargestScaleHoldsAWholeBoard(int width, int height, int pct)
        {
            Assert.AreEqual(pct, TacSimScreenFit.LargestPct(width, height));
            if (width == 0) return;
            Assert.GreaterOrEqual(width * 100, TacSimScreenFit.BoardWidth * pct);
            Assert.GreaterOrEqual(height * 100, TacSimScreenFit.BoardHeight * pct);
        }

        [Test]
        public void ScaleFollowsTheWindowUntilThePlayerChooses()
        {
            Pulled(2560, 1440);
            Assert.AreEqual((0, 160), (Options.ChosenUiScalePct, Options.SelectedUiScalePct));
            Assert.AreEqual(1.6f, TacSimDisplayOptions.CurrentUiScale, 0.001f);

            Options.SetUiScalePct(140);
            Assert.AreEqual(1.4f, TacSimDisplayOptions.CurrentUiScale, 0.001f);
            Pulled(1600, 900);
            Assert.AreEqual(100, Options.SelectedUiScalePct, "the choice does not fit here");
            Pulled(2560, 1440);
            Assert.AreEqual(140, Options.SelectedUiScalePct, "the choice was kept");
        }

        [Test]
        public void AScaleThatCutsTheBoardCannotBeChosen()
        {
            Options.SetUiScalePct(200);
            Assert.AreEqual((120, 120), (Options.ChosenUiScalePct, Options.SelectedUiScalePct));
            Options.SetUiScalePct(10);
            Assert.AreEqual(TacSimScreenFit.MinPct, Options.SelectedUiScalePct);
            Options.SetUiScalePct(TacSimScreenFit.FollowsWindow);
            Assert.AreEqual((0, 120), (Options.ChosenUiScalePct, Options.SelectedUiScalePct));
        }

        [Test]
        public void AWindowPulledTooSmallGetsItsSmallestSizeWhenTheHandIsOffTheEdge()
        {
            Window(1200, 950);
            Options.WatchWindow();
            Assert.AreEqual((1200, 950), (Screen.width, Screen.height), "the hand is still on the edge");
            Time.unscaledTime += 1f;
            Options.WatchWindow();
            Assert.AreEqual((1600, 950), (Screen.width, Screen.height));
        }

        [Test]
        public void ASystemThatRefusesTheSizeIsAskedOnce()
        {
            Pulled(1200, 700);
            Assert.AreEqual((1600, 900), (Screen.width, Screen.height));
            // The system puts it back.
            Pulled(1200, 700);
            Assert.AreEqual((1200, 700), (Screen.width, Screen.height));
            Assert.AreEqual(75, Options.SelectedUiScalePct, "smaller, and still a whole board");
        }

        [TestCase(1920, 1080, 1600, 900, true)]
        [TestCase(1600, 900, 1584, 810, false)]
        [TestCase(1366, 768, 1350, 678, false)]
        public void AWindowLeavesRoomForItsFrameAndTheTaskbar(int monitorWidth, int monitorHeight, int width, int height, bool startsInAWindow)
        {
            Assert.AreEqual(new TacSimResolutionChoice(width, height), TacSimScreenFit.SmallestWindow(monitorWidth, monitorHeight));
            Assert.AreEqual(startsInAWindow, TacSimDisplayOptions.DefaultMode(monitorWidth, monitorHeight) == TacSimDisplayModeOption.Windowed);
            var first = TacSimDisplayOptions.ComputeDefaultWindowSize(monitorWidth, monitorHeight, 1f);
            Assert.LessOrEqual(first.Height, monitorHeight - 90, "its foot is not under the taskbar");
        }

        [Test]
        public void FullScreenIsNotPulled()
        {
            Screen.fullScreenMode = FullScreenMode.FullScreenWindow;
            Pulled(1366, 768);
            Assert.AreEqual((1366, 768), (Screen.width, Screen.height));
        }

        [Test]
        public void NoSmallerWindowIsOffered()
        {
            Assert.IsFalse(TacSimDisplayOptions.BuildResolutionChoices(new[] { new Resolution { width = 1280, height = 720 } }, 1920, 1080)
                .Exists(size => size.Width < 1600 || size.Height < 900));
            Assert.AreEqual("1366 x 768", TacSimDisplayOptions.BuildResolutionChoices(null, 1366, 768)[0].Label, "all of a small monitor");
            Assert.IsTrue(Options.TryApplyCustomResolution("1000", "500"));
            Assert.AreEqual("1600 x 900", Options.SelectedResolutionForTests.Label);
            Assert.AreEqual("1600 x 900", TacSimDisplayOptions.ComputeDefaultWindowSize(1680, 1050, 1f).Label);
        }

        [Test]
        public void ANewScaleHoldsAtOnce_SoThatTheTextsAreDrawnAgainAtIt()
        {
            var root = new GameObject("Scale", typeof(RectTransform), typeof(Canvas));
            try
            {
                TacSimScreenFit.Set(root.AddComponent<UnityEngine.UI.CanvasScaler>(), 1.2f);
                Assert.AreEqual(1.2f, root.GetComponent<Canvas>().scaleFactor, 0.0001f);
                // And once more, two frames later: what stands at the right has its new place late.
                var again = root.GetComponent<TacSimTextsAtScale>();
                Assert.IsTrue(again.enabled);
                again.Follow();
                Assert.IsTrue(again.enabled);
                again.Follow();
                Assert.IsFalse(again.enabled, "after that it costs nothing");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static void Window(int width, int height) => Screen.SetResolution(width, height, Screen.fullScreenMode);

        private void Pulled(int width, int height)
        {
            Window(width, height);
            Options.WatchWindow();
            Time.unscaledTime += 1f;
            Options.WatchWindow();
        }
    }
}
