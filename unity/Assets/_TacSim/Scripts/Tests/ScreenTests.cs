using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using UnityEngine;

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
            Time.unscaledTime += 60f;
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
            // The other files say PlayerPrefs alone, and so they get the one that a picture turns aside.
            string runtime = Path.Combine(RecordedPortServer.Root("unity/Assets/_TacSim/Scripts/Runtime/AssemblyInfo.cs"), "unity/Assets/_TacSim/Scripts/Runtime");
            CollectionAssert.AreEqual(new[] { "PlayerPrefs.cs" }, Directory.GetFiles(runtime, "*.cs", SearchOption.AllDirectories)
                .Where(file => File.ReadAllText(file).Contains("UnityEngine.PlayerPrefs")).Select(Path.GetFileName));
        }
    }
}
