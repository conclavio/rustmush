#if !UNITY_5_3_OR_NEWER
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The line of what goes on: a row for each rig at work, and each reason once.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private string[] GoesOn => NewGround.PartOf(TacSimGroundPlace.GoesOn).Words.Split(new[] { '\n' }, System.StringSplitOptions.RemoveEmptyEntries);

        [Test]
        public void TheRow_SaysWhatTheRigDoes_HowLong_AndWhatWaits()
        {
            TheFoot(TacSimGroundFrames.Site("run"), 8_200);
            CollectionAssert.AreEqual(new[] { $"Rig 1: Mining metal ore at M165, cycle 1 of 4 | 1:06 left | {TacSimGroundWords.RunHolds}" }, GoesOn);
            Maps2(DoingNow(TacSimGroundFrames.Site("rest"), "mine", ACore));
            CollectionAssert.AreEqual(new[] { $"Rig 1: Coring M165 | 0:31 left | {TacSimGroundWords.CoreHolds}" }, GoesOn);
            Maps2(DoingNow(TacSimGroundFrames.Site("rest"), "drive"));
            CollectionAssert.AreEqual(new[] { $"Rig 1: Driving | 0:31 left | {TacSimGroundWords.ActHolds}" }, GoesOn);
            Maps2(TacSimGroundFrames.Site("plan"));
            CollectionAssert.AreEqual(new[] { $"Rig 1: on plan 1 | {TacSimGroundWords.PlanHolds}" }, GoesOn, "between two steps");
            Maps2(TacSimGroundFrames.Site("rest"));
            CollectionAssert.IsEmpty(GoesOn);
            Assert.AreEqual(56f, NewGround.PlaceOf(TacSimGround.FootBox).height, "then it is not there");
        }

        /// <summary>The bar goes on in each frame, and the time in each second.</summary>
        [Test]
        public void TheBar_GoesByTheClockOfTheGame()
        {
            TheFoot(TacSimGroundFrames.Site("run"), 7_978);
            float Bar() => _coord.Hud.GetComponentsInChildren<Image>(true).Single(image => image.name == TacSimGoesOnLine.BarName && image.transform.parent.gameObject.activeInHierarchy).rectTransform.sizeDelta.x;
            Frame(30f);
            Assert.AreEqual(692f * 30f / 75f, Bar(), 8f);
            float was = Bar();
            Frame(0.5f);
            Assert.Greater(Bar(), was, "between two seconds too");
            Assert.AreEqual(0f, TacSimGoesOnWords.Done(TacSimRigDoing.Read(TacSimGroundFrames.Site("run").Rig()), 0));
            Assert.IsNull(TacSimGoesOnWords.Done(TacSimRigDoing.Read(TacSimGroundFrames.Site("run").Rig()), null), "without a clock there is no bar");
        }

        [Test]
        public void ThePickedRig_StandsLowest_AndOnlyItsRowSaysWhatWaits()
        {
            var both = DoingNow(DoingNow(TacSimGroundFrames.Site("rest"), "drive"), "unload", slot: 2);
            TheFoot(both);
            CollectionAssert.AreEqual(new[] { $"Rig 1: Driving | 0:40 left | {TacSimGroundWords.ActHolds}", "Rig 2: Unloading into the hold | 0:40 left" }, GoesOn);
            var rows = _coord.Hud.GetComponentsInChildren<RectTransform>(true).Where(one => one.name == TacSimGoesOnLine.RowName && one.gameObject.activeInHierarchy).ToList();
            Assert.Less(rows[0].offsetMin.y, rows[1].offsetMin.y, "the first row is the lowest");
        }

        /// <summary>A refusal of the server is whole and red, and it goes with the next press. What the rig does stands beside it.</summary>
        [Test]
        public void ARefusal_StandsWholeUntilTheNextPress()
        {
            TheFoot(TacSimGroundFrames.Site("run"), 8_200);
            _coord.Hud.TriggerContextActionSlot(0);
            const string why = "The mast of rig 1 is down for repairs at the yard, and it reads nothing until somebody there has put it up again and signed for it in the book.";
            _server.Deliver("sys", $@"[{{ ""text"": ""{why}"", ""tag"": ""error"" }}]");
            _server.Client.PumpMainThread();
            Frame();
            Assert.AreEqual(($"! Rig 1: order refused | {why}", 2), (GoesOn[0], GoesOn.Length));
            var sentence = _coord.Hud.GetComponentsInChildren<Text>(true).Single(text => text.text == why && text.gameObject.activeInHierarchy);
            Assert.Greater(sentence.rectTransform.sizeDelta.y, TacSimGoesOnLine.SentenceLine, "it wraps and is not cut");
            _coord.Hud.TriggerContextActionSlot(3);
            Frame();
            Assert.AreEqual(1, GoesOn.Length);
        }

        /// <summary>The ramp is up, so nothing that begins on it goes.</summary>
        [Test]
        public void OfAShipThatIsCleared_NothingLeavesTheBay()
        {
            TheFoot();
            Asks();
            PickRigTwo();
            Maps2(PickedRigTwo());
            Assert.AreEqual("1246", SlotsOn);
            foreach (var (name, value) in new (string, object)[] { ("IsVoyageDeparting", true), ("VoyageDestination", "Ceres Freeport") }) typeof(TacSimTradeAndShipState).GetProperty(name).SetValue(Trade, value);
            NewGround.Touch();
            Frame();
            Assert.AreEqual("4", SlotsOn);
            CollectionAssert.AreEqual(new[] { $"Rig 2 | {TacSimGroundWords.Cleared(NewGround.ShipName, "Ceres Freeport")}" }, GoesOn, "once, and not what the drill says beside it");
        }

        [Test]
        public void ARigOnAnotherSite_TakesNoOrder()
        {
            TheFoot();
            var away = PickedRigTwo();
            Asks();
            PickRigTwo();
            Maps2(away);
            Status(2, "out", site: "occator_port");
            Frame();
            Assert.AreEqual("4", SlotsOn);
            CollectionAssert.AreEqual(new[] { "Rig 2 | Rig 2 is not on this site." }, GoesOn);
        }

        [Test]
        public void OnAPocketThatIsWorkedOut_TheReasonOfTheDrillStandsOnTheLine()
        {
            TheFoot(TacSimGroundFrames.Site("ended"));
            CollectionAssert.AreEqual(new[] { "Rig 1 | M165 is worked out." }, GoesOn);
            Assert.AreEqual("3 Mine metal ore | as many as fit (off)", Slots[2]);
        }
    }
}
#endif
