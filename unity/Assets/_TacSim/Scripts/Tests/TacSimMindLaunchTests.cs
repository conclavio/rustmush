using System;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The launch of a rig with a mind of the player, in the vehicle bay on a pad.</summary>
    [TestFixture]
    internal sealed class TacSimMindLaunchTests
    {
        private const string OneOut = @"{""slot"":1,""state"":""out""},{""slot"":2,""state"":""bay""}", BothIn = @"{""slot"":1,""state"":""bay""},{""slot"":2,""state"":""bay""}", NoneIn = @"{""slot"":1,""state"":""out""},{""slot"":2,""state"":""out""}";

        private static void With(string rigs, Action<ScreenStage> check, string onPad = "true")
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "mind-launch", Room = "bridge", Before = one => one.Server.Frames.Remove("site.map") });
            stage.Hud.BindWsClient(stage.Server.Client);
            ScreenPictures.StandInTheBay(stage, rigs, onPad);
            stage.Pass(ScreenStage.SettleMs);
            stage.Server.Commands.Clear();
            check(stage);
        }

        private static string Words(ScreenStage stage) => stage.Hud.Talks.Panel.Words;
        private static int[] Rigs(ScreenStage stage) => stage.Hud.GetComponentsInChildren<TacSimKitTouch>().Select(touch => touch.On?.Id).Where(id => id != null && id.StartsWith("bay:launch-mind:")).Select(id => int.Parse(id.Substring(16))).ToArray();
        private static void Write(ScreenStage stage, string mind, string organization = null)
        {
            stage.Type("filed:12", mind);
            if (organization != null) stage.Type("organization", organization);
        }

        private static void Press(ScreenStage stage, int slot)
        {
            ScreenStage.AMoment();
            Time.unscaledTime += TacSimKitDesk.HoldSeconds + 0.1f;
            stage.PressAct(TacSimMindLaunch.IdOf(slot));
            stage.Pass(50);
        }

        [Test]
        public void TheRigInTheBayHasTheButton_AndItsNumberGoesOut() => With(OneOut, stage =>
        {
            CollectionAssert.AreEqual(new[] { 2 }, Rigs(stage));
            StringAssert.Contains("Launch down the stern ramp", Words(stage));
            Write(stage, "filed:12");
            Press(stage, 2);
            CollectionAssert.IsEmpty(stage.Server.Commands);
            StringAssert.Contains("Press again to send: launches rig 2 down the stern ramp with the mind filed:12.", Words(stage));
            StringAssert.DoesNotContain(", for ", Words(stage));
            Press(stage, 2);
            CollectionAssert.AreEqual(new[] { "+tv/2/launch mind=filed:12 go" }, stage.Server.Commands);
        });

        [Test]
        public void AFirstPressOnOneRig_IsNotTheSecondOfTheOther() => With(BothIn, stage =>
        {
            CollectionAssert.AreEquivalent(new[] { 1, 2 }, Rigs(stage));
            Write(stage, "42", "larkline");
            Press(stage, 1);
            Press(stage, 2);
            CollectionAssert.IsEmpty(stage.Server.Commands);
            StringAssert.Contains("launches rig 2 down the stern ramp with the mind filed:42, for larkline.", Words(stage));
            Press(stage, 2);
            CollectionAssert.AreEqual(new[] { "+tv/2/launch mind=filed:42 org=larkline go" }, stage.Server.Commands);
        });

        [Test]
        public void AnEmptyOrABadBoxSendsNothing() => With(OneOut, stage =>
        {
            void Is(string says)
            {
                StringAssert.Contains(says, Words(stage));
                Assert.Throws<InvalidOperationException>(() => Press(stage, 2));
            }
            Is(TacSimMindLaunch.NameOne);
            Write(stage, "what:12");
            Is(TacSimMindLaunch.NameOne);
            Write(stage, "filed:12", "two words");
            Is(TacSimMindLaunch.OneWord);
            CollectionAssert.IsEmpty(stage.Server.Commands);
        });

        [Test]
        public void WithoutARigInTheBay_OrOffAPad_ThereAreNoFields()
        {
            foreach (var (rigs, pad) in new[] { (NoneIn, "true"), (string.Empty, "true"), (BothIn, "false") }) With(rigs, stage =>
            {
                CollectionAssert.IsEmpty(Rigs(stage));
                StringAssert.DoesNotContain("LAUNCH WITH A MIND", Words(stage).ToUpperInvariant());
            }, pad);
        }

        [Test]
        public void WhileNobodySaidWhichRigsThereAre_ThePlayerPicksThePlace() => With(null, stage =>
        {
            CollectionAssert.AreEqual(new[] { 1 }, Rigs(stage));
            stage.PressNamed("MindLaunchRig_3");
            CollectionAssert.AreEqual(new[] { 3 }, Rigs(stage));
            Write(stage, "draft:scout");
            Press(stage, 3);
            Press(stage, 3);
            CollectionAssert.AreEqual(new[] { "+tv/3/launch mind=draft:scout go" }, stage.Server.Commands);
        });

        [Test]
        public void ARigAtWorkHasItsOwnReason()
        {
            var launch = new TacSimMindLaunch { UnlessBusy = (act, order) =>
            {
                if (order == "+tv/1 launch") (act.Command, act.Names, act.Reason) = (null, null, "Rig 1: Scanning");
                return act;
            } };
            Assert.AreEqual(("Rig 1: Scanning", true), (launch.ActFor(1, "filed:12", null).Reason, launch.ActFor(2, "filed:12", null).IsOn));
        }

        [Test]
        public void AnotherCharacterFindsTheBoxesEmpty() => With(BothIn, stage =>
        {
            Write(stage, "filed:12", "larkline");
            stage.Hud.Talks.Forget();
            stage.Hud.Talks.Panel.Close();
            ScreenPictures.StandInTheBay(stage, BothIn);
            StringAssert.Contains(TacSimMindLaunch.NameOne, Words(stage));
        });
    }
}
