#if !UNITY_5_3_OR_NEWER
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The order of a leader to the player, and the two answers to it.</summary>
    public sealed class TacSimOrderToMeTests : TacSimFightCommandSeat
    {
        private string[] Buttons => ToMe.Buttons.Select(button => button.Says).ToArray();

        [Test]
        public void WithoutAnOrderTheCardIsNotThere()
        {
            Sit(Practice());
            Assert.AreEqual(0f, ToMe.High(380f));
            Push(Practice(order: OrderOf("HOLD"), leader: 3));
            Assert.AreEqual(80f, ToMe.High(380f), "one line, with the answers beside it");
            Push(Lead());
            Assert.AreEqual(0f, ToMe.High(380f));
        }

        [TestCase("HOLD", "hold")]
        [TestCase("ENGAGE", "engage")]
        [TestCase("SCREEN 90 degrees", "screen 90 degrees")]
        [TestCase("SUPPORT RB", "support RB")]
        [TestCase("ADVANCE 129,97", "advance to The Crossroads (B)")]
        [TestCase("ADVANCE 12,13", "advance to (12, 13)")]
        public void TheWordsAreThoseOfTheServer(string objective, string words)
        {
            Sit(Practice(order: OrderOf(objective), leader: 3));
            CollectionAssert.AreEqual(new[] { "Order from Margit Søndergaard-Achebe | not answered", words, "Wilco", "Negative" }, Lines(ToMe.Words));
        }

        [Test]
        public void OnePressAnswersAndTheOtherAnswerStays()
        {
            Sit(Practice(order: OrderOf("HOLD"), leader: 3));
            float high = ToMe.High(380f);
            ToMe.Buttons[0].Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "WILCO DT:7:2 3" }, Sent);
            Push(Practice(order: OrderOf("HOLD", "wilco"), leader: 3));
            StringAssert.Contains("you answered Wilco", ToMe.Words);
            CollectionAssert.AreEqual(new[] { "Negative" }, Buttons);
            Assert.AreEqual(high, ToMe.High(380f));
            Sent.Clear();
            Assert.IsTrue(Fight.PressKey(KeyCode.N, shift: true));
            CollectionAssert.AreEqual(new[] { "NEGATIVE DT:7:2 3" }, Sent, "the player may change it");
            Push(Practice(order: OrderOf("HOLD", "negative"), leader: 3));
            StringAssert.Contains("you answered Negative", ToMe.Words);
            CollectionAssert.AreEqual(new[] { "Wilco" }, Buttons);
        }

        /// <summary>An order with a place has the answers under it, and they stay there when one is given: what is under the card does not move for a press.</summary>
        [Test]
        public void TheHeightIsTheSameBeforeAndAfterTheAnswer()
        {
            Sit(Practice(order: OrderOf("ADVANCE 129,97"), leader: 3));
            Assert.Greater(ToMe.High(380f), 80f);
            // Names of every length, so also one that has room beside one answer and not beside two.
            for (int letters = 1; letters <= 24; letters++)
            {
                string order = "SUPPORT " + new string('R', letters);
                Push(Practice(order: OrderOf(order), leader: 3));
                float high = ToMe.High(380f);
                Push(Practice(order: OrderOf(order, "wilco"), leader: 3));
                Assert.AreEqual(high, ToMe.High(380f), order);
            }
        }

        [Test]
        public void AWreckHasNobodyToAnswerFor()
        {
            Sit(Practice(order: OrderOf("HOLD"), leader: 3, change: @"{ ""wreck"": true }"));
            Assert.AreEqual(0f, ToMe.High(380f));
            Assert.AreEqual(0f, Squad.High(380f));
        }

        [Test]
        public void WithoutAConnectionNoAnswerGoes()
        {
            Sit(Practice(order: OrderOf("HOLD"), leader: 3));
            LoseConnection();
            Assert.IsTrue(ToMe.Buttons.All(button => button.State == TacSimKitState.Off));
        }
    }
}
#endif
