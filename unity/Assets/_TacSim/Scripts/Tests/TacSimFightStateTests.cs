using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>What stands in a fight: where it is, what holds the drive, the target, and the order of the alerts.</summary>
    public sealed class TacSimFightStateTests
    {
        private const string Calm = @"""power"": ""online"", ""weapons_free"": true, ""heat"": null, ""receiver"": null, ""sections"": [], ""rules"": []";

        internal static TacSimFightState Of(TacSimFightFrame frame, TacSimFightRoom room = TacSimFightRoom.Unknown, string refused = null, TacSimFightMapData ground = null)
        {
            var input = new TacSimFightState.Input { Frame = frame, Room = room, Refused = refused, Ground = ground };
            input.Clock.Hear(frame, 0.0);
            input.Guns.Hear(frame);
            return TacSimFightState.Of(input);
        }

        private static TacSimFightFrame Frame(params string[] changes)
        {
            var frame = TacSim.Core.JsonNode.Parse($"{{ {Calm} }}");
            foreach (string change in changes)
                foreach (var one in TacSim.Core.JsonNode.Parse($"{{ {change} }}").AsObject()) frame[one.Key] = one.Value;
            return TacSimFightFrameTests.With(frame.ToJson());
        }

        private const string Gun = @"{ ""id"": ""cannon"", ""ready"": true, ""rounds"": 24, ""rounds_max"": 24, ""range_band"": { ""index"": 1 }, ""bands_cm"": [150000], ""heat_per_shot"": 20 }";

        /// <summary>Each alert with the change of a calm frame that brings it, from the worst to the least, and what it says.</summary>
        private static readonly (TacSimFightAlertKind Kind, string Change, string Says, string Act)[] Each =
        {
            (TacSimFightAlertKind.Refused, null, "FIRE refused. The cannon is still cycling.", null),
            (TacSimFightAlertKind.Power, @"""power"": ""off""", "Power is off. A thermal sight finds a cold machine only from close by.", "fight:startup"),
            (TacSimFightAlertKind.Heat, @"""heat"": { ""heat"": 52, ""max"": 60, ""overheated"": false }", "Heat 52 of 60.", "fight:gate"),
            (TacSimFightAlertKind.Move, @"""blocked"": true", "The way is blocked.", null),
            (TacSimFightAlertKind.Jammed, @"""receiver"": { ""budget"": 4, ""budget_max"": 10, ""reach_percent"": 40 }", "Sight jammed, 40% of its reach left.", null),
            (TacSimFightAlertKind.HoldFire, @"""weapons_free"": false", "Holding fire.", "fight:gate"),
            (TacSimFightAlertKind.Target, @"""lock"": ""2222222222222222""", "RB is a friend.", "fight:next"),
            (TacSimFightAlertKind.Armor, @"""sections"": [{ ""id"": ""left_arm"", ""condition"": ""damaged"", ""facets"": [{ ""id"": ""front"", ""armor"": 50, ""armor_max"": 200 }] }, { ""id"": ""right_arm"", ""condition"": ""damaged"", ""facets"": [{ ""id"": ""front"", ""armor"": 5, ""armor_max"": 200 }] }]", "Left arm, right arm nearly gone.", null),
            (TacSimFightAlertKind.Empty, @"""weapons"": [{ ""id"": ""cannon"", ""ready"": false, ""rounds"": 0, ""rounds_max"": 24 }]", "The cannon is empty.", null),
            (TacSimFightAlertKind.Low, @"""weapons"": [{ ""id"": ""machine_gun"", ""ready"": true, ""rounds"": 60, ""rounds_max"": 600 }]", "Machine gun low: 60 of 600.", null),
        };

        private static IReadOnlyList<TacSimFightAlert> Alerts(params int[] which) =>
            Of(Frame(which.Select(i => Each[i].Change).Where(change => change != null).ToArray()), refused: which.Contains(0) ? Each[0].Says : null).Alerts;

        [Test]
        public void EachAlertStandsAlone()
        {
            Assert.IsEmpty(Alerts());
            for (int i = 0; i < Each.Length; i++)
            {
                var said = Alerts(i).Single();
                Assert.AreEqual((Each[i].Kind, Each[i].Says, Each[i].Act), (said.Kind, said.Text, said.Act));
            }
        }

        [Test]
        public void OfEachPairTheWorseOneIsFirst()
        {
            for (int a = 0; a < Each.Length; a++)
                for (int b = a + 1; b < Each.Length; b++)
                {
                    // Both are told by the same key of the frame.
                    if (Each[a].Kind == TacSimFightAlertKind.Empty && Each[b].Kind == TacSimFightAlertKind.Low) continue;
                    var said = Alerts(a, b);
                    CollectionAssert.AreEqual(new[] { Each[a].Kind, Each[b].Kind }, said.Select(one => one.Kind), $"{Each[a].Kind} and {Each[b].Kind}");
                }
            var both = Of(Frame(@"""weapons"": [{ ""id"": ""machine_gun"", ""rounds"": 60, ""rounds_max"": 600 }, { ""id"": ""cannon"", ""rounds"": 0, ""rounds_max"": 24 }]")).Alerts;
            CollectionAssert.AreEqual(new[] { TacSimFightAlertKind.Empty, TacSimFightAlertKind.Low }, both.Select(one => one.Kind));
        }

        [Test]
        public void HeatHasThreeWordsAndOneLine()
        {
            string Said(int heat, bool over, string more = null) => string.Join("|", Of(Frame($@"""heat"": {{ ""heat"": {heat}, ""max"": 60, ""overheated"": {(over ? "true" : "false")} }}", $@"""weapons"": [{Gun}]", more ?? @"""blocked"": false")).Alerts.Select(one => one.Text));
            Assert.AreEqual("", Said(40, false));
            Assert.AreEqual("Too hot for the cannon: 41 of 60.", Said(41, false));
            Assert.AreEqual("Overheated: 62 of 60.", Said(62, true));
            var held = Of(Frame(@"""heat"": { ""heat"": 58, ""max"": 60, ""overheated"": false }", @"""weapons_free"": false")).Alerts[0];
            Assert.IsNull(held.Act, "fire is held already, and a halt would cool nothing");
        }

        [Test]
        public void RulesThatWaitAreCounted()
        {
            string rules = string.Join(",", Enumerable.Range(1, 3).Select(i => $@"{{ ""slot"": {i}, ""text"": ""one"", ""rule"": {{ ""action"": ""{(i == 3 ? "lock" : "fire")}"", ""condition"": {{ ""weapon"": ""cannon"" }} }} }}"));
            Assert.AreEqual("Holding fire, 2 rules wait.", Of(Frame(@"""weapons_free"": false", $@"""rules"": [{rules}]")).Alerts.Single().Text);
        }

        [Test]
        public void AWreckHasNoAlertsButWhatTheServerRefused()
        {
            var frame = Frame(@"""wreck"": true", @"""power"": ""off""", @"""weapons_free"": false", @"""immobile"": true");
            Assert.IsEmpty(Of(frame).Alerts);
            Assert.AreEqual(1, Of(frame, refused: "No.").Alerts.Count);
            Assert.AreEqual(TacSimFightWords.OwnWreck, Of(frame).WhyNoDrive);
            Assert.IsTrue(Of(frame).Guns.All(gun => gun.Word == TacSimGunWord.Lost));
            Assert.AreEqual(TacSimFightTarget.NothingThere, Of(frame).Target);
        }

        [Test]
        public void WhereItIs()
        {
            const string ship = @"""ship_sim"": { ""hull_name"": ""Salt Moth"" }";
            Assert.AreEqual(TacSimFightWhere.Center, Of(Frame()).Where);
            Assert.AreEqual(TacSimFightWhere.Center, Of(Frame(), TacSimFightRoom.Simulator).Where);
            Assert.AreEqual(TacSimFightWhere.Bay, Of(Frame(ship), TacSimFightRoom.Simulator).Where);
            Assert.AreEqual(TacSimFightWhere.Field, Of(Frame(@"""campaign"": { ""site"": ""Ahuna Flank"", ""field"": 1 }")).Where);
            Assert.AreEqual(TacSimFightWhere.Field, Of(Frame(), TacSimFightRoom.Elsewhere).Where, "the room is no pod and no simulator bay");
        }

        [Test]
        public void WhatHoldsTheDrive()
        {
            Assert.IsNull(Of(Frame()).WhyNoDrive);
            Assert.AreEqual("Power is off.", Of(Frame(@"""power"": ""off""")).WhyNoDrive);
            Assert.AreEqual("Power is coming up.", Of(Frame(@"""power"": ""starting""")).WhyNoDrive);
            Assert.AreEqual("The machine cannot move.", Of(Frame(@"""immobile"": true")).WhyNoDrive);
            Assert.IsNull(Of(Frame(@"""immobile"": true")).WhyNoPower, "its guns are as they are");
        }

        [Test]
        public void EachTargetHasItsKind()
        {
            TacSimFightTarget Target(string locked, params string[] rows) => Of(TacSimContactsTests.Frame(locked, rows)).Target;
            string ba = TacSimContactsTests.Row("BA", "hostile", 100);
            Assert.AreEqual(TacSimFightTarget.Hostile, Of(TacSimFightFrameTests.Frame("cockpit_frame")).Target);
            Assert.AreEqual(TacSimFightTarget.HostileUnread, Target("BA", ba));
            Assert.AreEqual(TacSimFightTarget.NoLock, Target(null, ba));
            Assert.AreEqual(TacSimFightTarget.NothingThere, Target(null, TacSimContactsTests.Row("RB", "own", 20)));
            Assert.AreEqual(TacSimFightTarget.NothingThere, Target(null));
            Assert.AreEqual(TacSimFightTarget.Friend, Target("RB", TacSimContactsTests.Row("RB", "friend", 20)));
            Assert.AreEqual(TacSimFightTarget.Neutral, Target("N1", TacSimContactsTests.Row("N1", "neutral", 20)));
            Assert.AreEqual(TacSimFightTarget.NotToldApart, Target("X4", TacSimContactsTests.Row("X4", "unknown", 20)));
            Assert.AreEqual(TacSimFightTarget.Wreck, Target("BA", TacSimContactsTests.Row("BA", "hostile", 20, @", ""reads_dead"": true")));
        }

        [Test]
        public void TheGroundIsThatOfThisMatch()
        {
            Assert.IsTrue(Of(Frame(), ground: TacSimFightMapDataTests.Yard).HasGround);
            Assert.IsFalse(Of(Frame(), ground: TacSimFightMapDataTests.Window(0, 0, match: 8)).HasGround);
            Assert.IsFalse(Of(Frame()).HasGround);
            Assert.IsFalse(Of(null).IsThere);
        }

        // ---- Words -------------------------------------------------------------------------------------------

        [Test]
        public void TheStripSaysTheOrderAndNotTheSpeed()
        {
            var ground = TacSimFightMapDataTests.Ground;
            Assert.AreEqual("set 32 kph", TacSimFightWords.Drives(Frame(), ground, 32));
            Assert.AreEqual("back 5 kph", TacSimFightWords.Drives(Frame(), ground, -5));
            Assert.AreEqual("at 43 kph", TacSimFightWords.Drives(Frame(), ground, null), "nobody here has ordered anything");
            Assert.AreEqual("drives to The Crossroads (B)", TacSimFightWords.Drives(Frame(@"""motor"": { ""goal"": [129, 97], ""outcome"": null }"), ground, 32));
            Assert.AreEqual("drives to (120, 88)", TacSimFightWords.Drives(Frame(@"""motor"": { ""goal"": [120, 88], ""outcome"": null }"), ground, 32));
        }

        [Test]
        public void AnOrderIsReadByItsWordsAndAnyOtherStandsWhole()
        {
            var ground = TacSimFightMapDataTests.Ground;
            Assert.AreEqual(("advance to The Ford (A)", (64, 97)), TacSimFightWords.OrderOf("ADVANCE 64,97", ground));
            Assert.AreEqual(("advance to (120, 88)", (120, 88)), TacSimFightWords.OrderOf("ADVANCE 120,88", ground));
            Assert.AreEqual(("hold", ((int, int)?)null), TacSimFightWords.OrderOf("HOLD", ground));
            Assert.AreEqual("support RB", TacSimFightWords.OrderOf("SUPPORT RB", ground).Words);
            Assert.AreEqual("screen 90 degrees", TacSimFightWords.OrderOf("SCREEN 90 degrees", ground).Words);
            Assert.AreEqual("dig in now", TacSimFightWords.OrderOf("DIG IN NOW", ground).Words);
        }

        [Test]
        public void NamesAndFigures()
        {
            Assert.AreEqual("Mk2 biped", TacSimFightWords.Machine("tacsim.unit.biped_mk2"));
            Assert.AreEqual("New thing", TacSimFightWords.Machine("tacsim.unit.new_thing"));
            Assert.AreEqual(("Machine gun", "Cannon", "Plasma lance"), (TacSimFightWords.Gun("machine_gun"), TacSimFightWords.Gun("cannon"), TacSimFightWords.Gun("plasma_lance")));
            Assert.AreEqual(("10:54", "0:09", "1:02:30"), (TacSimFightWords.Clock(654), TacSimFightWords.Clock(9), TacSimFightWords.Clock(3_750)));
            Assert.AreEqual(("seen just now", "seen 2 s ago", "seen 3 s ago"), (TacSimFightWords.Seen(1_999), TacSimFightWords.Seen(2_000), TacSimFightWords.Seen(60_000)));
            Assert.AreEqual(("needs 3 free slots, 1 is free", "needs 1 free slot, 0 are free"), (TacSimFightWords.NeedsSlots(3, 1), TacSimFightWords.NeedsSlots(1, 0)));
            Assert.AreEqual(("red team", "party D"), (TacSimFightWords.SideOf(Frame()), TacSimFightWords.SideOf(Frame(@"""party"": ""D""", @"""campaign"": { ""site"": ""Ahuna Flank"" }"))));
            Assert.AreEqual("next switch in 7 s", TacSimFightWords.NextSwitch(6_100));
        }

        [Test]
        public void WhyAGunDoesNotFireNow()
        {
            var clock = new TacSimFightClock();
            string Why(TacSimFightFrame frame, string id)
            {
                clock.Forget();
                clock.Hear(frame, 0.0);
                return TacSimFightWords.WhyNot(TacSimGunNow.Of(id, frame, clock, 0.0), frame);
            }
            Assert.AreEqual("Cannon ready in 5.1 s", Why(TacSimGunNowTests.Mk2(Gun.Replace(@"""ready"": true", @"""ready"": false, ""ready_in_ms"": 5100")), "cannon"));
            Assert.AreEqual("The cannon is empty.", Why(TacSimGunNowTests.Mk2(Gun.Replace(@"""rounds"": 24", @"""rounds"": 0")), "cannon"));
            Assert.AreEqual("BA is out of the cannon's reach.", Why(TacSimGunNowTests.Mk2(Gun.Replace(@"{ ""index"": 1 }", "null").Replace("150000", "27000")), "cannon"));
            Assert.AreEqual("Too hot for the cannon: 52 of 60.", Why(TacSimGunNowTests.Mk2(Gun, @", ""heat"": { ""heat"": 52, ""max"": 60 }"), "cannon"));
            Assert.IsNull(Why(TacSimGunNowTests.Mk2(Gun), "cannon"));
        }
    }
}
