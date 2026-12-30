using System;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The pill for a letter that comes in, and the chip that brings a hidden HUD back.</summary>
    [TestFixture]
    internal sealed class TacSimMailNoticeTests
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

        private static void With(string id, Action<ScreenStage, TacSimMailNotice> check)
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
            typeof(TacSimHudController).GetMethod("LateUpdate", Hidden).Invoke(stage.Hud, null);
            check(stage, stage.Hud.MailNotice);
        }

        private static void Letter(ScreenStage stage, int unread)
        {
            stage.Tell("mail_notice", JsonNode.Parse($@"{{""unread"":{unread}}}"));
            stage.Server.Pass(1);
        }

        [Test]
        public void ALetterShowsThePillOnce_AndASecondOneChangesItsNumber() => With("main-log", (stage, pill) =>
        {
            Assert.IsFalse(pill.IsShown, "what waits since the sign-in is on Social alone");
            Letter(stage, 2);
            Assert.AreEqual("Mail: 2 unread", pill.Words);
            Assert.IsTrue(pill.HasCap);
            StringAssert.DoesNotContain("IC MAIL", stage.Words);
            stage.Hud.StepNotices(3f);
            Letter(stage, 3);
            Assert.AreEqual("Mail: 3 unread", pill.Words);
            stage.Hud.StepNotices(3.5f);
            Assert.IsTrue(pill.IsShown, "it stays as long again");
            stage.Hud.StepNotices(1f);
            Assert.IsFalse(pill.IsShown);
            Assert.AreEqual("3", stage.Hud.PanelBar.BadgeOf("Nav_Social"));
            Letter(stage, 0);
            Assert.IsFalse(pill.IsShown);
        });

        [Test]
        public void ItStandsUnderTheBanners_InTheMiddleBetweenTheColumnAndTheTracker() => With("main-log", (stage, pill) =>
        {
            Letter(stage, 2);
            stage.Hud.StepNotices(1f);
            Assert.AreEqual(stage.Hud.Room.MiddleFoot + 10f, -pill.Root.offsetMax.y, 0.01f);
            Assert.AreEqual(34f, pill.Root.offsetMax.y - pill.Root.offsetMin.y, 0.01f);
            Assert.AreEqual(850f, (pill.Root.offsetMin.x + pill.Root.offsetMax.x) / 2f, 1f);
        });

        [Test]
        public void InAFightItComesUnderItsLines_AndNamesNoKeyThatTheFightHasTaken() => With("cockpit-seat", (stage, pill) =>
        {
            Letter(stage, 2);
            stage.Hud.StepNotices(1f);
            Assert.AreEqual(stage.Hud.PanelBar.HasCap("Nav_Social"), pill.HasCap);
            Assert.GreaterOrEqual(-pill.Root.offsetMax.y, 226f);
        });

        [Test]
        public void TheCleanViewHasNone_AndAnotherCharacterNeither() => With("main-log", (stage, pill) =>
        {
            Letter(stage, 2);
            stage.Hud.ResetSessionState();
            Assert.IsFalse(pill.IsShown);
            Letter(stage, 2);
            stage.Hud.DisplayOptions.ToggleCinematicHudMode();
            Assert.IsFalse(pill.IsShown);
            Letter(stage, 3);
            Assert.IsFalse(pill.IsShown);
        });

        [Test]
        public void TheWayBackFromTheCleanViewSaysWhenTheConnectionIsLost() => With("main-3d-station", (stage, _) =>
        {
            var chip = stage.Hud.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == "CinematicRestoreChip");
            string[] Says() => chip.GetComponentsInChildren<Text>().Select(text => text.text).ToArray();
            CollectionAssert.AreEqual(new[] { "Restore HUD", "F9" }, Says());
            Assert.AreEqual(-24f, chip.offsetMax.x, 0.01f);
            Assert.AreEqual(-20f, chip.offsetMax.y, 0.01f);
            Assert.AreEqual(32f, chip.offsetMax.y - chip.offsetMin.y, 0.01f);
            float width = chip.offsetMax.x - chip.offsetMin.x;
            void Now(MushWsConnectionState state)
            {
                typeof(MushWsClient).GetProperty("State").SetValue(stage.Server.Client, state);
                stage.Hud.SetConnectionBadge(state);
                stage.Hud.StepNotices(0f);
            }
            Now(MushWsConnectionState.Reconnecting);
            CollectionAssert.AreEquivalent(new[] { "Restore HUD", "F9", "Reconnecting" }, Says());
            Assert.Greater(chip.offsetMax.x - chip.offsetMin.x, width);
            Now(MushWsConnectionState.Online);
            Assert.AreEqual(width, chip.offsetMax.x - chip.offsetMin.x, 0.01f);
            stage.PressNamed("RestoreHud");
            Assert.IsFalse(chip.gameObject.activeSelf);
            Assert.IsFalse(stage.Hud.IsCinematicHudActive);
        });
    }
}
