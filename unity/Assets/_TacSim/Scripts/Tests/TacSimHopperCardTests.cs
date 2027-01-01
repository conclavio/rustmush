#if !UNITY_5_3_OR_NEWER
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The hopper: each kind in it with its amount and its worth as the server says them, and nothing that nobody said.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private TacSimHopperCard HopperCard => (TacSimHopperCard)NewGround.PartOf(TacSimGroundPlace.Hopper);
        private bool IsHopperThere => _coord.Hud.GetComponentsInChildren<Transform>(true).Single(one => one.name == TacSimHopperCard.Name).gameObject.activeSelf;

        [Test]
        public void TheHopper_HasEachKind_ByWorth()
        {
            TheColumnOf(TacSimGroundFrames.Trial("ask"), 9_984);
            CollectionAssert.AreEqual(new[]
            {
                "Hopper 5 of 12 t | by worth · 855 cr", "sealed crate | find | 1 | 500 cr", "metal ore | 3 t | 210 cr", "penny copper | 6 cases | 102 cr", "star iron | 10 | 40 cr", "rust cake | 3 cases | 3 cr",
            }.Select(line => line.Replace("star iron | 10 |", "star iron | 10 cases |")), HopperCard.Words.Split('\n'));
            Assert.AreEqual(TacSimHopperCard.Head + 4f + 5f * TacSimHopperCard.RowHigh + 6f, HopperCard.High(380f));
        }

        /// <summary>A find that is no prize, and a prize that is no find. More than five kinds scroll, and the card is no higher.</summary>
        [Test]
        public void FindAndPrize_AreWords_AndMoreThanFiveScroll()
        {
            TheColumnOf(TacSimGroundFrames.Trial("ask"), 9_984);
            float five = HopperCard.High(380f);
            var frame = TacSimGroundFrames.Trial("ask");
            frame.Rig()["contents"].AsArray().Add(JsonNode.Parse(@"{ ""good"": ""a_good_of_tomorrow"", ""label"": ""glow moss"", ""unit"": ""flask"", ""qty"": 2, ""worth_cr"": 300, ""prize"": true, ""is_find"": false }"));
            frame.Rig()["contents"].AsArray().Add(JsonNode.Parse(@"{ ""good"": ""dust"", ""label"": ""dust"", ""unit"": ""t"", ""qty"": 1, ""prize"": false, ""is_find"": false }"));
            Maps2(frame);
            var lines = HopperCard.Words.Split('\n');
            Assert.AreEqual(8, lines.Length);
            Assert.AreEqual("2 flasks glow moss | prize | 300 cr", lines[2], "a good that this build does not know stands as it came, in the order of its worth");
            Assert.AreEqual("1 t dust", lines[7], "without a worth it has none, and not 0");
            Assert.AreEqual(five, HopperCard.High(380f));
            Assert.AreEqual(TacSimHopperCard.Head + 4f + TacSimHopperCard.RowHigh + 6f, HopperCard.Least(380f));
        }

        [Test]
        public void APlainLoad_HasOneRowAndNoWorth_AndAnEmptyHopperNoCard()
        {
            TheColumnOf();
            Assert.IsFalse(IsHopperThere, "empty");
            Maps2(TacSimGroundFrames.Site("ended"));
            Assert.IsTrue(IsHopperThere);
            CollectionAssert.AreEqual(new[] { "Hopper 7 of 12 t", "ore | 7 t" }, HopperCard.Words.Split('\n'));
            Maps2(RigWith(TacSimGroundFrames.Site("ended"), "hopper_kg", "400"));
            CollectionAssert.AreEqual(new[] { "Hopper 0.4 of 12 t", "ore | 0.4 t" }, HopperCard.Words.Split('\n'));
            Maps2(RigWith(TacSimGroundFrames.Site("ended"), "hopper_kg", "null"));
            Assert.IsFalse(IsHopperThere, "nobody told of a load, and nobody of an empty one: the card of the rig says unknown");
            // What is in it is told, and how much in all is not.
            Maps2(RigWith(RigWith(TacSimGroundFrames.Trial("ask"), "hopper_kg", "null"), "hopper_worth_cr", "null"));
            StringAssert.StartsWith("Hopper unknown | by worth\n", HopperCard.Words);
            Assert.IsFalse(_coord.Hud.GetComponentsInChildren<Transform>(true).Single(one => one.name == TacSimHopperCard.BarName).gameObject.activeSelf);
        }

        /// <summary>The form of a plan takes the place of readings and hopper, and the quest line and the chips stay.</summary>
        [Test]
        public void TheFormOfAPlan_TakesTheReadingsAndTheHopperAway()
        {
            TheColumnOf(TacSimGroundFrames.Site("ended"));
            HasQuest(Mines(0), "metals");
            NewGround.Plans = true;
            Frame();
            bool Is(string name) => _coord.Hud.GetComponentsInChildren<Transform>(true).Single(one => one.name == name).gameObject.activeSelf;
            Assert.AreEqual((true, true, false, false), (Is(TacSimQuestLine.Name), Is(TacSimRigChips.Name), Is(TacSimReadingsView.Name), Is(TacSimHopperCard.Name)));
        }
    }
}
#endif
