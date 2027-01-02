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
    /// <summary>The frame of a fight: where its parts stand, when it is there, every act with its line, its question and its reason, and the keys.</summary>
    public sealed class TacSimFightTests : FightSeat
    {
        /// <summary>The player sits in a fight, and the second in which the numbers rest is over.</summary>
        private void Sit(JsonNode frame = null, JsonNode ground = null, bool rests = false)
        {
            Game.ArenaStage.ApplyLiveCockpitFrame(frame ?? FightFrames.Tank);
            if (ground != null) Game.ArenaStage.ApplyLiveArenaMap(ground);
            Hud.Stage = TacSimActiveStage.SimulatorArena;
            Tick();
            if (!rests) Tick(1.1f);
            Sent.Clear();
        }

        private static JsonNode GroundOf(long match)
        {
            var ground = FightFrames.Ground;
            ground["match"] = JsonNode.FromLong(match);
            return ground;
        }

        // ---- When it stands ----------------------------------------------------------------------------------

        [Test]
        public void ItStandsForAsLongAsThePlayerSitsInAMachine()
        {
            var parts = FightStandIn.Everywhere(Hud);
            foreach (var frame in new[] { FightFrames.Tank, FightFrames.Hold, FightFrames.Detachment, FightFrames.Field, FightFrames.Mk2() })
            {
                Push(frame);
                Assert.IsTrue(Hud.IsFighting);
                Assert.AreEqual("Ground Combat", Hud.ActiveActionBarContext, "the tool of the pictures reads it");
                Assert.IsTrue(Hud.TacticalBrackets.StepsBack && Hud.TacticalOverview.StepsBack);
            }
            Assert.IsTrue(parts.Where(one => one.Key is not (TacSimFightPlace.Order or TacSimFightPlace.Squad or TacSimFightPlace.Drawer or TacSimFightPlace.Alert)).All(one => one.Value.IsShown));
            Push(JsonNode.Parse(@"{ ""schema"": { ""id"": ""arena.cockpit"" }, ""seated"": false }"));
            Assert.IsFalse(Hud.IsFighting);
            Assert.IsNull(Fight.Frame);
            Assert.IsTrue(parts.Values.All(part => !part.IsShown));
            Assert.IsFalse(Hud.TacticalBrackets.StepsBack);
        }

        [Test]
        public void AReplayIsNoFight()
        {
            Game.ArenaStage.ApplyLiveArenaMap(FightFrames.Yard);
            Game.ArenaStage.HandleReplayPanelFrame(ScreenStage.Fixture("replay/replay.json"));
            Tick();
            Assert.IsTrue(Game.ArenaStage.IsReplayModeActive);
            Assert.IsFalse(Hud.IsFighting);
        }

        [Test]
        public void TheCleanViewAndASignOutTakeItAway()
        {
            var parts = FightStandIn.Everywhere(Hud);
            Sit();
            Hud.DisplayOptions.SetHudDensityPreset(TacSimHudDensityPreset.Cinematic, save: false);
            try
            {
                Tick();
                Assert.IsFalse(Hud.IsFighting);
                // Only the camera and the optics work there. Nothing could ask for a second press, so nothing goes out, and no window opens for a number.
                int camera = 0;
                Fight.OnCamera += () => camera++;
                foreach (var key in new[] { KeyCode.Space, KeyCode.G, KeyCode.F, KeyCode.X, KeyCode.V }) Fight.PressKey(key, false);
                Assert.AreEqual(1, camera);
                Assert.IsFalse(Hud.TriggerContextActionSlot(0));
                Assert.IsTrue(Game.ArenaStage.TryLock3DContactDesignator("RB"), "a press in the view is taken, and goes nowhere");
                // The keys F5 to F8 do not look at the clean view, and a macro can hold anything.
                Hud.FloatingCallouts.ResetSessionState();
                foreach (string macro in new[] { "scan", "fire", "fire all", "emcon off", "order all engage", "sim abort", "sim concede", "exit", "+who" }) Assert.IsFalse(Game.DispatchQuickMacroForTests("Macro", macro), macro);
                typeof(TacSimGameCoordinator).GetMethod("HandleArenaCockpitVerb", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(Game, new object[] { "scan" });
                Assert.AreEqual(string.Empty, Hud.FloatingCallouts.LastShownText);
                Assert.IsTrue(Game.ArenaStage.IsArenaActive, "the seat is not left");
                CollectionAssert.IsEmpty(Sent);
                Assert.AreEqual("Ground Combat", Hud.ActiveActionBarContext);
            }
            finally
            {
                Hud.DisplayOptions.SetHudDensityPreset(TacSimHudDensityPreset.Standard, save: false);
            }
            Tick();
            Assert.IsTrue(Hud.IsFighting);
            (Fight.DrawerIsOpen, Fight.Percent) = (true, 80);
            Game.ResetSessionState();
            Hud.ResetSessionState();
            Assert.IsFalse(Hud.IsFighting || Fight.DrawerIsOpen || Fight.Frame != null);
            Assert.AreEqual(60, Fight.Percent);
            Assert.IsTrue(parts.Values.All(part => part.Resets > 0 && !part.IsShown));
        }

        // ---- The places --------------------------------------------------------------------------------------

        [TestCase(1600f, 900f), TestCase(1920f, 1080f), TestCase(2560f, 1080f)]
        public void ThePlacesAreThoseOfTheFrame(float width, float height)
        {
            Hud.HudSizeForTests = new Vector2(width, height);
            Sit(FightFrames.Tank.With(@"{ ""power"": ""off"" }"));
            Assert.AreEqual(new Rect(24f, 20f, 420f, 79f), Fight.PlaceOf(TacSimFight.HeaderBox));
            Assert.AreEqual(new Rect(24f, 99f, 420f, 110f), Fight.PlaceOf(TacSimFight.UnitBox));
            Assert.AreEqual(new Rect(24f, 217f, 420f, height - 326f - 217f), Fight.PlaceOf(TacSimFight.MapBox));
            Assert.AreEqual(new Rect(width - 404f, 124f, 380f, height - 144f), Fight.PlaceOf(TacSimFight.ColumnBox));
            var foot = Fight.PlaceOf(TacSimFight.FootBox);
            Assert.AreEqual((TacSimSlotBar.LeftOn(width), 720f, height - 20f, 108f), (foot.x, foot.width, foot.yMax, foot.height));
            Rect In(string name)
            {
                var box = (RectTransform)Fight.Into(TacSimFightPlace.Slots).Find(name);
                return new Rect(box.offsetMin.x, -box.offsetMax.y, box.sizeDelta.x, box.sizeDelta.y);
            }
            Assert.AreEqual(new Rect(0f, 0f, 720f, 44f), In("DriveStrip"));
            Assert.AreEqual(new Rect(0f, 52f, 720f, 56f), In("SlotBar"));
            var alert = Fight.PlaceOf(TacSimFight.AlertBox);
            Assert.AreEqual((foot.x, foot.y - 6f), (alert.x, alert.yMax), "it grows upward from there");
            Assert.Less(foot.xMax, width - 404f - 15f, "nothing lies on the column");
        }

        [Test]
        public void WithTheLogOpenTheMapIsLower()
        {
            Sit();
            Hud.ToggleCommsExpanded();
            Tick();
            Assert.AreEqual(900f - Hud.LogTop - 6f - 217f, Fight.PlaceOf(TacSimFight.MapBox).height);
        }

        [Test]
        public void TheContactsGiveWayFirstThenTheBodyThenTheMatchAndThenItScrolls()
        {
            var parts = FightStandIn.Everywhere(Hud);
            Sit();
            FightStandIn Part(TacSimFightPlace where) => parts[where];
            float Foot() => parts.Values.Where(part => part.IsShown && part.At.width == 380f).Max(part => part.At.yMax);
            void Draws() { Fight.Touch(); Tick(); }
            Assert.AreEqual((0f, 106f), (Part(TacSimFightPlace.Match).At.y, Part(TacSimFightPlace.Target).At.y));
            Assert.AreEqual(756f, Foot());
            Assert.AreEqual((756f - 98f - 267f - 180f - 24f, 180f), (Part(TacSimFightPlace.Contacts).At.height, Part(TacSimFightPlace.Body).At.height));
            Part(TacSimFightPlace.Squad).HighNow = Part(TacSimFightPlace.Squad).LeastNow = () => 190f;
            Draws();
            // The body is whole or one line. What is left of its room then goes back to the contacts.
            Assert.AreEqual((98f, 36f, 756f), (Part(TacSimFightPlace.Match).At.height, Part(TacSimFightPlace.Body).At.height, Foot()), "then the body");
            Assert.AreEqual(756f - 98f - 267f - 190f - 36f - 4f * 8f, Part(TacSimFightPlace.Contacts).At.height);
            Part(TacSimFightPlace.Order).HighNow = Part(TacSimFightPlace.Order).LeastNow = () => 80f;
            Draws();
            Assert.AreEqual((66f, 36f), (Part(TacSimFightPlace.Match).At.height, Part(TacSimFightPlace.Body).At.height));
            Assert.AreEqual(120f, Part(TacSimFightPlace.Contacts).At.height, "the head and three rows");
            Assert.Greater(Foot(), 756f, "and then the column scrolls from its top");

            // The drawer stands in the place of the contacts, the squad and the body, under an order that waits.
            Fight.DrawerIsOpen = true;
            Tick();
            CollectionAssert.AreEquivalent(new[] { TacSimFightPlace.Match, TacSimFightPlace.Target, TacSimFightPlace.Order, TacSimFightPlace.Drawer }, parts.Where(one => one.Value.IsShown && one.Value.At.width == 380f).Select(one => one.Key));
        }

        /// <summary>A card with two heights and none between them gives more than was wanted. The rest goes to those that gave before it, and not beyond what they ask for.</summary>
        [Test]
        public void WhatAFoldedCardLeavesOverGoesBack()
        {
            List<(string Where, float Top, float High)> Shared(float room) => TacSimSideColumn.Share(new[] { ("list", 200f), ("fixed", 100f), ("body", 180f) }, new[] { "list", "body" }, one => one == "list" ? 50f : one == "body" ? 36f : 100f, _ => false, room, 0f, one => one == "body");
            CollectionAssert.AreEqual(new[] { 200f, 100f, 180f }, Shared(480f).Select(one => one.High));
            CollectionAssert.AreEqual(new[] { 50f, 100f, 180f }, Shared(330f).Select(one => one.High), "the list gives first");
            CollectionAssert.AreEqual(new[] { 184f, 100f, 36f }, Shared(320f).Select(one => one.High));
            CollectionAssert.AreEqual(new[] { 50f, 100f, 36f }, Shared(100f).Select(one => one.High), "and then it scrolls");
        }

        /// <summary>A panel stands over the column and the foot, and has the keys. Power, heat and an own loss are still said beside it.</summary>
        [Test]
        public void BesideAPanelTheLineOfAlertsStaysAndIsCutToTheRoom()
        {
            Sit(FightFrames.Tank.With(@"{ ""power"": ""off"", ""weapons_free"": false }"));
            Hud.CoopPanel.Show(() => new TacSimPanelPage());
            Tick();
            Assert.IsTrue(Hud.IsFighting && Fight.IsBesidePanel);
            CollectionAssert.AreEqual(new[] { TacSimFightAlertKind.Power, TacSimFightAlertKind.Armor }, Fight.Alerts.Select(one => one.Kind), "that fire is held can wait");
            var alert = Fight.PlaceOf(TacSimFight.AlertBox);
            Assert.GreaterOrEqual(alert.x, 24f + 420f);
            Assert.LessOrEqual(alert.xMax, 1600f - 24f - TacSimFrameLayout.PanelWidth);
            Hud.CoopPanel.Close();
            Tick();
            Assert.AreEqual(3, Fight.Alerts.Count);
        }

        [Test]
        public void EscClosesTheListThenTheDrawerAndNeverTheFight()
        {
            Sit();
            (Fight.MoreIsOpen, Fight.DrawerIsOpen) = (true, true);
            Hud.HandleEscape();
            Assert.AreEqual((false, true), (Fight.MoreIsOpen, Fight.DrawerIsOpen));
            Hud.HandleEscape();
            Assert.IsFalse(Fight.DrawerIsOpen);
            Assert.IsFalse(Fight.Leaves());
            Tick();
            Assert.IsTrue(Hud.IsFighting);
            CollectionAssert.IsEmpty(Sent);
        }

        // ---- Every act, with its line ------------------------------------------------------------------------

        private static JsonNode Ready(string change = "{}") => FightFrames.Mk2().With(@"{ ""ecm"": ""off"", ""leads"": true, ""heading_mdeg"": 90000, ""command"": { ""squads"": [{ ""id"": ""red-1"", ""units"": [""RB""] }, { ""id"": ""red-2"", ""units"": [""RC""] }], ""wingman"": null }, ""rules"": [] }").With(change);

        private void Sends(TacSimAct act, params string[] lines)
        {
            Sent.Clear();
            Assert.IsNull(act.Reason, act.Id);
            Fight.Acts.Press(act);
            if (act.Names != null)
            {
                CollectionAssert.IsEmpty(Sent, $"{act.Id} asks first");
                Assert.AreEqual(act.Names, Fight.Asks);
                Fight.Acts.Press(act);
            }
            CollectionAssert.AreEqual(lines, Sent, act.Id);
            TacSimSecondPress.DropWaiting();
            Fight.Acts.WasRead();
            Tick();
        }

        [Test]
        public void EachActSendsItsLineByteForByte()
        {
            Sit(Ready(), GroundOf(7));
            Sends(Fight.Shoot(1), "fire cannon");
            Sends(Fight.Shoot(2), "fire laser");
            Sends(Fight.Shoot(3), "fire machine_gun");
            Assert.IsNull(Fight.Shoot(4));
            Sends(Fight.Fire, "fire");
            Sends(Fight.Volley, "fire all");
            Sends(Fight.Scan, "scan BA");
            Sends(Fight.Next, "lock X3");
            Sends(Fight.Lock("RB"), "lock RB");
            Sends(Fight.Gate, "fire hold");
            Sends(Fight.Stop, "speed 0");
            Sends(Fight.DriveTo("B"), "drive B");
            Sends(Fight.DriveTo(120, 88), "drive 120,88");
            Sends(Fight.Jammer, "emcon on");
            Sends(Fight.Move(TacSimFightMove.Target), "drive 36,14");
            Sends(Fight.Move(TacSimFightMove.Face), "HEADING 45 QUIET");
            Sends(Fight.Move(TacSimFightMove.FlankLeft), "HEADING 0 QUIET");
            Sends(Fight.Move(TacSimFightMove.FlankRight), "HEADING 90 QUIET");
            Sends(Fight.Move(TacSimFightMove.BreakOff), "HEADING 225 QUIET");
            Sends(Fight.Move(TacSimFightMove.Angle), "HEADING 105 QUIET");
            Sends(Fight.Move(TacSimFightMove.StopAndHold), "speed 0", "fire hold");
            Sends(Fight.Concede, "sim concede");
            Sends(Fight.Abort, "sim abort");
            Sends(Fight.RuleLock, "LOCK nearest WHEN nolock");
            Sends(Fight.Posture("guard"), "MIND POSTURE guard");
            Sends(Fight.Profile("Line"), "MIND PROFILE Line");
            Sends(Fight.Exit, "exit");
        }

        [Test]
        public void TheOtherSideOfEachActThatTurns()
        {
            Sit(Ready(@"{ ""weapons_free"": false, ""ecm"": ""on"", ""power"": ""off"" }"));
            Assert.AreEqual(("Free fire", "fire free"), (Fight.Gate.Label, Fight.Gate.Command), "it needs no power");
            Assert.AreEqual(("Jammer off", "emcon off"), (Fight.Jammer.Label, Fight.Jammer.Command));
            Sends(Fight.Startup, "startup");
            Push(Ready(@"{ ""ecm"": null }"));
            Assert.IsFalse(Fight.Jammer.Offered || Fight.Startup.Offered);
        }

        private static string Rules(params string[] does) => $@"{{ ""rules"": [{string.Join(",", does.Select((one, i) => $@"{{ ""slot"": {i + 1}, ""text"": ""rule {i + 1}"", ""rule"": {{ ""action"": ""{one}"", ""condition"": {{ ""weapon"": ""cannon"", ""target"": {{ ""target"": ""best_hostile"" }} }} }} }}"))}] }}";

        [Test]
        public void RulesGoOutInAsFewLinesAsTheyCan()
        {
            Sit(Ready(@"{ ""mind"": { ""name"": ""Standard Doctrine"", ""profiles"": [""Line""], ""active"": 0, ""class"": ""II"", ""core"": ""III"", ""next_switch_ms"": null, ""off"": false }, ""weapons_free"": false }"));
            Sends(Fight.RuleFire, "FIRE ALL WHEN odds >= 60 AND target = best_hostile");
            Fight.Percent = 80;
            Assert.AreEqual("Fire by rule at 80%", Fight.RuleFire.Label);
            Push(Ready(Rules("fire", "fire", "fire", "lock")));
            Assert.AreEqual("Remove 3 fire rules", Fight.RuleFire.Label);
            Sends(Fight.RuleFire, "FIRE ALL OFF");
            Sends(Fight.RuleLock, "MIND RULE 4 OFF");
            Sends(Fight.Rule(2), "MIND RULE 2 OFF");
            Sends(Fight.RulesClear, "FIRE ALL OFF", "MIND RULE 4 OFF");
            // One line for all would take the rule that holds fire as well.
            Push(Ready(Rules("fire", "hold_fire", "fire")));
            Sends(Fight.RuleFire, "MIND RULE 1 OFF", "MIND RULE 3 OFF");
            Sends(Fight.RulesClear, "FIRE ALL OFF");
        }

        [Test]
        public void ARuleNeedsFreeSlots()
        {
            string Mind(string core) => $@"{{ ""mind"": {{ ""name"": ""Standard Doctrine"", ""profiles"": [""Line"", ""Sniper""], ""active"": 0, ""class"": ""I"", ""core"": ""{core}"", ""next_switch_ms"": null, ""off"": false }} }}";
            Sit(Ready(Mind("I")));
            Assert.AreEqual(2, Fight.FreeSlots);
            Assert.AreEqual("needs 3 free slots, 2 are free", Fight.RuleFire.Reason);
            Push(Ready(Mind("I")).With(Rules("lock", "hold_fire")));
            Assert.AreEqual("needs 3 free slots, 0 are free", Fight.RuleFire.Reason);
            Push(Ready(Mind("0")));
            Assert.IsNull(Fight.FreeSlots);
            Assert.IsNull(Fight.RuleFire.Reason, "nobody knows the core, and the server answers");
        }

        [Test]
        public void TheMindSaysWhyItDoesNotSwitch()
        {
            string Mind(string more) => $@"{{ ""t_ms"": 10000, ""mind"": {{ ""name"": null, ""profiles"": [""Line"", ""Sniper""], ""active"": 0, ""core"": ""II"", {more} }} }}";
            Sit(Ready(Mind(@"""class"": ""I"", ""off"": false, ""next_switch_ms"": 18000")), rests: true);
            Assert.AreEqual("It flies by this one now.", Fight.Profile("Line").Reason);
            Assert.AreEqual("next switch in 8 s", Fight.Profile("Sniper").Reason);
            Tick(5f);
            Assert.AreEqual("next switch in 3 s", Fight.Profile("Sniper").Reason, "it is a moment of the arena, which goes on");
            Tick(4f);
            Assert.IsNull(Fight.Profile("Sniper").Reason);
            foreach (string off in new[] { @"""class"": ""I"", ""off"": true", @"""class"": ""0"", ""off"": false" })
            {
                Push(Ready(Mind(off)));
                Assert.AreEqual("This machine flies its built-in mind.", Fight.Profile("Sniper").Reason);
                Assert.AreEqual("This machine flies its built-in mind.", Fight.Posture("hold").Reason);
            }
        }

        // ---- Orders ------------------------------------------------------------------------------------------

        [Test]
        public void OrdersGoToTheSquadThatIsPicked()
        {
            Sit(Ready(), GroundOf(7));
            Sends(Fight.Order("hold"), "ORDER ALL HOLD");
            Fight.SquadPicked = "red-2";
            Sends(Fight.Order("engage"), "ORDER red-2 ENGAGE BA");
            Sends(Fight.Order("advance", "B"), "ORDER red-2 ADVANCE B");
            Sends(Fight.Order("screen"), "ORDER red-2 SCREEN 90");
            Sends(Fight.Order("support", "RA"), "ORDER red-2 SUPPORT RA");
            Sends(Fight.Order("release"), "ORDER red-2 RELEASE");
            Fight.TheyHoldFire = true;
            Sends(Fight.Order("withdraw"), "ORDER red-2 WITHDRAW HOLD FIRE");
            Sends(Fight.Order("hold"), "ORDER red-2 HOLD");
            Assert.AreEqual("Screen 090°", Fight.Order("screen").Label);
            Assert.AreEqual("Pick a place.", Fight.Order("advance").Reason);
            Push(Ready(@"{ ""command"": null }"));
            Assert.AreEqual("You have no squad to order.", Fight.Order("hold").Reason);
        }

        [Test]
        public void InADetachmentTheLineIsTheOneOfTheServer()
        {
            string led = FightFrames.Detachment["detachment"]["slots"][0].Str("callsign"), prefill = FightFrames.Detachment["detachment"].Str("all_order_prefill");
            Sit(FightFrames.Detachment);
            Assert.AreEqual("Only the leader of the detachment gives orders.", Fight.Order("hold").Reason);
            Sends(Fight.Wilco, FightFrames.Detachment["detachment"].Str("wilco_command"));
            Sends(Fight.Negative, FightFrames.Detachment["detachment"].Str("negative_command"));
            Push(FightFrames.Detachment.With($@"{{ ""callsign"": ""{led}"", ""lock"": null }}"));
            Assert.IsTrue(Fight.LeadsDetachment);
            Sends(Fight.Order("hold"), prefill + "HOLD");
            Fight.SlotPicked = "3";
            Sends(Fight.Order("engage"), FightFrames.Detachment["detachment"]["slots"][2].Str("order_prefill") + "ENGAGE");
            Sent.Clear();
            Fight.SlotPicked = null;
            Assert.IsTrue(Fight.TakesVerb("order all hold"));
            CollectionAssert.AreEqual(new[] { prefill + "HOLD" }, Sent, "also from another window");
            var broken = FightFrames.Detachment;
            broken["detachment"].RemoveKey("revision");
            Push(broken);
            Assert.AreEqual("The squad cannot be read, so no order can be given.", Fight.Order("hold").Reason);
            Assert.AreEqual("No order to answer.", Fight.Wilco.Reason);
        }

        [Test]
        public void AnAnswerThatWasGivenIsNotGivenAgain()
        {
            var frame = FightFrames.Detachment;
            frame["detachment"]["my_order"]["response"] = JsonNode.FromString("wilco");
            Sit(frame);
            Assert.AreEqual("That is your answer.", Fight.Wilco.Reason);
            Assert.IsNull(Fight.Negative.Reason);
        }

        // ---- Why one is off ----------------------------------------------------------------------------------

        [Test]
        public void EachReasonOfAShot()
        {
            string Fire(JsonNode frame)
            {
                Push(frame);
                return Fight.Fire.Reason;
            }
            Sit();
            Assert.AreEqual("Cannon ready in 5.1 s", Fire(FightFrames.Mk2(cannonMs: 5_120).With(@"{ ""t_ms"": 1 }")));
            Assert.AreEqual("No target.", Fire(Ready(@"{ ""lock"": null }")));
            Assert.AreEqual("Power is off.", Fire(Ready(@"{ ""power"": ""off"" }")));
            Assert.AreEqual("Power is coming up.", Fire(Ready(@"{ ""power"": ""starting"" }")));
            Assert.AreEqual("RB is friendly. Nothing was fired.", Fire(Ready(@"{ ""lock"": ""2222222222222222"" }")));
            Assert.AreEqual("Your machine is a wreck.", Fire(Ready(@"{ ""wreck"": true }")));
            Assert.AreEqual("Too hot for the laser: 52 of 60.", Fire(FightFrames.Mk2(heat: 52, hasCannon: false)));
            var bare = FightFrames.Mk2();
            bare.RemoveKey("weapons");
            Assert.AreEqual("All guns are lost.", Fire(bare));
            Assert.AreEqual("The cannon is lost.", Fight.Shoot(1).Reason);
            Push(FightFrames.Mk2().With(@"{ ""match"": 9 }"));
            bare["match"] = JsonNode.FromLong(10);
            Assert.AreEqual("This machine has no guns.", Fire(bare), "nobody has shot any off");
        }

        /// <summary>The Mk2 without its right arm: the cannon keeps its slot, and the space key goes to the laser as the server has it.</summary>
        [Test]
        public void WithoutTheCannonSpaceFiresTheNextGun()
        {
            Sit(FightFrames.Mk2());
            Push(FightFrames.Mk2(hasCannon: false));
            Assert.AreEqual((TacSimGunWord.Lost, false), (Fight.Gun(1).Word, Fight.Gun(1).IsMain));
            Assert.IsTrue(Fight.Gun(2).IsMain);
            Assert.IsTrue(Fight.PressKey(KeyCode.Space, false));
            Assert.IsFalse(Fight.Press(1));
            CollectionAssert.AreEqual(new[] { "fire" }, Sent);
        }

        [Test]
        public void TheDriveAndTheMoreSayWhy()
        {
            Sit(Ready(@"{ ""immobile"": true }"));
            Assert.AreEqual("The machine cannot move.", Fight.Stop.Reason);
            Assert.AreEqual("The machine cannot move.", Fight.Move(TacSimFightMove.Face).Reason);
            Assert.IsNull(Fight.Move(TacSimFightMove.StopAndHold).Reason);
            Push(Ready(@"{ ""power"": ""off"" }"));
            foreach (var act in new[] { Fight.Concede, Fight.Abort, Fight.Jammer, Fight.Exit }) Assert.IsTrue(act.Offered && act.IsOn, act.Id);
            Assert.AreEqual("Power is off.", Fight.Move(TacSimFightMove.StopAndHold).Reason);
            Push(Ready());
            Assert.AreEqual("Asking for the map.", Fight.DriveTo("B").Reason, "no built-in ground stands in for it");
            Push(Ready(@"{ ""lock"": null }"));
            Assert.AreEqual("needs a target", Fight.Move(TacSimFightMove.Angle).Reason);
            Push(Ready(@"{ ""lock"": ""2222222222222222"" }"));
            Assert.AreEqual("RB is a friend.", Fight.Move(TacSimFightMove.FlankLeft).Reason);
            Assert.IsNull(Fight.Move(TacSimFightMove.Face).Reason);
        }

        /// <summary>It turns to the side that the hull is nearer to, and never to the one that is stronger.</summary>
        [TestCase(0f, 50f, 60f), TestCase(0f, 310f, -60f), TestCase(350f, 20f, 60f), TestCase(180f, 90f, -60f)]
        public void AngleTurnsToTheNearerSide(float bearing, float heading, float off) => Assert.AreEqual(off, TacSimFight.AngleOff(bearing, heading));

        // ---- The way out -------------------------------------------------------------------------------------

        [Test]
        public void ExitSaysWhatFollowsByThePlace()
        {
            string Asks(string ship)
            {
                Push(FightFrames.Tank.With(ship));
                Fight.Acts.Press(Fight.Exit);
                string said = Fight.Asks;
                TacSimSecondPress.DropWaiting();
                return said;
            }
            string Ship(string change) => FightFrames.Ship.Replace(@"""others"": false", change);
            Sit();
            Assert.AreEqual("Press again to leave: the mind of RA flies on, and you cannot come back into this match.", Asks("{}"));
            Assert.AreEqual("for good", Fight.ExitMeans);
            Assert.AreEqual("Press again to leave: the match ends.", Asks(Ship(@"""others"": false")));
            Assert.AreEqual("ends it", Fight.ExitMeans);
            Assert.AreEqual("Press again to leave: the match goes on without you.", Asks(Ship(@"""others"": true")));
            Assert.AreEqual("Press again to leave RA. You cannot come back into this match.", Asks(Ship(@"""rig_name"": ""old""")), "an older server does not say who else is there");
            Assert.AreEqual("Press again to leave: the match ends. The run is not scored.", Asks(FightFrames.Ship.Replace(@"""drill_title"": null", @"""drill_title"": ""Belt Gunnery""")));
            // A wreck alone in a bay: no machine flies on for it.
            Push(FightFrames.Tank.With(FightFrames.Ship).With(@"{ ""wreck"": true }"));
            Assert.AreEqual("Press again to leave: the match ends.", Fight.Exit.Names);
            // Nor in the center.
            Push(FightFrames.Tank.With(@"{ ""match"": 8, ""wreck"": true }"));
            Assert.AreEqual(TacSimFightWhere.Center, Fight.State.Where);
            Assert.AreEqual("Press again to leave: the match goes on without you.", Fight.Exit.Names);
            CollectionAssert.IsEmpty(Sent);
        }

        /// <summary>What the menu says of the machine when the player quits. `BOARD` needs a team room of the center, and in a field the server seats the pilot again by itself.</summary>
        [Test]
        public void WhatBecomesOfTheMachineIsTrueByThePlace()
        {
            Sit();
            Assert.AreEqual("Your unit goes to its mind; BOARD takes it back.", Fight.FateOfUnit);
            Push(FightFrames.Tank.With(@"{ ""wreck"": true }"));
            Assert.AreEqual("The match goes on without you.", Fight.FateOfUnit);
            Push(FightFrames.Field);
            Assert.AreEqual("Your unit goes to its mind until you are back.", Fight.FateOfUnit);
            Push(FightFrames.Field.With(@"{ ""wreck"": true }"));
            Assert.AreEqual("Your machine is a wreck.", Fight.FateOfUnit);
            Push(FightFrames.Tank.With(FightFrames.Ship).With(@"{ ""match"": 8 }"));
            Assert.AreEqual("The match ends.", Fight.FateOfUnit);
        }

        /// <summary>The sentences of `Abort` and of `Exit` aboard name no match and no callsign, so the armed act would be the same act in the next one.</summary>
        [Test]
        public void AFirstPressEndsWithTheMatchAndTheSeat()
        {
            foreach (string next in new[] { @"{ ""match"": 9 }", @"{ ""callsign"": ""RK"" }" })
                foreach (Func<TacSimAct> act in new Func<TacSimAct>[] { () => Fight.Abort, () => Fight.Concede, () => Fight.Exit })
                {
                    Sit(FightFrames.Tank.With(FightFrames.Ship));
                    Fight.Acts.Press(act());
                    Assert.IsNotNull(Fight.Asks);
                    Push(FightFrames.Tank.With(FightFrames.Ship).With(next));
                    Assert.IsNull(Fight.Asks, next);
                    Fight.Acts.Press(act());
                    CollectionAssert.IsEmpty(Sent, "it is the first press here");
                    TacSimSecondPress.DropWaiting();
                }
        }

        [Test]
        public void AMachineWhoseGunsAreShotOffHadGuns()
        {
            Sit(FightFrames.Mk2().With(@"{ ""rules"": [] }"));
            Push(FightFrames.Mk2().With(@"{ ""rules"": [], ""weapons"": null }"));
            foreach (var act in new[] { Fight.Fire, Fight.Volley, Fight.Gate, Fight.RuleFire }) Assert.AreEqual("All guns are lost.", act.Reason, act.Label);
            Push(FightFrames.Mk2().With(@"{ ""match"": 9, ""rules"": [], ""weapons"": null }"));
            foreach (var act in new[] { Fight.Fire, Fight.Volley, Fight.Gate, Fight.RuleFire }) Assert.AreEqual("This machine has no guns.", act.Reason, act.Label);
        }

        /// <summary>The compact HUD is for the station and the ship. In a fight it changes nothing, and so it has no picture of its own.</summary>
        [Test]
        public void TheCompactHudChangesNothingInAFight()
        {
            Sit(ScreenPictures.Crowd(), GroundOf(ScreenPictures.Crowd()["match"].AsLong()));
            string[] boxes = { TacSimFight.HeaderBox, TacSimFight.UnitBox, TacSimFight.MapBox, TacSimFight.ColumnBox, TacSimFight.FootBox };
            var (words, places) = (Fight.Words, boxes.Select(Fight.PlaceOf).ToArray());
            Hud.DisplayOptions.SetHudDensityPreset(TacSimHudDensityPreset.Compact, save: false);
            try
            {
                Tick();
                Assert.IsTrue(Hud.IsFighting);
                Assert.AreEqual(words, Fight.Words);
                CollectionAssert.AreEqual(places, boxes.Select(Fight.PlaceOf));
            }
            finally
            {
                Hud.DisplayOptions.SetHudDensityPreset(TacSimHudDensityPreset.Standard, save: false);
            }
        }

        [Test]
        public void AFrameWithoutTheShipChangesNothingAboard()
        {
            Sit(FightFrames.Tank.With(FightFrames.Ship));
            // So an older server answers SCAN.
            Push(FightFrames.Tank);
            Assert.AreEqual(TacSimFightWhere.Bay, Fight.State.Where);
            Assert.AreEqual("Press again to leave: the match ends.", Fight.Exit.Names);
        }

        [Test]
        public void AFieldHasNoPodAndNoMatchToGiveUp()
        {
            Sit(FightFrames.Field);
            Assert.AreEqual("A unit leaves a field up the ramp of its carrier.", Fight.Exit.Reason);
            Assert.IsFalse(Fight.Concede.Offered || Fight.Abort.Offered);
            Assert.IsTrue(Fight.TakesVerb("exit"));
            CollectionAssert.IsEmpty(Sent);
            Assert.IsTrue(Game.ArenaStage.IsArenaActive, "the view stays");
        }

        [Test]
        public void OnlyWhoLeadsGivesUpInTheCenterAndEverybodyAboard()
        {
            Sit(Ready(@"{ ""leads"": false }"));
            Assert.IsFalse(Fight.Concede.Offered);
            Push(FightFrames.Detachment.With(@"{ ""leads"": true, ""wreck"": true }"));
            Assert.IsTrue(Fight.Concede.Offered && Fight.Concede.IsOn, "with a detachment too, and out of a wreck");
            Assert.AreEqual("Press again to send: red gives up the match, and the other side wins.", Fight.Concede.Names);
            Push(FightFrames.Tank.With(FightFrames.Ship));
            Assert.IsTrue(Fight.Concede.Offered);
        }

        /// <summary>The first press on `Exit` waits for the second, and holds nothing else back.</summary>
        [Test]
        public void AShotRightAfterTheFirstPressOnExitGoesOut()
        {
            Sit(FightFrames.Mk2());
            Fight.Acts.Press(Fight.Exit);
            Tick(0.1f);
            Assert.IsTrue(Fight.PressKey(KeyCode.Space, false));
            CollectionAssert.AreEqual(new[] { "fire" }, Sent);
            Assert.IsTrue(Game.ArenaStage.IsArenaActive);
        }

        // ---- Keys --------------------------------------------------------------------------------------------

        [Test]
        public void TheNumbersFireAndRestForASecond()
        {
            Sit(FightFrames.Mk2(), rests: true);
            Assert.IsTrue(Fight.NumbersRest && Fight.Shoot(1).IsKeyOff);
            Assert.IsFalse(Hud.TriggerContextActionSlot(0), "a hand on the quick bar may be on its way");
            Tick(1f);
            Assert.IsFalse(Fight.Shoot(1).IsKeyOff);
            Assert.IsTrue(Hud.TriggerContextActionSlot(1));
            for (int i = 3; i < 10; i++) Assert.IsFalse(Hud.TriggerContextActionSlot(i), $"{i + 1}");
            CollectionAssert.AreEqual(new[] { "fire laser" }, Sent, "and none of them sets a speed");
        }

        [Test]
        public void EachKeyIsItsAct()
        {
            string Key(KeyCode key, bool shift = false)
            {
                Sent.Clear();
                Fight.PressKey(key, shift);
                Fight.Acts.WasRead();
                return string.Join("|", Sent);
            }
            Sit(Ready(), GroundOf(7));
            Assert.AreEqual(("fire", "fire all", "fire hold", "scan BA"), (Key(KeyCode.Space), Key(KeyCode.G), Key(KeyCode.F), Key(KeyCode.N)));
            Assert.AreEqual(("lock X3", "LOCK nearest WHEN nolock", "emcon on", "speed 0"), (Key(KeyCode.Tab), Key(KeyCode.L), Key(KeyCode.M), Key(KeyCode.X)));
            Assert.AreEqual("FIRE ALL WHEN odds >= 60 AND target = best_hostile", Key(KeyCode.F, shift: true));
            Assert.AreEqual(string.Empty, Key(KeyCode.Z), "the power is on");
            Push(Ready(@"{ ""power"": ""off"" }"));
            Assert.AreEqual(("startup", "", "fire hold", "LOCK nearest WHEN nolock"), (Key(KeyCode.Z), Key(KeyCode.Space), Key(KeyCode.F), Key(KeyCode.L)), "a switch is no shot");
            var mode = Game.CameraRig.Mode;
            Key(KeyCode.V);
            Assert.AreNotEqual(mode, Game.CameraRig.Mode);
        }

        // ---- A neutral ---------------------------------------------------------------------------------------

        private static JsonNode Neutral()
        {
            var frame = Ready();
            frame["contacts"][0]["relation"] = JsonNode.FromString("neutral");
            return frame;
        }

        [Test]
        public void OneQuestionForEveryShotAtANeutral()
        {
            Sit(Neutral());
            Fight.PressKey(KeyCode.Space, false);
            CollectionAssert.IsEmpty(Sent);
            Assert.AreEqual("BA is neutral. Nothing was fired: press again to fire on them.", Fight.NeutralAsks);
            Assert.IsNotNull(Fight.Fire.Waits, "the one that was pressed waits");
            Assert.IsNull(Fight.Volley.Waits);
            Tick(3f);
            Fight.PressKey(KeyCode.G, false);
            CollectionAssert.AreEqual(new[] { "fire all" }, Sent, "what was pressed second goes out");
            Assert.IsNull(Fight.NeutralAsks);
            Fight.PressKey(KeyCode.Space, false);
            Assert.AreEqual(2, Sent.Count, "this lock is not asked about again");
        }

        [Test]
        public void TheQuestionEndsAfterEightSeconds()
        {
            Sit(Neutral());
            Fight.Press(2);
            Assert.IsNotNull(Fight.Shoot(2).Waits);
            Tick(8.1f);
            Assert.IsNull(Fight.NeutralAsks);
            Assert.IsNull(Fight.Shoot(2).Waits);
            Fight.PressKey(KeyCode.G, false);
            CollectionAssert.IsEmpty(Sent, "it is asked anew");
            Assert.IsNotNull(Fight.Volley.Waits);
        }

        // ---- Locks -------------------------------------------------------------------------------------------

        [Test]
        public void AFriendIsLockedByAPressAndAskedAboutWhereARuleWouldFire()
        {
            Sit(Ready());
            Sends(Fight.Lock("RB"), "lock RB");
            // The rule of the recorded frame was typed: it fires at whatever is locked.
            Push(Ready().With($@"{{ ""rules"": {FightFrames.Tank["rules"].ToJson()} }}"));
            Assert.AreEqual("Your rule would fire at RB. Press again to lock.", Fight.Lock("RB").Names);
            Sends(Fight.Lock("RB"), "lock RB");
            Assert.IsNull(Fight.Lock("X3").Names, "not told apart, and the rule asks for one that is");
            Push(Ready(@"{ ""weapons_free"": false }").With($@"{{ ""rules"": {FightFrames.Tank["rules"].ToJson()} }}"));
            Assert.IsNull(Fight.Lock("RB").Names, "fire is held");
            Push(Ready(Rules("fire")));
            Assert.IsNull(Fight.Lock("RB").Names, "a rule of this client aims at a hostile one");
        }

        [Test]
        public void WhatCanBeLockedAndWhatCannot()
        {
            var frame = Ready();
            var contacts = frame["contacts"].AsArray();
            contacts.Add(contacts[0].Clone().With(@"{ ""id"": ""n1"", ""designator"": ""N1"", ""relation"": ""neutral"" }"));
            contacts.Add(contacts[0].Clone().With(@"{ ""id"": ""w1"", ""designator"": ""BW"", ""reads_dead"": true }"));
            Sit(frame);
            foreach (string name in new[] { "RB", "N1", "X3", "rb" }) Assert.IsTrue(Fight.Acts.CanGo(Fight.Lock(name)), name);
            Assert.AreEqual(("BW is a wreck.", "BA is locked.", "No target."), (Fight.Lock("BW").Reason, Fight.Lock("BA").Reason, Fight.Lock("ZZ").Reason));
        }

        [Test]
        public void APressInTheViewIsTheSameAct()
        {
            Sit(Ready(), GroundOf(7));
            Assert.IsTrue(Game.ArenaStage.TryLock3DContactDesignator("RB"), "a friend too");
            CollectionAssert.AreEqual(new[] { "lock RB" }, Sent);
            Sent.Clear();
            Assert.IsTrue(Game.ArenaStage.ScreenTakesVerb("drive B"));
            Assert.IsTrue(Game.ArenaStage.ScreenTakesVerb("drive 120,88"));
            CollectionAssert.AreEqual(new[] { "drive B", "drive 120,88" }, Sent);
            Push(Ready(@"{ ""immobile"": true }"));
            Sent.Clear();
            Assert.IsTrue(Game.ArenaStage.ScreenTakesVerb("drive B"));
            CollectionAssert.IsEmpty(Sent);
            Tick();
            Assert.AreEqual((TacSimFightAlertKind.Move, "The machine cannot move."), (Fight.Alerts[0].Kind, Fight.Alerts[0].Text), "why stands on the line already");
            Assert.AreEqual(1, Fight.Alerts.Count(one => one.Text == "The machine cannot move."));
        }

        /// <summary>Without the lost track of the recording, which every frame here has.</summary>
        private string[] Line => Fight.Alerts.Where(one => one.Kind != TacSimFightAlertKind.Armor).Select(one => one.Act == null ? one.Text : $"{one.Text} [{Fight.ActOf(one.Act).Label}]").ToArray();

        /// <summary>A reason of the client is not a refusal of the server: it stands for a moment, only while it is true, and never over power and heat.</summary>
        [Test]
        public void AReasonGoesAsSoonAsItIsNotTrueAndHidesNoAlert()
        {
            Sit(FightFrames.Mk2().With(@"{ ""power"": ""starting"" }"), GroundOf(7));
            Assert.IsTrue(Fight.TakesVerb("drive B"));
            Tick();
            CollectionAssert.AreEqual(new[] { "Power is coming up." }, Line);
            Push(FightFrames.Mk2());
            CollectionAssert.IsEmpty(Line, "it is up");

            // The seconds run on in the words, and the line goes when the moment is over.
            Push(FightFrames.Mk2(cannonMs: 9_000));
            Assert.IsTrue(Game.DispatchQuickMacroForTests("Fire", "fire"));
            Tick();
            StringAssert.StartsWith("Cannon ready in ", Line.Single());
            string first = Line.Single();
            Tick(1f);
            Assert.AreNotEqual(first, Line.Single());
            Assert.IsFalse(Fight.Alerts[0].IsBad, "nothing was refused and nothing is hurt");
            Tick(2.2f);
            CollectionAssert.IsEmpty(Line);

            // A cold machine keeps its one bright button.
            string cold = "Power is off. A thermal sight finds a cold machine only from close by. [Startup]";
            Push(FightFrames.Mk2().With(@"{ ""power"": ""off"" }"));
            Assert.IsTrue(Fight.TakesVerb("drive B"));
            Tick();
            CollectionAssert.AreEqual(new[] { cold }, Line);
            Assert.IsTrue(Fight.TakesVerb("emcon"));
            Tick();
            CollectionAssert.AreEqual(new[] { cold, "This machine has no jammer." }, Line);

            // And an overheated one its own.
            Push(FightFrames.Mk2(heat: 70).With(@"{ ""heat"": { ""heat"": 70, ""max"": 60, ""overheated"": true }, ""receiver"": { ""reach_percent"": 40 } }"));
            Tick(3.1f);
            Assert.IsTrue(Game.ArenaStage.TryLock3DContactDesignator("BA"));
            Tick();
            CollectionAssert.AreEqual(new[] { "Overheated: 70 of 60. [Hold fire]", "Sight jammed, 40% of its reach left." }, Line, "a press on the lock says nothing, as on the map");
            Assert.IsTrue(Fight.TakesVerb("emcon"));
            Tick();
            CollectionAssert.AreEqual(new[] { "Overheated: 70 of 60. [Hold fire]", "This machine has no jammer.", "Sight jammed, 40% of its reach left." }, Line);
            CollectionAssert.IsEmpty(Sent);
            Assert.IsNull(Fight.Notice, "the server refused nothing");
        }

        /// <summary>The sentence of the server goes first, and the next press ends the reason of the last.</summary>
        [Test]
        public void AReasonEndsWithTheNextPressAndWithTheSeat()
        {
            Sit(Ready(@"{ ""ecm"": null }"));
            Fight.TakesVerb("emcon");
            Tick();
            Assert.AreEqual("This machine has no jammer.", Line[0]);
            Fight.PressKey(KeyCode.F, false);
            Tick();
            CollectionAssert.DoesNotContain(Line, "This machine has no jammer.");
            Fight.TakesVerb("emcon");
            Push(Ready(@"{ ""match"": 9, ""ecm"": null }"));
            CollectionAssert.DoesNotContain(Line, "This machine has no jammer.");
        }

        [Test]
        public void AVerbOfAnotherWindowIsTheAct()
        {
            Sit(Ready(), GroundOf(7));
            void Verb(string verb, params string[] lines)
            {
                Sent.Clear();
                typeof(TacSimGameCoordinator).GetMethod("HandleArenaCockpitVerb", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).Invoke(Game, new object[] { verb });
                CollectionAssert.AreEqual(lines, Sent, verb);
                Fight.Acts.WasRead();
            }
            Verb("fire", "fire");
            Verb("fire all", "fire all");
            Verb("fire laser", "fire laser");
            Verb("fire hold", "fire hold");
            Verb("fire free");
            Verb("lock X3", "lock X3");
            Verb("order all hold", "ORDER ALL HOLD");
            Verb("order red-2 advance b", "ORDER red-2 ADVANCE B");
            Verb("MIND CARD", "MIND CARD");
            Verb("sim abort");
            Assert.AreEqual("Press again to send: ends the match for all pilots, with no winner.", Fight.Asks);
            Verb("sim abort", "sim abort");
            Push(Ready(@"{ ""leads"": true }"));
            Verb("sim concede");
            Assert.IsNotNull(Fight.Asks);
            Push(Ready(@"{ ""leads"": false }"));
            Verb("sim concede", "sim concede");
            Verb("exit");
            Assert.IsNotNull(Fight.Asks, "the way out asks from everywhere");
            Verb("exit", "exit");
            Assert.IsFalse(Game.ArenaStage.IsArenaActive);
        }

        // ---- What the server refuses -------------------------------------------------------------------------

        private void Says(string line, string topic = "error")
        {
            Fight.HearLine(TacSimLogLine.OfServer(topic, line, line));
            Tick();
        }

        [Test]
        public void ARefusalAfterAShotStandsWholeUntilTheNextPress()
        {
            const string refused = "FIRE refused. The cannon is still cycling: 5 s left.";
            Sit(Ready());
            Fight.PressKey(KeyCode.Space, false);
            // A held key steers on.
            Fight.HearSent("HEADING 91 QUIET");
            Fight.HearSent("SPEED 20 QUIET");
            Tick(1f);
            Says(refused);
            Assert.AreEqual(refused, Fight.Notice);
            Assert.AreEqual((TacSimFightAlertKind.Refused, refused), (Fight.Alerts[0].Kind, Fight.Alerts[0].Text));
            Tick(30f);
            Assert.AreEqual(refused, Fight.Notice);
            Fight.PressKey(KeyCode.F, false);
            Assert.IsNull(Fight.Notice);
        }

        [Test]
        public void AnErrorLongAfterAnActOrAfterAnotherLineIsNotAboutIt()
        {
            Sit(Ready());
            Fight.PressKey(KeyCode.Space, false);
            Tick(4f);
            Says("I don't know that.");
            Assert.IsNull(Fight.Notice);
            Fight.PressKey(KeyCode.Space, false);
            Fight.HearSent("+who nobody");
            Says("Nobody has that name.");
            Assert.IsNull(Fight.Notice, "the player typed something else since");
        }

        [Test]
        public void ARefusalOfTheArenaComesWithAFrame()
        {
            Sit(Ready());
            Fight.PressKey(KeyCode.Space, false);
            Push(Ready(@"{ ""notices"": [{ ""kind"": ""refused"", ""text"": ""FIRE refused. No lock."" }] }"));
            Assert.AreEqual("FIRE refused. No lock.", Fight.Notice);
            Push(Ready());
            Assert.AreEqual("FIRE refused. No lock.", Fight.Notice, "it came in one frame alone");
        }

        // ---- What is kept ------------------------------------------------------------------------------------

        [Test]
        public void TheSpeedIsTheOneThatWasOrderedHere()
        {
            Sit(Ready());
            Assert.IsNull(Fight.SetKph);
            Fight.HearSent("SPEED 32 QUIET");
            Assert.AreEqual(32, Fight.SetKph);
            Fight.HearSent("SPEED -5 QUIET");
            Assert.AreEqual(-5, Fight.SetKph);
            Fight.HearSent("drive B");
            Assert.IsNull(Fight.SetKph, "the machine picks its own on the way");
            Fight.HearSent("speed 0");
            Push(Ready(@"{ ""match"": 9 }"));
            Assert.IsNull(Fight.SetKph);
        }

        [Test]
        public void AGunThatFiredIsToldByItsRounds()
        {
            var fired = new List<string>();
            Fight.OnFired += fired.Add;
            Sit(FightFrames.Mk2());
            var frame = FightFrames.Mk2(cannonMs: 15_000);
            frame["weapons"][0]["rounds"] = JsonNode.FromLong(21);
            Push(frame);
            Push(frame);
            CollectionAssert.AreEqual(new[] { "cannon" }, fired);
        }

        [Test]
        public void TheSentenceOfTheEndStaysForTheMatch()
        {
            const string end = "Your tank is destroyed. The match runs on without you: EXIT leaves the pod.";
            Sit();
            Push(FightFrames.Tank.With($@"{{ ""wreck"": true, ""notices"": [{{ ""kind"": ""destroyed"", ""text"": ""{end}"" }}] }}"));
            Push(FightFrames.Tank.With(@"{ ""wreck"": true }"));
            Assert.AreEqual(end, Fight.EndWords);
            Push(FightFrames.Tank.With(@"{ ""match"": 8 }"));
            Assert.IsNull(Fight.EndWords);
        }

        [Test]
        public void TheSizeIsThatOfARunningMatch()
        {
            Fight.HearSimulator(JsonNode.Parse(@"{ ""match_state"": ""selection"", ""ai_fill"": 6, ""slots"": [] }"));
            Assert.IsNull(Fight.Size);
            Fight.HearSimulator(JsonNode.Parse(@"{ ""match_state"": ""running"", ""ai_fill"": 1, ""slots"": [{ ""team"": ""red"" }, { ""team"": ""red"" }, { ""team"": ""blue"" }] }"));
            Assert.AreEqual((2, 1), Fight.Size);
        }

        [Test]
        public void WithoutAConnectionNothingGoesAndTheClocksStand()
        {
            Sit(FightFrames.Mk2(cannonMs: 5_000).With(@"{ ""t_ms"": 77 }"), rests: true);
            const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var ws = (MushWsClient)typeof(TacSimGameCoordinator).GetField("_ws", hidden).GetValue(Game);
            typeof(MushWsClient).GetProperty("State").SetValue(ws, MushWsConnectionState.Reconnecting);
            typeof(MushWsClient).GetField("_isConnected", hidden).SetValue(ws, false);
            typeof(MushWsClient).GetField("_hasAttemptedConnect", hidden).SetValue(ws, true);
            typeof(TacSimHudController).GetField("_boundWs", hidden).SetValue(Hud, ws);
            Assert.IsNotNull(Hud.WhyNothingGoes);
            Tick();
            string stands = TacSimFightWords.Word(Fight.Gun(1));
            Tick(3f);
            Assert.AreEqual(stands, TacSimFightWords.Word(Fight.Gun(1)));
            Assert.IsFalse(Fight.PressKey(KeyCode.F, false));
            Assert.IsTrue(Fight.Acts.CanGo(Fight.Camera), "it sends nothing");
            CollectionAssert.IsEmpty(Sent);
        }

        /// <summary>No act of a fight is amber or gold, none names a best one, and none has a word that the owner has ruled out.</summary>
        [Test]
        public void NoActPicksForThePlayer()
        {
            Sit(Ready(), GroundOf(7));
            var acts = new List<TacSimAct> { Fight.Fire, Fight.Volley, Fight.Scan, Fight.Next, Fight.Previous, Fight.Gate, Fight.Stop, Fight.Exit, Fight.Camera, Fight.Optics, Fight.Jammer, Fight.Concede, Fight.Abort, Fight.Startup, Fight.RuleLock, Fight.RuleFire, Fight.RulesClear, Fight.Wilco, Fight.Negative };
            acts.AddRange(Enumerable.Range(1, 3).Select(Fight.Shoot));
            acts.AddRange(((TacSimFightMove[])Enum.GetValues(typeof(TacSimFightMove))).Select(Fight.Move));
            acts.AddRange(new[] { "engage", "advance", "hold", "screen", "withdraw", "support", "release" }.Select(what => Fight.Order(what)));
            CollectionAssert.AllItemsAreUnique(acts.Select(act => act.Id));
            foreach (var act in acts)
            {
                Assert.IsFalse(act.Kind is TacSimKitKind.Quest or TacSimKitKind.Way || act.IsOfQuest, act.Id);
                foreach (string words in new[] { act.Label, act.Reason, act.Names, act.Asks })
                    Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch(words ?? string.Empty, @"\b(best|she|her|he|his|weapons?)\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase), $"{act.Id}: {words}");
            }
        }

        /// <summary>A name that somebody typed never changes the look of the screen: its marks are letters there, or none of it is read as marks.</summary>
        [Test]
        public void NoNameOfAnybodyBringsItsOwnMarks()
        {
            const string evil = "<color=red>X</color>";
            var frame = FightFrames.Detachment.With($@"{{ ""callsign"": ""{evil}"", ""score"": {{ ""text"": ""{evil}"" }}, ""notices"": [{{ ""kind"": ""destroyed"", ""text"": ""{evil}"" }}, {{ ""kind"": ""refused"", ""text"": ""{evil}"" }}], ""rules"": [{{ ""slot"": 1, ""text"": ""{evil}"", ""rule"": {{ ""action"": ""fire"" }} }}] }}");
            frame["contacts"][0].With($@"{{ ""designator"": ""{evil}"", ""unit_type"": ""{evil}"" }}");
            frame["weapons"][0].With($@"{{ ""id"": ""{evil}"" }}");
            frame["detachment"]["my_order"].With($@"{{ ""from"": ""{evil}"", ""objective"": ""{evil}"" }}");
            foreach (var slot in frame["detachment"]["slots"].AsArray()) slot.With($@"{{ ""pilot"": ""{evil}"" }}");
            var ground = GroundOf(frame.Long("match"));
            ground["spots"][0].With($@"{{ ""name"": ""{evil}"" }}");
            Sit(frame, ground);
            foreach (bool drawer in new[] { false, true })
            {
                Fight.DrawerIsOpen = drawer;
                Tick();
                int seen = 0;
                foreach (var where in (TacSimFightPlace[])Enum.GetValues(typeof(TacSimFightPlace)))
                    foreach (var text in Fight.Into(where).GetComponentsInChildren<UnityEngine.UI.Text>(false).Where(text => text.text.Contains("<color=red>")))
                    {
                        seen++;
                        Assert.IsFalse(text.supportRichText, $"{where} {text.name}: {text.text}");
                    }
                Assert.Greater(seen, 3);
            }
        }
    }
}
#endif
