using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.World;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// Opens every screen that the pictures show (`docs/interface/09-screens.md`) and checks that the player gets there.
    /// </summary>
    [TestFixture]
    internal sealed class ScreenTests
    {
        private static readonly ScreenPicture[] Pictures = ScreenPictures.All;

        [Test]
        public void ThereIsAPictureOfEachScreenThatTheListSaysUnityHas_AndOfNoOther()
        {
            var list = RecordedPortServer.InRepository("docs/interface/screens.json").AsArray();
            CollectionAssert.AreEquivalent(
                list.Where(screen => screen["clients"]["unity"].Kind == JsonKind.Bool).Select(screen => screen.Str("id")), Pictures.Select(picture => picture.Id));
        }

        [TestCaseSource(nameof(Pictures))]
        public void ThePlayerGetsToTheScreen(ScreenPicture picture)
        {
            using var stage = new ScreenStage(picture);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                if (way == picture.Go.Last()) StringAssert.DoesNotContain(picture.Words, stage.Words, "the words are there before the last way");
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            if (picture.Top != null) stage.Show(picture.Top);
            stage.CheckPlace(picture);
            // The log has marks for code. A panel shows them as they are.
            if (stage.Hud.Panels.Shown is { } panel) StringAssert.DoesNotContain("`", panel.Words);
            if (!stage.Hud.IsTradePanelOpen) return;
            // The picture is taken in each size, and a wide terminal has longer words in places.
            foreach (var (width, height) in ScreenRun.Sizes)
            {
                // The canvas is 900 high at least, as the smallest window is.
                float scale = Mathf.Min(width / 1600f, height / 900f);
                var screen = new Vector2(width / scale, height / scale);
                ((RectTransform)stage.Hud.Terminal.Root.transform.parent).sizeDelta = screen;
                stage.Hud.Terminal.LayOut(screen);
                stage.Hud.DrawTerminal();
                stage.CheckPlace(picture);
            }
        }

        private static void Frames(int count) => Time.frameCount += count;

        [Test]
        public void WhatMovesInAPictureIsAtTheSamePlaceInEveryRun()
        {
            // Another run draws its first picture after other frames, at another time.
            string Run(int framesBefore)
            {
                Frames(framesBefore);
                using var stage = new ScreenStage(Pictures.First(picture => picture.Id == "main-log"));
                Frames(90);
                var station = stage.Game.StationWorld;
                typeof(StationWorldController).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(station, null);
                var shuttles = station.GetComponentsInChildren<Transform>(true).Where(one => one.name.Contains("Shuttle")).ToList();
                CollectionAssert.IsNotEmpty(shuttles);
                return string.Join("\n", shuttles.Select(one => $"{one.position.x:R} {one.position.y:R}")) + $"\n{TacSim.Time.unscaledTime:R} {TacSim.Time.Now:s}";
            }
            string first = Run(0);
            Assert.AreEqual(first, Run(4321));
            StringAssert.Contains("61.5 ", first);
            Assert.AreEqual(Time.unscaledTime, TacSim.Time.unscaledTime, "the client goes by Unity's clock again");
            CollectionAssert.AreEqual(new[] { "Time.cs" }, FilesOfTheClientWith("UnityEngine.Time"));
        }

        [Test]
        public void AToastIsWholeInThePictureOfEachSize()
        {
            var picture = Pictures.First(one => one.Id == "main-toasts");
            using var stage = new ScreenStage(picture);
            stage.Pass(ScreenStage.SettleMs);
            picture.Go.Single()(stage);
            stage.Pass(ScreenStage.SettleMs);
            var pill = stage.Hud.MailNotice;
            // It comes up at its start, and stands in its place in the first picture.
            for (int frame = 0; frame < picture.Settle + ScreenRun.LayoutFrames; frame++) stage.Hud.StepNotices(TacSim.Time.unscaledDeltaTime);
            float place = pill.Root.offsetMax.y;
            // After each size come the frames of the layout and two more.
            for (int frame = 0; frame < ScreenRun.Sizes.Length * (ScreenRun.LayoutFrames + 2); frame++) stage.Hud.StepNotices(TacSim.Time.unscaledDeltaTime);
            Assert.AreEqual(place, pill.Root.offsetMax.y, 0.01f);
            stage.CheckPlace(picture);
        }

        [Test]
        public void ARunThatThePersonStopsPutsEverythingBack()
        {
            PlayerPrefs.InMemory = new Dictionary<string, object>();
            TacSim.Time.StartPicture(System.DateTime.UnixEpoch);
            AudioListener.volume = 0f;
            UnityEngine.Time.captureDeltaTime = TacSim.Time.PictureFrame;
            ScreenRun.Changed(PlayModeStateChange.EnteredEditMode);
            Assert.IsNull(PlayerPrefs.InMemory);
            Assert.AreNotEqual(System.DateTime.UnixEpoch, TacSim.Time.Now);
            Assert.AreEqual(1f, AudioListener.volume);
            Assert.AreEqual(0f, UnityEngine.Time.captureDeltaTime);
        }

        /// <summary>The other files say the name of the class alone, and so they get the one that a picture turns aside.</summary>
        private static IEnumerable<string> FilesOfTheClientWith(string words)
        {
            string runtime = Path.Combine(RecordedPortServer.Root("unity/Assets/_TacSim/Scripts/Runtime/AssemblyInfo.cs"), "unity/Assets/_TacSim/Scripts/Runtime");
            return Directory.GetFiles(runtime, "*.cs", SearchOption.AllDirectories).Where(file => File.ReadAllText(file).Contains(words)).Select(Path.GetFileName);
        }

        [Test]
        public void APictureNeitherReadsNorChangesTheSettingsOfThisComputer()
        {
            const string key = "TacSim.ScreenTests";
            PlayerPrefs.InMemory = new Dictionary<string, object>();
            try
            {
                PlayerPrefs.SetInt(key, 3);
                Assert.AreEqual(3, PlayerPrefs.GetInt(key, 1));
                Assert.IsTrue(PlayerPrefs.HasKey(key));
                Assert.IsFalse(UnityEngine.PlayerPrefs.HasKey(key));
                PlayerPrefs.DeleteKey(key);
                Assert.AreEqual(1, PlayerPrefs.GetInt(key, 1));
            }
            finally
            {
                PlayerPrefs.InMemory = null;
            }
            CollectionAssert.AreEqual(new[] { "PlayerPrefs.cs" }, FilesOfTheClientWith("UnityEngine.PlayerPrefs"));
        }

        [Test]
        public void ScreenStateExporter_ExportsHudModalsAndPanelsForStudio()
        {
            var picture = Pictures.First(one => one.Id == "trade-exchange");
            using var stage = new ScreenStage(picture);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }

            var exported = ScreenStateExporter.Export(stage, picture, 1920, 1080, modelsImported: true);
            Assert.AreEqual(1L, exported["schemaVersion"].AsLong());
            Assert.AreEqual("trade-exchange", exported["catalog"].Str("screenId"));
            Assert.AreEqual("trade Exchange", exported["catalog"].Str("openAt"));
            Assert.IsTrue(exported["hud"]["modals"].AsArray().Any(m => m.Str("id") == "trade_terminal" && m.Bool("isOpen")));
            Assert.IsTrue(exported["panels"]["portFeeds"].AsArray().Count > 0);
            Assert.AreEqual("Recorded", exported["panels"]["connection"].Str("connectedServer"));
            var log = exported["hud"]["recentChatLog"].AsArray();
            Assert.Greater(log.Count, 0);
            foreach (var chatRow in log) Assert.AreNotEqual("TacSim.UI.TacSimLogLine", chatRow.Str("tab"));
            Assert.AreEqual(stage.Hud.PanelBar.ConnectionWord, exported["hud"].Str("netBadgeText"));
            CollectionAssert.Contains(exported["hud"]["roomNpcNames"].AsArray().Select(name => name.AsString()), "Nadia Okafor-Sato");
        }

        [Test]
        public void ScreenRun_ParseSizes_SupportsSingleMultipleAndFallback()
        {
            var single = ScreenRun.ParseSizes("2560x1440");
            Assert.AreEqual(1, single.Length);
            Assert.AreEqual((2560, 1440), single[0]);

            var multi = ScreenRun.ParseSizes("1920x1080,1280x720");
            Assert.AreEqual(2, multi.Length);
            Assert.AreEqual((1920, 1080), multi[0]);
            Assert.AreEqual((1280, 720), multi[1]);

            var fallback = ScreenRun.ParseSizes("invalid");
            CollectionAssert.AreEqual(ScreenRun.Sizes, fallback);
        }

        [Test]
        public void StandaloneCatalogRunner_ParseSizes_SupportsSingleMultipleAndFallback()
        {
            var single = TacSim.Catalog.StandaloneCatalogRunner.ParseSizes("2560x1440");
            Assert.AreEqual(1, single.Length);
            Assert.AreEqual((2560, 1440), single[0]);

            var multi = TacSim.Catalog.StandaloneCatalogRunner.ParseSizes("1920x1080,1280x720");
            Assert.AreEqual(2, multi.Length);
            Assert.AreEqual((1920, 1080), multi[0]);
            Assert.AreEqual((1280, 720), multi[1]);

            var fallback = TacSim.Catalog.StandaloneCatalogRunner.ParseSizes("bad");
            CollectionAssert.AreEqual(TacSim.Catalog.StandaloneCatalogRunner.DefaultSizes, fallback);
        }
    }
}
