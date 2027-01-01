using System;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The panel of the helm of a ship that stopped on its way, on the recorded server.</summary>
    [TestFixture]
    internal sealed class TacSimHelmStoppedTests
    {
        private static void With(Action<ScreenStage> check, Action<ScreenStage> set = null)
        {
            var picture = ScreenPictures.All.First(one => one.Id == "helm-wreck");
            using var stage = new ScreenStage(picture);
            set?.Invoke(stage);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var go in picture.Go)
            {
                go(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            stage.Hud.FollowHelm();
            stage.Hud.Helm.Draw();
            Assert.AreEqual(TacSimHelmBoard.Stopped, stage.Hud.HelmState.Board);
            check(stage);
        }

        private static string[] Lines(ScreenStage stage) => stage.Hud.Helm.Words.Split('\n');
        private static JsonNode Hull(ScreenStage stage) => stage.Server.Frames["port.fleet"]["hulls"]["rows"][0];
        private static Text Kicker(ScreenStage stage, string says) => stage.Hud.Helm.Into.GetComponentsInChildren<Text>().Single(text => text.text == says);

        [TestCase(0)]
        [TestCase(40)]
        public void AWreck(int hull) => With(stage =>
        {
            CollectionAssert.AreEqual(new[]
            {
                "Wreck", TacSimHelmStopped.Title, "The passage stopped: carrier hull disabled into an open-epoch derelict", "The ship goes no further until it is towed in or staff place it.",
                "Leg 1 to Kirkwood: passed · Leg 2 to Stickney Yards: not reached", TacSimHelmStopped.NoAct,
            }, Lines(stage));
            Assert.AreEqual(TacSimPalette.Red, Kicker(stage, "WRECK").color);
            stage.Hud.ShowPlace(TacSimPlaceLine.OnShip(new MushRoomView { TacSim = new TacSimRoomAmbient { HullName = "Salt Moth", ClassWord = "Dray", Mark = "FPC-D-0401" } }, "Bridge"));
            StringAssert.Contains("A WRECK, ON THE WAY TO STICKNEY", stage.Hud.PlaceWords, "the trade feed names no port any more, and the header says it all the same");
            // Each leg is one plain piece by its share of the time: the one behind the ship is light, the other dark, and nothing marks the ship.
            var bar = ((TacSimHelmStopped)stage.Hud.Helm.PageOf(TacSimHelmBoard.Stopped)).Bar;
            var pieces = bar.Root.GetComponentsInChildren<Image>();
            CollectionAssert.AreEquivalent(new[] { "Over_0", "Ahead_1" }, pieces.Select(image => image.name));
            Assert.IsTrue(pieces.All(image => image.sprite == null), "no hatch");
            Assert.AreEqual(Mathf.Round(744f * 72_927f / 357_853f) - 2f, pieces.Single(image => image.name == "Over_0").rectTransform.sizeDelta.x);
            CollectionAssert.IsEmpty(stage.Hud.Helm.Into.GetComponentsInChildren<Button>());
        }, stage => stage.Server.Frames["space.cockpit"]["hull_pct"] = JsonNode.FromLong(hull));

        /// <summary>Only the mode of the cockpit makes it a wreck, and not a hull of 0.</summary>
        [Test]
        public void AShipThatStoppedAndIsNoWreck() => With(stage =>
        {
            Assert.AreEqual(("Stopped", TacSimHelmStopped.Title), (Lines(stage)[0], Lines(stage)[1]));
            Assert.AreEqual(TacSimPalette.TextMuted, Kicker(stage, "STOPPED").color);
        }, stage => stage.Server.Frames["space.cockpit"] = JsonNode.Parse(@"{""active"":false,""hull_pct"":0}"));

        [Test]
        public void TheServerDidNotSayWhy() => With(stage =>
        {
            CollectionAssert.AreEqual(new[] { "Wreck", TacSimHelmStopped.Title, TacSimHelmStopped.NoReason, TacSimHelmStopped.NoAct }, Lines(stage));
            Assert.IsFalse(((TacSimHelmStopped)stage.Hud.Helm.PageOf(TacSimHelmBoard.Stopped)).Bar.Root.gameObject.activeSelf);
        }, stage => Hull(stage)["voyage"]["stopped_text"] = JsonNode.Null);

        /// <summary>The reason of another ship, which the player commands from here, is not that of this one.</summary>
        [Test]
        public void TheReasonOfAnotherShipIsNotThere() => With(stage => CollectionAssert.Contains(Lines(stage), TacSimHelmStopped.NoReason), stage => Hull(stage)["hull_id"] = JsonNode.FromString("#449"));

        /// <summary>A wreck can still hold another one: the row of the line is in every panel of the helm.</summary>
        [Test]
        public void WhatHangsOnItIsThere() => With(stage => CollectionAssert.IsSubsetOf(new[] { "On the line: Drifter", "Let go" }, Lines(stage)),
            stage => stage.Server.Frames["space.cockpit"] = ScreenPictures.Cockpit("adrift", 0, 0, @",""tow"":{""hull_id"":""#812"",""name"":""Drifter"",""contact_id"":null},""clamp"":null",
                @",{""order"":""+helm/tow release"",""can_give"":false,""refusal"":0}"));
    }
}
