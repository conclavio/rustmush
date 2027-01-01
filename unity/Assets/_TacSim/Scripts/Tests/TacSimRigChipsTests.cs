#if !UNITY_5_3_OR_NEWER
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The chips of the rigs: from two on, two in a row, each with its own trouble in words, and none pointed out.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private TacSimRigChips RigChips => (TacSimRigChips)NewGround.PartOf(TacSimGroundPlace.Chips);

        private void TheRigsAre(params (int Slot, string State)[] rigs)
        {
            TheColumnOf();
            Aboard("bay", "pad", $"[{string.Join(", ", rigs.Select(rig => $@"{{ ""slot"": {rig.Slot}, ""state"": ""{rig.State}"" }}"))}]");
        }

        /// <summary>The same frame with so many rigs, each beside the first one.</summary>
        private static JsonNode WithRigs(JsonNode frame, int count)
        {
            var rigs = frame["site"]["rigs"].AsArray();
            while (rigs.Count > 1) rigs.RemoveAt(1);
            for (int slot = 2; slot <= count; slot++)
            {
                var rig = rigs[0].Clone();
                (rig["slot"], rig["mark"], rig["cell"]) = (JsonNode.FromLong(slot), JsonNode.FromString($"OWP-TV-0{slot}"), JsonNode.Parse($"[{18 + slot}, 23]"));
                foreach (string key in new[] { "ask", "doing", "run", "plan", "core", "find" }) rig[key] = JsonNode.Null;
                rigs.Add(rig);
            }
            return frame;
        }

        [Test]
        public void OneRig_HasNoChip_AndThreeStandInTwoRows()
        {
            TheRigsAre((1, "out"), (2, "out"), (3, "out"), (4, "out"));
            foreach (var (count, high) in new[] { (1, 0f), (2, 68f), (3, 142f), (4, 142f) })
            {
                Maps2(WithRigs(TacSimGroundFrames.Site("rest"), count));
                Assert.AreEqual(high, RigChips.High(380f), $"{count} rigs");
                if (count > 1) Assert.AreEqual(count, RigChips.Words.Split('\n').Length);
            }
            Assert.AreEqual(new Vector2(193f, -74f), RigChips.ChipOf(4).Root.anchoredPosition);
            Assert.AreEqual(380f, RigChips.ChipOf(4).Root.anchoredPosition.x + RigChips.ChipOf(4).Root.sizeDelta.x);
        }

        [Test]
        public void EachChip_SaysWhatItsRigDoes_AndItsCharge()
        {
            TheRigsAre((1, "out"), (2, "out"), (3, "bay"), (4, "parked"));
            var frame = WithRigs(TacSimGroundFrames.Site("run"), 4);
            (frame.Rig(2)["hopper_kg"], frame.Rig(2)["charge_pct"]) = (JsonNode.FromLong(12_000), JsonNode.FromLong(22));
            (frame.Rig(3)["cell"], frame.Rig(3)["hopper_kg"]) = (JsonNode.Null, JsonNode.FromLong(5_000));
            frame.Rig(4)["charge_pct"] = JsonNode.Null;
            Maps2(frame);
            CollectionAssert.AreEqual(new[] { "Rig 1 | out, mining | 95% (picked)", "Rig 2 ! | full, waits | ! 22% low", "Rig 3 | in the bay, 5 of 12 t | 95%", "Rig 4 ! | parked | charge unknown" }, RigChips.Words.Split('\n'));
            bool Is(int slot, string name) => RigChips.ChipOf(slot).Root.GetComponentsInChildren<Transform>(true).Single(one => one.name == name).gameObject.activeSelf;
            Assert.AreEqual((true, false), (Is(4, "ChipNoCharge"), Is(4, TacSimRigChip.FillName)), "a dashed track and nothing in it, and no 100%");
            Assert.AreEqual((false, true), (Is(1, "ChipNoCharge"), Is(1, TacSimRigChip.FillName)));
            // The drill of the second one asks, and the player looks at the first.
            var asks = WithRigs(TacSimGroundFrames.Site("rest"), 2);
            asks.Rig(2)["ask"] = TacSimGroundFrames.Trial("ask").Rig()["ask"];
            Maps2(asks);
            StringAssert.StartsWith("Rig 2 ! | asks: hole N241 | ", RigChips.Words.Split('\n')[1]);
            Assert.IsFalse(NewGround.AsksNow);
        }

        [Test]
        public void APress_LooksAtThatRig_AndSendsNothing()
        {
            TheRigsAre((1, "out"), (2, "out"), (3, "away"));
            Maps2(WithRigs(TacSimGroundFrames.Site("rest"), 2));
            Asks();
            Assert.IsFalse(RigChips.ChipOf(1).CanPress, "it is the picked one");
            RigChips.ChipOf(2).Press();
            CollectionAssert.AreEqual(new[] { "drive 2 metals" }, Asks());
            CollectionAssert.IsEmpty(_sent);
            Frame();
            Assert.AreEqual(2, NewGround.Slot);
            Assert.IsTrue(RigChips.ChipOf(2).IsPicked && !RigChips.ChipOf(1).IsPicked && RigChips.ChipOf(1).CanPress);
        }

        /// <summary>A rig on another site is said, and cannot be looked at from here.</summary>
        [Test]
        public void ARigThatIsAway_CannotBePicked()
        {
            TheRigsAre((1, "out"), (2, "out"));
            var frame = WithRigs(TacSimGroundFrames.Site("rest"), 2);
            frame.Rig(2)["cell"] = JsonNode.Null;
            Maps2(frame);
            Status(2, "out", site: "urvara_port");
            Frame();
            StringAssert.StartsWith("Rig 2 | away | ", RigChips.Words.Split('\n')[1]);
            Assert.IsFalse(RigChips.ChipOf(2).CanPress);
        }
    }
}
#endif
