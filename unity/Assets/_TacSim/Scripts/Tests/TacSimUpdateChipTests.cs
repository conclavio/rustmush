using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>A newer client: its chip, the two presses, the download, a failure, and the clean way out before the restart.</summary>
    [TestFixture]
    internal sealed class TacSimUpdateChipTests
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string Deed = "Press again: downloads 84 MB, then closes and restarts the game.";
        private static readonly float Right = -TacSimFrameLayout.SideMargin;

        [TearDown]
        public void TearDown() => TacSimSecondPress.DropWaiting();

        private static void With(string id, Action<ScreenStage, TacSimUpdateChip> check)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            ScreenPictures.NewClient(stage);
            Frame(stage);
            check(stage, stage.Hud.UpdateChip);
        }

        private static void Frame(ScreenStage stage) => typeof(TacSimHudController).GetMethod("LateUpdate", Hidden).Invoke(stage.Hud, null);
        private static void Seconds(float seconds) => Time.frameCount += (int)(seconds / TacSim.Time.PictureFrame) + 2;
        private static float RightOf(RectTransform one) => one.offsetMax.x;

        // ---- The words --------------------------------------------------------------------------------------

        [TestCase(88_000_000L, "2026-12-29T18:04:00Z", "84 MB · built Dec 29")]
        [TestCase(88_000_000L, "2026-12-29T23:30:00-05:00", "84 MB · built Dec 30")]
        [TestCase(88_000_000L, "", "84 MB")]
        [TestCase(0L, "2026-01-02T00:00:00Z", "built Jan 2")]
        [TestCase(88_000_000L, "yesterday", "84 MB")]
        [TestCase(12L, "", "1 MB")]
        [TestCase(0L, "", "")]
        public void AnUpdateSaysItsSizeAndItsDay_AndNeverACommit(long bytes, string built, string about)
        {
            var found = ScreenPictures.NewerClient(bytes: bytes, built: built);
            Assert.AreEqual(about, found.LatestEntry.About);
            StringAssert.StartsWith("Update available", found.FormatSummary());
            StringAssert.DoesNotContain("99aa11bb2", found.FormatSummary());
            StringAssert.DoesNotContain("0463442b8", found.FormatSummary());
        }

        [Test]
        public void TheChipStandsLeftOfTheFigures_AndGoesWithThem() => With("main-log", (stage, chip) =>
        {
            Assert.AreEqual("Update · 84 MB · built Dec 29", chip.Words);
            Assert.AreEqual(stage.Hud.PanelBar.StripLeft - 8f, RightOf(chip.Root), 0.01f);
            Assert.AreEqual(-74f, chip.Root.offsetMax.y, 0.01f);
            Assert.AreEqual(32f, chip.Root.offsetMax.y - chip.Root.offsetMin.y, 0.01f);
            stage.PressNamed("Nav_Cargo");
            Frame(stage);
            Assert.AreEqual(string.Empty, chip.Words);
            stage.PressNamed("Nav_Cargo");
            Frame(stage);
            Assert.AreEqual("Update · 84 MB · built Dec 29", chip.Words);
            stage.Hud.DisplayOptions.ToggleCinematicHudMode();
            Assert.AreEqual(string.Empty, chip.Words);
        });

        // ---- The two presses --------------------------------------------------------------------------------

        [Test]
        public void OnePressOnlySaysWhatTheSecondDoes_AndTheSecondStartsIt() => With("main-log", (stage, chip) =>
        {
            int installs = 0;
            stage.Hud.OnClientUpdateInstallRequested += () => installs++;
            stage.PressNamed("UpdateFace");
            Assert.AreEqual(0, installs);
            Assert.AreEqual($"Restart now to update\n{Deed}", chip.Words);
            Assert.AreEqual(40f, chip.Root.offsetMax.y - chip.Root.offsetMin.y, 0.01f);
            Assert.LessOrEqual(chip.Note.offsetMax.x - chip.Note.offsetMin.x, 320f);
            Assert.LessOrEqual(chip.Note.offsetMax.y, chip.Root.offsetMin.y, "it hangs under the button");
            Assert.AreEqual(RightOf(chip.Root), RightOf(chip.Note), 0.01f);
            Assert.AreEqual("PanelBarLayer", chip.Note.parent.name, "above the banners and the target");
            stage.PressNamed("UpdateNow");
            Assert.AreEqual(1, installs);
            CollectionAssert.IsEmpty(stage.Server.Commands.Where(line => line == "QUIT"), "nobody leaves before the files are there");
        });

        [Test]
        public void TheFirstPressFallsBack_AfterItsTime_AndWhenAWindowOpens() => With("main-log", (stage, chip) =>
        {
            stage.PressNamed("UpdateFace");
            Seconds(TacSimSecondPress.WindowSeconds);
            stage.Pass(10);
            Assert.AreEqual("Update · 84 MB · built Dec 29", chip.Words);
            stage.PressNamed("UpdateFace");
            Assert.IsTrue(chip.IsArmed);
            stage.PressNamed("Nav_Cargo");
            Frame(stage);
            stage.PressNamed("Nav_Cargo");
            Frame(stage);
            Assert.IsFalse(chip.IsArmed);
            Assert.AreEqual("Update · 84 MB · built Dec 29", chip.Words);
        });

        [Test]
        public void ItSaysWhatBecomesOfTheShip_AndWhereTheClientCannotTakeItsOwnPlaceItSaysThat()
        {
            With("main-under-way", (stage, chip) =>
            {
                stage.PressNamed("UpdateFace");
                StringAssert.Contains($"{Deed} A ship under way flies on by itself.", chip.Words);
            });
            With("main-log", (stage, chip) =>
            {
                chip.CanSwap = () => false;
                stage.Hud.ShowClientUpdateAvailable(ScreenPictures.NewerClient("77cc33dd4"));
                stage.PressNamed("UpdateFace");
                Assert.AreEqual("Open the download\nPress again: opens the download in your browser.", chip.Words);
            });
        }

        // ---- The download and its end ------------------------------------------------------------------------

        [Test]
        public void TheDownloadCounts_AndTheCheckHasItsWords_AndNothingCanBePressed() => With("main-log", (stage, chip) =>
        {
            stage.Hud.ShowUpdateStep(ClientUpdateStep.Downloading, 0.42f, "Downloading update... 42% (35.3 / 84.0 MB)");
            Assert.AreEqual("Updating 42%", chip.Words);
            float width = chip.Root.offsetMax.x - chip.Root.offsetMin.x;
            stage.Hud.ShowUpdateStep(ClientUpdateStep.Downloading, 1f, "Downloading update...");
            Assert.AreEqual("Updating 100%", chip.Words);
            Assert.AreEqual(width, chip.Root.offsetMax.x - chip.Root.offsetMin.x, 0.01f, "it stands still while it counts");
            Assert.Throws<InvalidOperationException>(() => stage.PressNamed("UpdateFace"));
            // The server greets the client again in the middle of it.
            stage.Hud.ShowClientUpdateAvailable(ScreenPictures.NewerClient("77cc33dd4"));
            Assert.AreEqual("Updating 100%", chip.Words);
            stage.Hud.ShowUpdateStep(ClientUpdateStep.Verifying, 1f, "Verifying SHA-256 checksum...");
            Assert.AreEqual("Verifying SHA-256 checksum...", chip.Words);
        });

        [Test]
        public void AFailureHasItsWholeReason_AndTryAgainTakesTwoPresses() => With("main-log", (stage, chip) =>
        {
            int installs = 0;
            stage.Hud.OnClientUpdateInstallRequested += () => installs++;
            stage.Hud.ShowUpdateStep(ClientUpdateStep.Downloading, 0.84f, "Downloading update...");
            const string why = "Download failed (404): the file is not on the server any more, so ask it for the new one and try again.";
            stage.Hud.ShowUpdateEnd(ClientUpdateEnd.Failed, why);
            Assert.AreEqual($"Update failed\n{why}\nTry again", chip.Words);
            StringAssert.DoesNotContain("%", stage.Words);
            stage.PressNamed("UpdateAgain");
            Assert.AreEqual(0, installs, "it ends in a restart too");
            StringAssert.Contains(why, chip.Words);
            StringAssert.Contains(Deed, chip.Words);
            Assert.AreEqual(3, chip.Note.GetComponentsInChildren<Text>().Length);
            stage.PressNamed("UpdateAgain");
            Assert.AreEqual(1, installs);
        });

        [Test]
        public void AWindowTakesTheReasonAway_AndAPressOnTheChipBringsItBack() => With("main-log", (stage, chip) =>
        {
            stage.Hud.ShowUpdateEnd(ClientUpdateEnd.Failed, "The disk is full.");
            stage.PressNamed("Nav_Cargo");
            Frame(stage);
            StringAssert.DoesNotContain("The disk is full.", stage.Words);
            stage.PressNamed("Nav_Cargo");
            Frame(stage);
            Assert.AreEqual("Update failed", chip.Words);
            stage.PressNamed("UpdateFace");
            StringAssert.Contains("The disk is full.", chip.Words);
            stage.PressNamed("UpdateFace");
            Assert.AreEqual("Update failed", chip.Words);
            // The same client is still there, and another one is news.
            stage.Hud.ShowClientUpdateAvailable(ScreenPictures.NewerClient());
            Assert.AreEqual("Update failed", chip.Words);
            stage.Hud.ShowClientUpdateAvailable(ScreenPictures.NewerClient("77cc33dd4"));
            Assert.AreEqual("Update · 84 MB · built Dec 29", chip.Words);
        });

        [Test]
        public void ABrowserThatHasTheDownloadIsNoFailure() => With("main-log", (stage, chip) =>
        {
            stage.Hud.ShowUpdateEnd(ClientUpdateEnd.OpenedInBrowser, "The download is open in your browser.");
            Assert.AreEqual("Update · 84 MB · built Dec 29\nThe download is open in your browser.", chip.Words);
            Seconds(8f);
            Frame(stage);
            Assert.AreEqual("Update · 84 MB · built Dec 29", chip.Words);
        });

        [Test]
        public void BehindTheLineOfAReplayTheChipSaysNothing() => With("replay-match", (stage, chip) =>
        {
            // Without an engine the screen has no size of its own.
            void Arrange() => stage.Hud.Room.Arrange(new Vector2(1600f, 900f), writes: false);
            Arrange();
            stage.Hud.StepNotices(0f);
            Assert.AreEqual(string.Empty, chip.Words, "the line of the match stands there");
            stage.Hud.ShowUpdateEnd(ClientUpdateEnd.Failed, "The disk is full.");
            Arrange();
            stage.Hud.StepNotices(0f);
            Assert.IsFalse(chip.Note.gameObject.activeSelf);
        });

        [Test]
        public void AnotherCharacterFindsTheChipAtRest() => With("main-log", (stage, chip) =>
        {
            stage.PressNamed("UpdateFace");
            stage.Hud.ResetSessionState();
            Assert.IsFalse(chip.IsArmed);
            Assert.IsFalse(chip.Note.gameObject.activeSelf);
            Assert.IsTrue(chip.IsOn, "the client is as old as before");
        });

        // ---- The game around it -------------------------------------------------------------------------------

        private static void Asks(ScreenStage stage, string server = "https://example.test") =>
            typeof(TacSimGameCoordinator).GetMethod("TriggerClientUpdateCheck", Hidden).Invoke(stage.Game, new object[] { server });

        [Test]
        public void TheFilesComeFirst_ThenTheGoodbye_ThenTheRestart() => With("main-log", (stage, chip) =>
        {
            var order = new List<string>();
            stage.Game.CheckForUpdate = _ => Task.FromResult(ScreenPictures.NewerClient());
            stage.Game.LoadUpdate = (entry, server, tell) =>
            {
                order.Add($"load {entry.Commit} {server}");
                tell(ClientUpdateStep.Downloading, 0.5f, "Downloading update...");
                order.Add(chip.Words);
                return Task.FromResult<(ClientUpdateEnd, string, Action)>((ClientUpdateEnd.Restarts, "Restarting the game...", () => order.Add("swap")));
            };
            stage.Game.CloseGame = () => order.Add("close");
            Asks(stage);
            stage.PressNamed("UpdateFace");
            stage.PressNamed("UpdateNow");
            CollectionAssert.AreEqual(new[] { "load 99aa11bb2 https://example.test", "Updating 50%" }, order);
            stage.Server.Pass(1);
            Assert.AreEqual(1, stage.Server.Commands.Count(line => line == "QUIT"));
            CollectionAssert.DoesNotContain(order, "swap", "the server has not said goodbye");
            stage.Tell("disconnect", JsonNode.Parse(@"{""reason"":[{""text"":""Goodbye.""}]}"));
            stage.Pass(10);
            CollectionAssert.AreEqual(new[] { "swap", "close" }, order.Skip(2));
        });

        [Test]
        public void ASwapThatCannotStartLeavesTheClientOpen_WithTheReasonOnTheSignIn() => With("main-log", (stage, chip) =>
        {
            int closed = 0;
            stage.Game.CloseGame = () => closed++;
            stage.Game.CheckForUpdate = _ => Task.FromResult(ScreenPictures.NewerClient());
            stage.Game.LoadUpdate = (_, __, ___) => Task.FromResult<(ClientUpdateEnd, string, Action)>((ClientUpdateEnd.Restarts, "Restarting the game...", () => throw new InvalidOperationException("no shell")));
            Asks(stage);
            typeof(MushWsClient).GetField("_isConnected", Hidden).SetValue(stage.Server.Client, false);
            stage.PressNamed("UpdateFace");
            stage.PressNamed("UpdateNow");
            Assert.AreEqual(0, closed);
            Assert.AreEqual("login", stage.Open);
            StringAssert.Contains("Update failed. no shell", stage.Words);
        });

        [Test]
        public void AfterAFailureTheServerIsAskedFirst() => With("main-log", (stage, chip) =>
        {
            var there = ScreenPictures.NewerClient();
            var loaded = new List<string>();
            stage.Game.CheckForUpdate = _ => Task.FromResult(there);
            stage.Game.LoadUpdate = (entry, _, __) =>
            {
                loaded.Add(entry.Commit);
                return Task.FromResult<(ClientUpdateEnd, string, Action)>((ClientUpdateEnd.Failed, "Download failed (404): gone", null));
            };
            Asks(stage);
            stage.PressNamed("UpdateFace");
            stage.PressNamed("UpdateNow");
            StringAssert.Contains("Download failed (404): gone", chip.Words);
            StringAssert.Contains("Failed: Download failed (404): gone", stage.Words, "the log has it too");
            there = ScreenPictures.NewerClient("77cc33dd4");
            stage.PressNamed("UpdateAgain");
            stage.PressNamed("UpdateAgain");
            CollectionAssert.AreEqual(new[] { "99aa11bb2", "77cc33dd4" }, loaded);
            Seconds(TacSimKitDesk.HoldSeconds);
            there = new ClientUpdateCheckResult { CheckedOk = false, ErrorMessage = "Update check failed (503)." };
            stage.PressNamed("UpdateAgain");
            stage.PressNamed("UpdateAgain");
            Assert.AreEqual(2, loaded.Count);
            StringAssert.Contains("Update check failed (503).", chip.Words);
            there = new ClientUpdateCheckResult { CheckedOk = true };
            stage.PressNamed("UpdateAgain");
            stage.PressNamed("UpdateAgain");
            Assert.AreEqual(2, loaded.Count);
            Assert.IsFalse(chip.IsOn, "the server has none now");
            // Later it has one, and the player is on the sign-in.
            stage.Hud.ShowClientUpdateAvailable(ScreenPictures.NewerClient("55ee66ff7"));
            Assert.IsTrue(stage.Hud.GetComponentsInChildren<Button>(true).Single(one => one.name == "LoginUpdateNowButton").interactable);
        });

        /// <summary>The server is asked while the chip works already, and it can have another client by then.</summary>
        [Test]
        public void ASecondTryThatLoadsANewerClient_SpeaksOfThatOne() => With("main-log", (stage, chip) =>
        {
            var there = ScreenPictures.NewerClient();
            stage.Game.CheckForUpdate = _ => Task.FromResult(there);
            stage.Game.LoadUpdate = (entry, _, __) =>
                Task.FromResult<(ClientUpdateEnd, string, Action)>((ClientUpdateEnd.Failed, $"{entry.Commit} is gone", null));
            Asks(stage);
            stage.PressNamed("UpdateFace");
            stage.PressNamed("UpdateNow");
            there = ScreenPictures.NewerClient("77cc33dd4", bytes: 188_000_000L);
            stage.PressNamed("UpdateAgain");
            stage.PressNamed("UpdateAgain");
            StringAssert.Contains("77cc33dd4 is gone", chip.Words);
            // The next greeting of the server.
            stage.Hud.ShowClientUpdateAvailable(there);
            StringAssert.Contains("77cc33dd4 is gone", chip.Words, "nobody tried again");
            Seconds(TacSimKitDesk.HoldSeconds);
            stage.PressNamed("UpdateAgain");
            StringAssert.Contains("downloads 179 MB", chip.Words);
        });

        [Test]
        public void TheLogTellsOfAClientOnce_AndAnotherServerCanHaveNone() => With("main-log", (stage, chip) =>
        {
            var there = ScreenPictures.NewerClient();
            int asked = 0;
            stage.Game.CheckForUpdate = _ => { asked++; return Task.FromResult(there); };
            int Told() => stage.Words.Split(new[] { "A new client is ready" }, StringSplitOptions.None).Length - 1;
            Asks(stage);
            Asks(stage);
            Assert.AreEqual((1, 1), (asked, Told()), "the sign-in and the greeting are one question");
            Seconds(11f);
            Asks(stage);
            Assert.AreEqual((2, 1), (asked, Told()));
            // Found on the sign-in, and told as soon as there is a log.
            there = ScreenPictures.NewerClient("77cc33dd4");
            Seconds(11f);
            stage.Hud.ShowLoginOverlay(true);
            Asks(stage);
            stage.Hud.ShowLoginOverlay(false);
            Asks(stage);
            Assert.AreEqual((3, 1), (asked, Told()), "the log of the last visit is gone");
            there = new ClientUpdateCheckResult { CheckedOk = true };
            Asks(stage, "https://other.test");
            Assert.IsFalse(chip.IsOn);
            Assert.IsFalse(stage.Hud.IsUpdateBannerVisibleForTests);
        });
    }
}
