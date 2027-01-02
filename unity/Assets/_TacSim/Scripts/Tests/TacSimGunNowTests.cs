using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The one word that holds a gun back, and the slots of guns that were shot off.</summary>
    public sealed class TacSimGunNowTests
    {
        private const string Cannon = @"{ ""id"": ""cannon"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 22, ""rounds_max"": 24, ""range_band"": { ""index"": 1, ""of"": 2 }, ""bands_cm"": [150000, 300000], ""heat_per_shot"": 0, ""percent"": 95 }";
        private const string Laser = @"{ ""id"": ""laser"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 0, ""rounds_max"": null, ""range_band"": { ""index"": 1, ""of"": 1 }, ""bands_cm"": [27000], ""heat_per_shot"": 20, ""percent"": 80 }";
        private const string Coax = @"{ ""id"": ""machine_gun"", ""ready"": true, ""ready_in_ms"": 0, ""rounds"": 540, ""rounds_max"": 600, ""range_band"": { ""index"": 1, ""of"": 1 }, ""bands_cm"": [60000], ""heat_per_shot"": 0, ""percent"": 60 }";

        /// <summary>A Mk2 with these guns. The lock stands at 440 m in the recorded frame.</summary>
        internal static TacSimFightFrame Mk2(string guns = Cannon + "," + Laser + "," + Coax, string more = "") =>
            TacSimFightFrameTests.With($@"{{ ""unit_type"": ""tacsim.unit.biped_mk2"", ""heat"": {{ ""heat"": 10, ""max"": 60, ""overheated"": false }}, ""weapons"": [{guns}] {more} }}");

        private static TacSimGunNow Now(TacSimFightFrame frame, string id, double at = 0.0, TacSimFightClock clock = null)
        {
            if (clock == null) (clock = new TacSimFightClock()).Hear(frame, 0.0);
            return TacSimGunNow.Of(id, frame, clock, at);
        }

        private static string Change(string gun, string change)
        {
            var node = JsonNode.Parse(gun);
            foreach (var one in JsonNode.Parse(change).AsObject()) node[one.Key] = one.Value;
            return node.ToJson();
        }

        [Test]
        public void EachWordAlone()
        {
            Assert.AreEqual("ready", TacSimFightWords.Word(Now(Mk2(), "cannon")));
            Assert.AreEqual("lost", TacSimFightWords.Word(Now(Mk2(), "railgun")));
            Assert.AreEqual("empty", TacSimFightWords.Word(Now(Mk2(Change(Cannon, @"{ ""rounds"": 0 }")), "cannon")));
            Assert.AreEqual("out of reach", TacSimFightWords.Word(Now(Mk2(Change(Laser, @"{ ""range_band"": null }")), "laser")));
            Assert.AreEqual("too hot", TacSimFightWords.Word(Now(Mk2(more: @", ""heat"": { ""heat"": 52, ""max"": 60, ""overheated"": false }"), "laser")));
            Assert.AreEqual("5.1 s", TacSimFightWords.Word(Now(Mk2(Change(Cannon, @"{ ""ready"": false, ""ready_in_ms"": 5100 }")), "cannon")));
        }

        [Test]
        public void OfTwoThatHoldTheFirstIsSaid()
        {
            string bad = Change(Laser, @"{ ""rounds"": 0, ""rounds_max"": 40, ""range_band"": null, ""ready"": false, ""ready_in_ms"": 5100 }"), hot = @", ""heat"": { ""heat"": 52, ""max"": 60, ""overheated"": false }";
            Assert.AreEqual(TacSimGunWord.Lost, Now(Mk2(bad, hot + @", ""wreck"": true"), "laser").Word);
            Assert.AreEqual(TacSimGunWord.Empty, Now(Mk2(bad, hot), "laser").Word);
            bad = Change(bad, @"{ ""rounds"": 3 }");
            Assert.AreEqual(TacSimGunWord.OutOfReach, Now(Mk2(bad, hot), "laser").Word);
            bad = Change(bad, @"{ ""range_band"": { ""index"": 1, ""of"": 1 } }");
            Assert.AreEqual(TacSimGunWord.TooHot, Now(Mk2(bad, hot), "laser").Word);
            Assert.AreEqual(TacSimGunWord.Loads, Now(Mk2(bad), "laser").Word);
        }

        [Test]
        public void HeatHoldsOnlyAGunThatNeedsMoreThanIsLeft()
        {
            string At(int heat) => $@", ""heat"": {{ ""heat"": {heat}, ""max"": 60, ""overheated"": false }}";
            Assert.AreEqual(TacSimGunWord.Ready, Now(Mk2(more: At(40)), "laser").Word, "40 and 20 are 60, which the server takes");
            Assert.AreEqual(TacSimGunWord.TooHot, Now(Mk2(more: At(41)), "laser").Word);
            Assert.AreEqual(TacSimGunWord.Ready, Now(Mk2(more: At(60)), "cannon").Word, "a cannon brings no heat");
            Assert.AreEqual(TacSimGunWord.Ready, Now(Mk2(more: @", ""heat"": null"), "laser").Word);
        }

        [Test]
        public void WithoutALockNothingIsOutOfReach()
        {
            string far = Change(Laser, @"{ ""range_band"": null }");
            Assert.AreEqual(TacSimGunWord.Ready, Now(Mk2(far, @", ""lock"": null, ""lock_range_m"": null"), "laser").Word);
            Assert.AreEqual(TacSimGunWord.Ready, Now(Mk2(far, @", ""lock_range_m"": 200"), "laser").Word, "the lock is nearer than the end of its last band, so the feed has another reason");
        }

        [Test]
        public void AGunLoadsByTheClockAndNotByTheNextFrame()
        {
            var frame = Mk2(Change(Cannon, @"{ ""ready"": false, ""ready_in_ms"": 900 }"));
            var clock = new TacSimFightClock();
            clock.Hear(frame, 50.0);
            Assert.AreEqual(TacSimGunWord.Loads, Now(frame, "cannon", 50.8, clock).Word);
            Assert.AreEqual(TacSimGunWord.Ready, Now(frame, "cannon", 50.9, clock).Word);
            StringAssert.AreEqualIgnoringCase("0.1 s", TacSimFightWords.Word(Now(frame, "cannon", 50.85, clock)));
        }

        [Test]
        public void AGunThatWasShotOffKeepsItsSlotAndTheNextOneIsTheMainGun()
        {
            var guns = new TacSimGunNow.Memory();
            guns.Hear(Mk2());
            CollectionAssert.AreEqual(new[] { "cannon", "laser", "machine_gun" }, guns.Slots);
            Assert.IsTrue(Now(Mk2(), "cannon").IsMain);
            // The right arm is gone, and the cannon with it.
            var armless = Mk2(Laser + "," + Coax);
            guns.Hear(armless);
            CollectionAssert.AreEqual(new[] { "cannon", "laser", "machine_gun" }, guns.Slots);
            Assert.AreEqual(TacSimGunWord.Lost, Now(armless, "cannon").Word);
            Assert.IsFalse(Now(armless, "cannon").IsMain);
            Assert.IsTrue(Now(armless, "laser").IsMain);
            Assert.AreEqual(1, guns.Slots.Count(id => Now(armless, id).IsMain));
        }

        [Test]
        public void WithoutAnyGunAllAreLostAndAMachineThatNeverHadOneHasNoSlots()
        {
            var guns = new TacSimGunNow.Memory();
            guns.Hear(Mk2());
            var json = TacSimFightFrameTests.Json("cockpit_frame");
            json.RemoveKey("weapons");
            var bare = TacSimFightFrame.Read(json);
            guns.Hear(Mk2(more: @", ""weapons"": null"));
            Assert.AreEqual(3, guns.Slots.Count);
            Assert.IsTrue(guns.Slots.All(id => Now(bare, id).Word == TacSimGunWord.Lost));
            var never = new TacSimGunNow.Memory();
            never.Hear(bare);
            Assert.IsEmpty(never.Slots);
            guns.Forget();
            guns.Hear(bare);
            Assert.IsEmpty(guns.Slots, "after a reclaim of the seat nobody knows what was shot off before");
        }

        [Test]
        public void AnotherMatchHasItsOwnSlots()
        {
            var guns = new TacSimGunNow.Memory();
            guns.Hear(Mk2());
            guns.Hear(Mk2(Coax, @", ""match"": 9"));
            CollectionAssert.AreEqual(new[] { "machine_gun" }, guns.Slots);
        }
    }
}
