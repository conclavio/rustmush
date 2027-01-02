#if !UNITY_5_3_OR_NEWER
using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>A player in a fight, with the real foot of its screen and a box in each place that has no part yet.</summary>
    public abstract class TacSimFightFootSeat
    {
        private GameObject _root;
        internal TacSimGameCoordinator Game { get; private set; }
        internal readonly List<string> Sent = new List<string>();
        internal TacSimHudController Hud => Game.Hud;
        internal TacSimFight Fight => Hud.Fight;
        internal TacSimFightSlotsView Slots => (TacSimFightSlotsView)Fight.PartOf(TacSimFightPlace.Slots);
        internal TacSimDriveStrip Strip => (TacSimDriveStrip)Fight.PartOf(TacSimFightPlace.Drive);
        internal TacSimAlertLine Line => (TacSimAlertLine)Fight.PartOf(TacSimFightPlace.Alert);

        [SetUp]
        public void SetUp()
        {
            Time.unscaledTime = 100f;
            _root = new GameObject("Fight");
            Game = _root.AddComponent<TacSimGameCoordinator>();
            Game.EnsureSubsystems();
            Hud.ShowLoginOverlay(false);
            Game.ArenaStage.OnLiveCockpitVerbRequested += line =>
            {
                Sent.Add(line);
                // As the socket says it.
                Fight.HearSent(line);
            };
            Hud.HudSizeForTests = new Vector2(1600f, 900f);
            Sent.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            Input.Held.Clear();
            UnityEngine.Object.DestroyImmediate(_root);
            Time.unscaledTime = 0f;
        }

        internal void Tick(float seconds = 0.02f)
        {
            Time.unscaledTime += seconds;
            ScreenStage.AMoment();
            Hud.LayOutChat();
            Hud.FollowHelm();
            Hud.FollowGround();
            Hud.FollowFight();
        }

        internal void Push(JsonNode frame)
        {
            Game.ArenaStage.ApplyLiveCockpitFrame(frame);
            Tick();
        }

        internal void Sit(JsonNode frame, bool hasMap = true, bool rests = false)
        {
            FightStandIn.Fill(Hud);
            Fight.Room = TacSimFightRoom.Simulator;
            Game.ArenaStage.ApplyLiveCockpitFrame(frame);
            if (hasMap) Game.ArenaStage.ApplyLiveArenaMap(Ground(frame));
            Hud.Stage = TacSimActiveStage.SimulatorArena;
            Tick();
            if (!rests) Tick(1.1f);
            Sent.Clear();
        }

        internal static JsonNode Ground(JsonNode of)
        {
            var ground = FightFrames.Ground;
            ground["match"] = of["match"];
            return ground;
        }

        /// <summary>A Mk2 that nothing is wrong with, and with a hostile lock.</summary>
        internal static JsonNode Calm(string change = "{}", int heat = 20, bool hasCannon = true, int cannonMs = 0) =>
            FightFrames.Mk2(heat, hasCannon, cannonMs).With(@"{ ""sections"": [], ""rules"": [], ""leads"": true }").With(change);

        internal static JsonNode Lock(string relation)
        {
            var frame = Calm();
            frame["contacts"][0]["relation"] = JsonNode.FromString(relation);
            return frame;
        }

        internal string[] SlotWords => Slots.Words.Split('\n');
        internal void Click(string id)
        {
            Slots.Bar.ButtonOf(id).Button.onClick.Invoke();
            Tick();
        }
    }

    public sealed class TacSimFightSlotsTests : TacSimFightFootSeat
    {
        private static string Under(string gun, JsonNode frame, bool power = true) => UnderOf(gun, TacSimFightFrame.Read(frame), power);

        private static string UnderOf(string gun, TacSimFightFrame frame, bool power = true)
        {
            var clock = new TacSimFightClock();
            clock.Hear(frame, 0.0);
            return TacSimFightSlots.UnderGun(TacSimGunNow.Of(gun, frame, clock, 0.0), power);
        }

        [Test]
        public void EachGunHasItsRoundsAndOneWord()
        {
            Assert.AreEqual(("22 · Space", "540 · ready"), (Under("cannon", Calm()), Under("machine_gun", Calm())));
            Assert.AreEqual("22 · 5.1 s", Under("cannon", Calm(cannonMs: 5_100)));
            Assert.AreEqual("too hot", Under("laser", Calm(heat: 52)));
            Assert.AreEqual("lost", Under("cannon", Calm(hasCannon: false)));
            var empty = Calm();
            foreach (var gun in empty["weapons"].AsArray()) gun["rounds"] = JsonNode.FromLong(0);
            Assert.AreEqual(("empty · Space", "empty"), (Under("cannon", empty), Under("laser", empty)));
            var far = Calm(@"{ ""lock_range_m"": 3200 }");
            foreach (var gun in far["weapons"].AsArray()) gun["range_band"] = JsonNode.Null;
            Assert.AreEqual(("out of reach", "540 · out of reach"), (Under("cannon", far), Under("machine_gun", far)), "the short slot has no room for both");
        }

        [Test]
        public void WithoutTheCannonSpaceStandsAtTheNextGun()
        {
            Assert.AreEqual("500 · Space", Under("laser", Calm(hasCannon: false)));
            Assert.AreEqual("too hot · Space", Under("laser", Calm(heat: 52, hasCannon: false)));
        }

        /// <summary>A gun is not ready in a cold machine, and how long it still loads is told all the same.</summary>
        [Test]
        public void WithoutPowerNoGunIsReady()
        {
            Assert.AreEqual(("22 of 24", "540 of 600"), (Under("cannon", Calm(), power: false), Under("machine_gun", Calm(), power: false)));
            Assert.AreEqual("22 · 5.1 s", Under("cannon", Calm(cannonMs: 5_100), power: false));
            Sit(Calm(@"{ ""power"": ""off"" }"));
            StringAssert.DoesNotContain("ready", Slots.Words);
            StringAssert.DoesNotContain("Space", Slots.Words);
        }

        [Test]
        public void TheSecondsRunWithoutAFrameAndThenTheGunIsReady()
        {
            Sit(Calm(cannonMs: 5_100), rests: true);
            StringAssert.Contains("5.1 s", SlotWords[0]);
            StringAssert.EndsWith("(off)", SlotWords[0]);
            Tick(2f);
            StringAssert.Contains("3.1 s", SlotWords[0]);
            Tick(3.2f);
            Assert.AreEqual("1 Cannon | 22 · Space", SlotWords[0]);
        }

        [Test]
        public void EightSlotsStandInTheirOrderAndExitHasNoKey()
        {
            Sit(Calm());
            CollectionAssert.AreEqual(new[] { "1 Cannon", "2 Laser", "3 Machine gun", "N Scan", "F Hold fire", "V Camera", "Q Optics", " Exit" }, SlotWords.Select(one => one.Split(new[] { " | " }, StringSplitOptions.None)[0]));
            Assert.AreEqual(TacSimSlotBar.Width, Slots.Bar.Root.sizeDelta.x);
            Assert.AreEqual(720f - 7f * TacSimSlotBar.TightGap, TacSimFightSlots.Shares.Sum(), "to the pixel");
            Assert.GreaterOrEqual(Slots.Bar.ButtonOf(TacSimFight.ExitId).Root.sizeDelta.x, 62f);
        }

        /// <summary>A machine with two guns has two slots, and the others move up. One without any has none.</summary>
        [Test]
        public void AMachineHasAsManySlotsForGunsAsGuns()
        {
            Sit(FightFrames.Tank);
            CollectionAssert.AreEqual(new[] { "1 Cannon", "2 Machine gun", "N Scan" }, SlotWords.Take(3).Select(one => one.Split(new[] { " | " }, StringSplitOptions.None)[0]));
            Assert.AreEqual(7, SlotWords.Length);
            Assert.IsFalse(Hud.TriggerContextActionSlot(2), "3 is no gun here, and no other act");
            var bare = Calm(@"{ ""match"": 9 }");
            bare.RemoveKey("weapons");
            Push(bare);
            StringAssert.StartsWith("N Scan", Slots.Words);
            StringAssert.Contains("F Hold fire | no guns (off)", Slots.Words);
        }

        [Test]
        public void ALostGunKeepsItsSlotAndItsKey()
        {
            Sit(Calm());
            Push(Calm(hasCannon: false));
            Assert.AreEqual("1 Cannon | lost (off)", SlotWords[0]);
            Assert.AreEqual("2 Laser | 500 · Space", SlotWords[1]);
            Assert.IsTrue(Hud.TriggerContextActionSlot(1));
            CollectionAssert.AreEqual(new[] { "fire laser" }, Sent, "2 is still the laser");
        }

        [Test]
        public void AWreckHasTheCameraTheOpticsAndTheWayOut()
        {
            Sit(Calm());
            Push(Calm(@"{ ""wreck"": true }"));
            CollectionAssert.AreEqual(new[] { "V Camera", "Q Optics", " Exit" }, SlotWords.Where(one => !one.EndsWith("(off)")).Select(one => one.Split(new[] { " | " }, StringSplitOptions.None)[0]));
            Assert.AreEqual(3, SlotWords.Count(one => one.Contains("| lost")));
            for (int i = 0; i < 10; i++) Assert.IsFalse(Hud.TriggerContextActionSlot(i));
            CollectionAssert.IsEmpty(Sent);
        }

        [Test]
        public void ASlotIsTheKey()
        {
            Sit(Calm());
            Click("fight:gun:laser");
            Click(TacSimFight.ScanId);
            Click(TacSimFight.GateId);
            CollectionAssert.AreEqual(new[] { "fire laser", "scan BA", "fire hold" }, Sent);
        }

        [Test]
        public void TheSwitchSaysWhatTheRulesDoNow()
        {
            string Under(bool free, int rules) => TacSimFightSlots.UnderGate(TacSimFightFrame.Read(Calm($@"{{ ""weapons_free"": {(free ? "true" : "false")}, ""rules"": [{string.Join(",", Enumerable.Range(1, rules).Select(i => $@"{{ ""slot"": {i}, ""text"": ""x"", ""rule"": {{ ""action"": ""fire"", ""condition"": {{ ""weapon"": ""cannon"" }} }} }}"))}] }}")));
            Assert.AreEqual(("fire is free", "fire is held"), (Under(true, 0), Under(false, 0)));
            Assert.AreEqual(("1 rule fires", "2 rules fire"), (Under(true, 1), Under(true, 2)));
            Assert.AreEqual(("1 rule waits", "2 rules wait"), (Under(false, 1), Under(false, 2)));
        }

        [Test]
        public void CameraAndOpticsSayWhatIsOn()
        {
            Sit(Calm());
            Game.CameraRig.SetMode(TacSim.Character.CameraRigMode.GroundVehicleChase);
            Tick();
            Tick();
            StringAssert.Contains("V Camera | chase", Slots.Words);
            Click(TacSimFight.CameraId);
            Tick();
            StringAssert.Contains("V Camera | cupola", Slots.Words);
            Click(TacSimFight.CameraId);
            Tick();
            StringAssert.Contains("V Camera | overhead", Slots.Words);
            Assert.AreEqual(("1x", "2.5x", "4x"), (TacSimFightSlots.Zoom(1f), TacSimFightSlots.Zoom(2.5f), TacSimFightSlots.Zoom(4f)));
            CollectionAssert.IsEmpty(Sent);
        }

        [Test]
        public void AGunThatFiredHasABrightLine()
        {
            Sit(Calm());
            var after = Calm(cannonMs: 15_000);
            after["weapons"][0]["rounds"] = JsonNode.FromLong(21);
            Push(after);
            Assert.IsTrue(Slots.Bar.ButtonOf("fight:gun:cannon").IsBright);
            Assert.IsFalse(Slots.Bar.ButtonOf("fight:gun:laser").IsBright);
            Tick(0.3f);
            Assert.IsFalse(Slots.Bar.ButtonOf("fight:gun:cannon").IsBright);
        }

        /// <summary>The full load and the reason have no room in a slot. They stand under the pointer, over the line of alerts.</summary>
        [Test]
        public void UnderThePointerStandsTheLoadAndWhyItIsOff()
        {
            Sit(Calm(cannonMs: 60_000));
            Assert.IsNull(Fight.Hint);
            Slots.Bar.PointForTests("fight:gun:cannon");
            Tick();
            StringAssert.StartsWith("(Cannon: 22 of 24 rounds. Cannon ready in ", Line.Words);
            StringAssert.Contains("Space fires it too.", Line.Words);
            string before = Line.Words;
            Tick(2f);
            Assert.AreNotEqual(before, Line.Words, "it counts on while the pointer rests there");
            Push(Calm(@"{ ""lock"": null }"));
            Slots.Bar.PointForTests(TacSimFight.ScanId);
            Tick();
            Assert.AreEqual("(No target.)", Line.Words);
            Slots.Bar.PointForTests(null);
            Tick();
            Assert.AreEqual(string.Empty, Line.Words);
        }

        [Test]
        public void NothingOnTheFootIsAPickOrAPerson()
        {
            foreach (var frame in new[] { Calm(), Calm(hasCannon: false, heat: 52), Lock("neutral"), FightFrames.Tank, FightFrames.Hold, FightFrames.Detachment, FightFrames.Field })
            {
                Sit(frame);
                Fight.MoreIsOpen = true;
                Tick();
                string words = $" {string.Join(" ", Slots.Words, Strip.Words, Line.Words)} ".ToLowerInvariant();
                foreach (string no in new[] { " best", "weapon", " she ", " he ", " her ", " his ", "odds", "%" }) StringAssert.DoesNotContain(no, words);
                foreach (var part in new[] { Hud.Fight.Into(TacSimFightPlace.Slots), Hud.Fight.Into(TacSimFightPlace.Alert) })
                    Assert.IsFalse(part.GetComponentsInChildren<UnityEngine.UI.Graphic>(true).Any(one => one.color.Equals(TacSimPalette.Amber)));
                Fight.MoreIsOpen = false;
            }
        }
    }

    public sealed class TacSimDriveStripTests : TacSimFightFootSeat
    {
        private string Order => Strip.Words.Split(new[] { " | " }, StringSplitOptions.None)[2];

        [Test]
        public void TheStripSaysWhatWasOrderedAndNotHowFastItGoes()
        {
            Sit(Calm(@"{ ""speed_kph"": 12 }"));
            Assert.AreEqual("at 12 kph", Order, "nobody here has ordered anything");
            Fight.HearSent("SPEED 32 QUIET");
            Tick();
            Assert.AreEqual("set 32 kph", Order);
            Fight.HearSent("SPEED -5 QUIET");
            Tick();
            Assert.AreEqual("back 5 kph", Order);
            Strip.Stop.Button.onClick.Invoke();
            Tick();
            Assert.AreEqual("stop", Order);
            CollectionAssert.AreEqual(new[] { "speed 0" }, Sent);
        }

        [Test]
        public void ThePlaceThatItDrivesToIsLit()
        {
            Sit(Calm(@"{ ""motor"": { ""goal"": [129, 97], ""outcome"": null } }"));
            StringAssert.Contains("B (drives there)", Strip.Words);
            StringAssert.Contains(" to ", $" {Order}");
            CollectionAssert.AreEqual(new[] { "drives to The Crossroads (B)", "drives to B", "to B" }, TacSimFightWords.DrivesIn(Fight.Frame, Fight.Ground, null), "the longest that fits stands there");
            Push(Calm(@"{ ""motor"": { ""goal"": [129, 97], ""outcome"": ""arrived"" } }"));
            StringAssert.DoesNotContain("drives there", Strip.Words);
        }

        [Test]
        public void APillDrivesThereAndNoLetterKeyDoes()
        {
            Sit(Calm());
            StringAssert.Contains("drive to A B C E F", Strip.Words, "the ground skips D, and so does the strip");
            Strip.PillOf("E").Press();
            CollectionAssert.AreEqual(new[] { "drive E" }, Sent);
            Assert.IsNull(Strip.PillOf("E").Root.Find("Cap"), "it looks like no key");
        }

        [Test]
        public void WithoutAMapThereIsNoPlace()
        {
            Sit(Calm(), hasMap: false);
            StringAssert.DoesNotContain("drive to", Strip.Words);
            StringAssert.Contains("X Stop", Strip.Words);
        }

        /// <summary>The caps are dim whenever the keys do nothing: no power, a machine that stands for good, no connection, and a window that has the keys.</summary>
        [Test]
        public void TheKeysAreDimWhileTheyDoNothing()
        {
            Sit(Calm());
            Assert.IsFalse(Strip.KeysAreDim);
            foreach (string why in new[] { @"{ ""power"": ""off"" }", @"{ ""power"": ""starting"" }", @"{ ""immobile"": true }", @"{ ""wreck"": true }" })
            {
                Push(Calm(why));
                Assert.IsTrue(Strip.KeysAreDim, why);
                StringAssert.Contains("X Stop (off)", Strip.Words);
                StringAssert.Contains("A (off)", Strip.Words);
            }
            Push(Calm());
            Game.ArenaStage.KeyboardSuspended = true;
            Tick();
            Tick();
            Assert.IsTrue(Strip.KeysAreDim);
            Assert.IsTrue(Fight.Fire.IsKeyOff && Fight.Fire.IsOn, "the buttons still work");
            StringAssert.DoesNotContain("(off)", Strip.Words);
        }

        [Test]
        public void WAndSSetTheSpeedAndNoNumberDoes()
        {
            Sit(Calm(@"{ ""speed_kph"": 0, ""max_speed_kph"": 36, ""reverse_kph"": 14 }"));
            var step = typeof(TacSim.Arena.OocArenaController).GetMethod("StepLiveClientInterpolationAndHelm", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            void Hold(KeyCode key)
            {
                Sent.Clear();
                Input.Held.Add(key);
                for (int i = 0; i < 4; i++)
                {
                    Time.unscaledTime += 0.3f;
                    step.Invoke(Game.ArenaStage, new object[] { 0.3f });
                }
                Input.Held.Clear();
            }
            Hold(KeyCode.W);
            Assert.IsNotEmpty(Sent);
            Assert.IsTrue(Sent.All(line => line.StartsWith("SPEED ") && line.EndsWith(" QUIET")), string.Join("|", Sent));
            for (int n = 1; n <= 9; n++)
            {
                Hold(KeyCode.Alpha0 + n);
                CollectionAssert.IsEmpty(Sent, $"{n}");
            }
        }

        // ---- More --------------------------------------------------------------------------------------------

        private string[] MoreWords()
        {
            Fight.MoreIsOpen = true;
            Tick();
            return Strip.More.Words.Split('\n');
        }

        [Test]
        public void MoreHasTheSteeringThenWhatEndsTheMatch()
        {
            Sit(Calm(@"{ ""ecm"": ""off"" }"));
            Strip.PressMore();
            Tick();
            CollectionAssert.AreEqual(new[] { "M Jammer on", "Drive to the target", "Face", "Flank left | 45° left of it", "Flank right | 45° right of it", "Break off", "Angle the armor | 60° off it", "Stop and hold", "Concede", "Abort the match" }, MoreWords());
            Strip.More.Press("fight:move:FlankLeft");
            Tick();
            Assert.AreEqual(1, Sent.Count);
            StringAssert.StartsWith("HEADING ", Sent[0]);
            Assert.IsFalse(Fight.MoreIsOpen || Strip.More.IsOpen, "it went out, and the list closes");
            Strip.PressMore();
            Strip.PressMore();
            Tick();
            Assert.IsFalse(Strip.More.IsOpen, "its button closes it too");
        }

        /// <summary>It opens in every state. What the server asks no power for is on in all of them.</summary>
        [TestCase(@"{ ""power"": ""off"" }", "Power is off.", false)]
        [TestCase(@"{ ""power"": ""starting"" }", "Power is coming up.", false)]
        [TestCase(@"{ ""immobile"": true }", "The machine cannot move.", true)]
        public void MoreOpensInAColdMachineAndInOneThatCannotMove(string change, string why, bool canStop)
        {
            Sit(Calm(@"{ ""ecm"": ""on"" }").With(change));
            var rows = MoreWords();
            Assert.AreEqual(why, rows[0], "once, over the rows");
            Assert.AreEqual(1, rows.Count(row => row.Contains(why)));
            foreach (string on in new[] { "M Jammer off", "Concede", "Abort the match" }) CollectionAssert.Contains(rows, on);
            foreach (string off in new[] { "Drive to the target (off)", "Face (off)", "Break off (off)" }) CollectionAssert.Contains(rows, off);
            CollectionAssert.Contains(rows, canStop ? "Stop and hold" : "Stop and hold (off)");
            Strip.More.Press(TacSimFight.ConcedeId);
            Tick();
            Assert.IsTrue(Fight.Acts.IsArmed(Fight.Concede));
            CollectionAssert.IsEmpty(Sent);
        }

        [Test]
        public void WithoutATargetAndForAFriendMoreSaysWhy()
        {
            Sit(Calm(@"{ ""lock"": null }"));
            var rows = MoreWords();
            Assert.AreEqual("needs a target", rows[0]);
            Assert.AreEqual(6, rows.Count(row => row.EndsWith("(off)")));
            CollectionAssert.Contains(rows, "Stop and hold");
            Fight.MoreIsOpen = false;
            Push(Calm(@"{ ""lock"": ""2222222222222222"" }"));
            rows = MoreWords();
            Assert.AreEqual("RB is a friend.", rows[0]);
            CollectionAssert.AreEqual(new[] { "Flank left | 45° left of it (off)", "Flank right | 45° right of it (off)", "Break off (off)" }, rows.Where(row => row.EndsWith("(off)")));
        }

        /// <summary>The list does not close with the first press, and no row of it moves for that: the sentence stands on the line beside it.</summary>
        [Test]
        public void GivingUpTakesTwoPressesInTheSamePlace()
        {
            Sit(Calm());
            MoreWords();
            Rect Place() => new Rect(Strip.More.Root.offsetMin, Strip.More.Root.sizeDelta);
            var before = Place();
            Strip.More.Press(TacSimFight.ConcedeId);
            Tick();
            Assert.IsTrue(Strip.More.IsOpen);
            Assert.AreEqual(before, Place());
            StringAssert.Contains("Confirm concede", Strip.More.Words);
            Assert.AreEqual("! Press again to send: red gives up the match, and the other side wins.", Line.Words);
            var (foot, alert) = (Fight.PlaceOf(TacSimFight.FootBox), Fight.PlaceOf(TacSimFight.AlertBox));
            Assert.LessOrEqual(alert.xMax, foot.xMax - TacSimFightMenu.Width, "the line stands beside the list");
            Assert.AreEqual(-6f, -Strip.More.Root.offsetMin.y, 0.01f, "and the list as far over the strip");
            Strip.More.Press(TacSimFight.ConcedeId);
            CollectionAssert.AreEqual(new[] { "sim concede" }, Sent);
            Tick();
            Assert.IsFalse(Strip.More.IsOpen, "it went out");
        }

        [Test]
        public void WithoutAConnectionMoreIsThereToBeRead()
        {
            Sit(Calm());
            Lose();
            var rows = MoreWords();
            Assert.AreEqual(Fight.Acts.WhyNot, rows[0]);
            Assert.IsTrue(rows.Skip(1).All(row => row.EndsWith("(off)")), string.Join("|", rows));
        }

        private void Lose()
        {
            var ws = new MushWsClient();
            typeof(MushWsClient).GetProperty("State").SetValue(ws, MushWsConnectionState.Reconnecting);
            typeof(TacSimHudController).GetField("_boundWs", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(Hud, ws);
            Tick();
        }

        [Test]
        public void AFieldHasNoMatchToGiveUpAndEscClosesTheList()
        {
            Sit(FightFrames.Field, hasMap: false);
            StringAssert.DoesNotContain("Concede", string.Join("|", MoreWords()));
            StringAssert.DoesNotContain("Abort", Strip.More.Words);
            Hud.HandleEscape();
            Tick();
            Assert.IsFalse(Strip.More.IsOpen);
            Assert.IsTrue(Hud.IsFighting);
        }

        [Test]
        public void MoreThanSixPlacesAreAList()
        {
            Sit(Calm());
            var ground = Ground(Calm());
            ground["spots"] = JsonNode.Parse(ground["spots"].ToJson().TrimEnd(']') + @",{""letter"":""G"",""name"":""The Quarry"",""cell"":[60,60]},{""letter"":""H"",""name"":""South Gate"",""cell"":[90,20]}]");
            Game.ArenaStage.ApplyLiveArenaMap(ground);
            Tick();
            StringAssert.Contains("| Drive to | More", Strip.Words);
            StringAssert.DoesNotContain("drive to", Strip.Words);
            Fight.MoreIsOpen = true;
            Strip.PressPlaces();
            Tick();
            Assert.IsFalse(Fight.MoreIsOpen, "one list at a time");
            StringAssert.Contains("G  The Quarry", Strip.Places.Words);
            Strip.Places.Press("fight:to:G");
            CollectionAssert.AreEqual(new[] { "drive G" }, Sent);
            Tick();
            Assert.IsFalse(Strip.Places.IsOpen);
        }

        [Test]
        public void ASidePanelClosesTheLists()
        {
            Sit(Calm());
            MoreWords();
            Hud.CoopPanel.Show(() => new TacSimPanelPage());
            Tick();
            Assert.IsFalse(Fight.MoreIsOpen);
            Hud.CoopPanel.Close();
        }
    }

    public sealed class TacSimAlertLineTests : TacSimFightFootSeat
    {
        private const string Three = @"{ ""power"": ""online"", ""receiver"": { ""reach_percent"": 40 }, ""weapons_free"": false }";

        [Test]
        public void TheWorstOneStandsAndTheOthersAreCounted()
        {
            Sit(Calm(Three, heat: 52));
            Assert.AreEqual("! Too hot for the laser: 52 of 60. | 2 more", Line.Words, "fire is held, so that button would do nothing");
            Assert.AreEqual("Sight jammed, 40% of its reach left.\nHolding fire.", Line.Row().MoreSays);
            Push(Calm(heat: 52));
            Assert.AreEqual("! Too hot for the laser: 52 of 60. | Hold fire", Line.Words);
            Push(Calm());
            Assert.AreEqual(string.Empty, Line.Words);
            Assert.AreEqual(0f, Line.High(720f));
        }

        [Test]
        public void TheButtonOfAnAlertIsTheAct()
        {
            Sit(Calm(@"{ ""power"": ""off"" }"));
            StringAssert.EndsWith("| Startup", Line.Words);
            Assert.AreEqual(TacSimKitKind.Bright, Line.Row().Act.Kind);
            Fight.Acts.Press(Line.Row().Act);
            CollectionAssert.AreEqual(new[] { "startup" }, Sent);
            Push(Calm(@"{ ""power"": ""starting"" }"));
            Assert.AreEqual("Power is coming up.", Line.Words, "and no seconds, since nobody tells them");
            Push(Calm(@"{ ""weapons_free"": false }"));
            Assert.AreEqual("Holding fire. | Free fire", Line.Words);
            Push(Lock("neutral"));
            StringAssert.Contains("BA is neutral.", Line.Words);
            StringAssert.Contains("Next", Line.Words);
        }

        [Test]
        public void TheSentenceOfASecondPressTakesTheLine()
        {
            Sit(Calm(Three, heat: 52));
            Click(TacSimFight.ExitId);
            Assert.AreEqual("! Press again to leave: the mind of RA flies on, and you cannot come back into this match.", Line.Words);
            Tick(TacSimSecondPress.WindowSeconds + 0.1f);
            StringAssert.Contains("Too hot for the laser", Line.Words);
            Push(Lock("neutral"));
            Fight.PressKey(KeyCode.Space, false);
            Tick();
            Assert.AreEqual("BA is neutral. Nothing was fired: press again to fire on them.", Line.Words);
        }

        /// <summary>A refusal and a second press are never cut: the line takes as many rows as the words need, and grows upward.</summary>
        [Test]
        public void LongWordsStandWhole()
        {
            string refused = string.Join(" ", Enumerable.Repeat("FIRE refused. The cannon has no line to BA.", 5));
            Sit(Calm());
            Fight.PressKey(KeyCode.Space, false);
            Push(Calm($@"{{ ""notices"": [{{ ""kind"": ""refused"", ""text"": ""{refused}"" }}] }}"));
            Assert.AreEqual($"! {refused}", Line.Words);
            var alert = Fight.PlaceOf(TacSimFight.AlertBox);
            Assert.Greater(alert.height, TacSimGoesOnLine.Least + 2f * 20f - 1f);
            Assert.AreEqual(766f, alert.yMax);
            Push(Calm(heat: 52));
            Fight.PressKey(KeyCode.F, false);
            Tick();
            Assert.AreEqual(TacSimGoesOnLine.Least, Fight.PlaceOf(TacSimFight.AlertBox).height);
        }

        [Test]
        public void WithoutAConnectionItSaysWhatTheLogSays()
        {
            Sit(Calm(Three));
            var ws = new MushWsClient();
            typeof(MushWsClient).GetProperty("State").SetValue(ws, MushWsConnectionState.Reconnecting);
            typeof(TacSimHudController).GetField("_boundWs", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(Hud, ws);
            Tick();
            Tick();
            Assert.AreEqual("! Reconnecting. Trying now. Nothing can be sent until then. | 2 more", Line.Words);
            Assert.IsTrue(SlotWords.Where(one => !one.Contains("Camera") && !one.Contains("Optics")).All(one => one.EndsWith("(off)")), Slots.Words);
        }

        [Test]
        public void BesideAPanelItKeepsToTheRoomAndToWhatCannotWait()
        {
            Sit(Calm(Three, heat: 52));
            Hud.CoopPanel.Show(() => new TacSimPanelPage());
            Tick();
            StringAssert.Contains("Too hot for the laser", Line.Words);
            StringAssert.DoesNotContain("more", Line.Words);
            Hud.CoopPanel.Close();
        }
    }

    /// <summary>Each key is its slot or its button, and no key has a rule of its own.</summary>
    public sealed class TacSimFightKeysTests : TacSimFightFootSeat
    {
        private bool Key(KeyCode key, bool shift = false) => Game.ArenaStage.OnFightKey(key, shift);

        [Test]
        public void KeyTwoOnAMachineWithThreeGunsFiresTheLaserAndSetsNoSpeed()
        {
            Sit(Calm());
            Assert.IsTrue(Hud.TriggerContextActionSlot(1));
            CollectionAssert.AreEqual(new[] { "fire laser" }, Sent);
            for (int i = 3; i < 10; i++) Assert.IsFalse(Hud.TriggerContextActionSlot(i), $"{i + 1}");
            Assert.AreEqual(1, Sent.Count);
        }

        [Test]
        public void TheNumbersRestForASecondAndTheirCapsSaySo()
        {
            Sit(Calm(), rests: true);
            Assert.IsTrue(Fight.Shoot(1).IsKeyOff && Fight.Shoot(1).IsOn);
            Assert.IsFalse(Hud.TriggerContextActionSlot(0));
            Assert.IsTrue(Key(KeyCode.Space), "no other key was on the quick bar");
            Tick(1.1f);
            Assert.IsFalse(Fight.Shoot(1).IsKeyOff);
        }

        /// <summary>A shot while the gun loads is not sent, and the key says nothing wrong: the slot counts the seconds and the button has the reason.</summary>
        [TestCase(KeyCode.Space), TestCase(KeyCode.Alpha1)]
        public void AGunThatLoadsIsNotFired(KeyCode key)
        {
            Sit(Calm(cannonMs: 15_000));
            Assert.IsFalse(key == KeyCode.Space ? Key(key) : Hud.TriggerContextActionSlot(0));
            CollectionAssert.IsEmpty(Sent);
            StringAssert.StartsWith("Cannon ready in ", Fight.Fire.Reason);
            Assert.IsTrue(Key(KeyCode.G), "the others can fire");
            CollectionAssert.AreEqual(new[] { "fire all" }, Sent);
            Tick(15f);
            Assert.IsTrue(key == KeyCode.Space ? Key(key) : Hud.TriggerContextActionSlot(0), "no frame was needed for it");
        }

        [Test]
        public void AShotIsAsOftenAsTheFingerWants()
        {
            Sit(Calm());
            for (int i = 0; i < 3; i++) Assert.IsTrue(Key(KeyCode.Space));
            Assert.AreEqual(3, Sent.Count, "the next frame has the gun loading, and nothing else holds it");
        }

        /// <summary>One question for every control that fires, from a key and from a slot.</summary>
        [Test]
        public void EachControlAsksAboutANeutralAndAnyAnswers()
        {
            var controls = new (string Name, Action Press, string Line)[]
            {
                ("Space", () => Key(KeyCode.Space), "fire"), ("G", () => Key(KeyCode.G), "fire all"), ("3", () => Hud.TriggerContextActionSlot(2), "fire machine_gun"),
                ("slot 1", () => Click("fight:gun:cannon"), "fire cannon"), ("another window", () => Fight.TakesVerb("fire laser"), "fire laser"),
            };
            Sit(Calm());
            long match = 20;
            foreach (var first in controls)
                foreach (var second in controls)
                {
                    Sent.Clear();
                    var frame = Lock("neutral");
                    frame["match"] = JsonNode.FromLong(++match);
                    Push(frame);
                    Tick(0.1f);
                    first.Press();
                    CollectionAssert.IsEmpty(Sent, $"{first.Name} asks");
                    Tick();
                    Assert.AreEqual("BA is neutral. Nothing was fired: press again to fire on them.", Line.Words);
                    second.Press();
                    CollectionAssert.AreEqual(new[] { second.Line }, Sent, $"{first.Name}, then {second.Name}");
                }
        }

        [Test]
        public void TheSlotThatAskedReadsConfirmAtItsOwnWidth()
        {
            Sit(Lock("neutral"));
            var slot = Slots.Bar.ButtonOf("fight:gun:laser");
            float wide = slot.Root.sizeDelta.x;
            Hud.TriggerContextActionSlot(1);
            Tick();
            Assert.AreEqual((TacSimKitState.Armed, "Confirm", wide), (slot.State, slot.Says, slot.Root.sizeDelta.x));
            Assert.AreEqual(TacSimKitState.Rest, Slots.Bar.ButtonOf("fight:gun:cannon").State, "only the pressed one waits, and each of them is the answer");
            Tick(TacSimSecondPress.WindowSeconds);
            Assert.AreEqual(TacSimKitState.Rest, slot.State);
            Key(KeyCode.G);
            CollectionAssert.IsEmpty(Sent, "it is asked anew");
        }

        [Test]
        public void AFriendAndAWreckAreNeverFiredAt()
        {
            foreach (string who in new[] { "own", "friend" })
            {
                Sit(Lock(who));
                foreach (var key in new[] { KeyCode.Space, KeyCode.G }) Assert.IsFalse(Key(key));
                for (int i = 0; i < 3; i++) Assert.IsFalse(Hud.TriggerContextActionSlot(i));
                Assert.AreEqual("BA is friendly. Nothing was fired.", Fight.Fire.Reason);
            }
            var wreck = Calm();
            wreck["contacts"][0]["health"] = JsonNode.FromString("wreck");
            Push(wreck);
            Assert.IsFalse(Key(KeyCode.Space));
            Assert.AreEqual("BA is a wreck. Nothing was fired.", Fight.Fire.Reason);
            CollectionAssert.IsEmpty(Sent);
        }

        [Test]
        public void TheSwitchAndTheRulesNeedNoPower()
        {
            Sit(Calm(@"{ ""power"": ""off"" }"));
            Key(KeyCode.F);
            Key(KeyCode.L);
            Key(KeyCode.F, shift: true);
            CollectionAssert.AreEqual(new[] { "fire hold", "LOCK nearest WHEN nolock", "FIRE ALL WHEN odds >= 60 AND target = best_hostile" }, Sent, "and the rule does not free the fire");
            foreach (var key in new[] { KeyCode.Space, KeyCode.G, KeyCode.X }) Assert.IsFalse(Key(key), key.ToString());
        }

        /// <summary>A switch and a rule are no shot: the barrel does not kick for them.</summary>
        [Test]
        public void OnlyAShotKicksTheBarrel()
        {
            Sit(Calm());
            Game.ArenaStage.ExecuteCockpitAction("fire hold");
            Game.ArenaStage.ExecuteCockpitAction("FIRE ALL WHEN odds >= 60 AND target = best_hostile");
            Game.ArenaStage.ExecuteCockpitAction("FIRE ALL OFF");
            Assert.AreEqual(0f, Game.ArenaStage.PlayerRig.CurrentRecoilKickOffset);
            Game.ArenaStage.ExecuteCockpitAction("fire");
            Assert.Greater(Game.ArenaStage.PlayerRig.CurrentRecoilKickOffset, 0f);
        }
    }

    public sealed class TacSimExitTests : TacSimFightFootSeat
    {
        [Test]
        public void TheSlotTakesTwoPressesAndNoKeyIsOne()
        {
            Sit(Calm());
            Click(TacSimFight.ExitId);
            CollectionAssert.IsEmpty(Sent);
            var slot = Slots.Bar.ButtonOf(TacSimFight.ExitId);
            Assert.AreEqual((TacSimKitState.Armed, TacSimKitKind.Destructive, "Confirm"), (slot.State, slot.Kind, slot.Says));
            foreach (var key in new[] { KeyCode.Return, KeyCode.Escape, KeyCode.E }) Assert.IsFalse(Fight.PressKey(key, false));
            Fight.PressKey(KeyCode.Space, false);
            CollectionAssert.AreEqual(new[] { "fire" }, Sent, "the space key is a shot and no answer, and the shot is not held back");
            Click(TacSimFight.ExitId);
            CollectionAssert.AreEqual(new[] { "fire", "exit" }, Sent);
            Assert.IsFalse(Game.ArenaStage.IsArenaActive);
        }

        [Test]
        public void UnderItStandsWhatItMeansHere()
        {
            string Under()
            {
                Tick();
                return SlotWords.Last().Split(new[] { " | " }, StringSplitOptions.None)[1];
            }
            Sit(Calm());
            Assert.AreEqual("for good", Under());
            Push(Calm(FightFrames.Ship));
            Assert.AreEqual("ends it", Under());
            Push(Calm(FightFrames.Ship.Replace(@"""others"": false", @"""others"": true")));
            Assert.AreEqual("for good", Under(), "the match goes on for the other pilot");
            Push(FightFrames.Field);
            Assert.AreEqual("no pod (off)", Under());
            Slots.Bar.PointForTests(TacSimFight.ExitId);
            Tick();
            StringAssert.Contains("A unit leaves a field up the ramp of its carrier.", Line.Words);
        }

        [Test]
        public void AHitWhileItWaitsDoesNotEndTheQuestion()
        {
            Sit(Calm());
            Click(TacSimFight.ExitId);
            Push(Calm(@"{ ""speed_kph"": 20, ""t_ms"": 62000 }", heat: 52, cannonMs: 9_000));
            Tick(3f);
            StringAssert.Contains("the mind of RA flies on", Line.Words);
            Click(TacSimFight.ExitId);
            CollectionAssert.AreEqual(new[] { "exit" }, Sent);
        }
    }
}
#endif
