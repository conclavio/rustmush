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
    /// <summary>A player in a fight, with frames for the right column of its screen.</summary>
    public abstract class TacSimFightRightSeat : FightSeat
    {
        private protected T Part<T>(TacSimFightPlace where) => (T)Fight.PartOf(where);

        /// <summary>A frame comes in, in a pod of the simulator, and the second in which the numbers rest is over.</summary>
        private protected void Push(JsonNode frame, bool hasGround = false)
        {
            Game.ArenaStage.ApplyLiveCockpitFrame(frame);
            if (hasGround)
            {
                var ground = FightFrames.Ground;
                ground["match"] = frame["match"];
                Game.ArenaStage.ApplyLiveArenaMap(ground);
            }
            Hud.Stage = TacSimActiveStage.SimulatorArena;
            Fight.Room = TacSimFightRoom.Simulator;
            Tick();
            Fight.Touch();
            Tick();
        }

        private protected static JsonNode Biped(string change = "{}", int cannonMs = 0) => ScreenPictures.Biped(cannonMs).With(change);

        /// <summary>The same with other values for the lock.</summary>
        private protected static JsonNode Target(string change, JsonNode frame = null)
        {
            frame ??= Biped();
            frame["contacts"][0].With(change);
            return frame;
        }

        private protected static string[] Lines(ITacSimGroundPart part) => part.Words.Split('\n');
    }

    public sealed class TacSimMatchCardTests : TacSimFightRightSeat
    {
        private TacSimMatchCard Card => Part<TacSimMatchCard>(TacSimFightPlace.Match);

        [Test]
        public void ItSaysWhatIsPlayedAndTheTimeThatIsLeftCountsOnWithoutAFrame()
        {
            Push(Biped(@"{ ""time_left_ms"": 136000, ""score"": { ""text"": ""10/11 shots hit (90%), 0 kills"" } }"));
            CollectionAssert.AreEqual(new[] { "Left", "2:16", "Match", "Skirmish", "10/11 shots hit (90%), 0 kills" }, Lines(Card));
            Tick(16f);
            StringAssert.Contains("2:00\n", Card.Words);
            StringAssert.DoesNotContain("!", Card.Words);
            // Under two minutes it has a sign, and not only another color.
            Tick(1f);
            StringAssert.Contains("1:59\n", Card.Words);
            StringAssert.EndsWith(" !", Card.Words);
            Tick(300f);
            StringAssert.Contains("0:00\n", Card.Words);

            // A frame that comes again after a read order has the time that is left anew.
            Push(Biped(@"{ ""time_left_ms"": 90000 }"));
            StringAssert.Contains("1:30\n", Card.Words);
        }

        [Test]
        public void WithoutTheFieldNothingIsMadeUp()
        {
            Push(Biped(@"{ ""time_left_ms"": null, ""score"": null }"));
            CollectionAssert.AreEqual(new[] { "Match", "Skirmish" }, Lines(Card));
        }

        [Test]
        public void TheSizeIsThatOfARunningMatchAndARangeHasNone()
        {
            Push(Biped());
            Fight.HearSimulator(JsonNode.Parse(@"{ ""match_state"": ""running"", ""ai_fill"": 1, ""slots"": [{ ""team"": ""red"" }, { ""team"": ""red"" }] }"));
            Tick();
            StringAssert.Contains("Skirmish · 2 v 1", Card.Words);
            Push(Biped(@"{ ""mode"": ""range"" }"));
            StringAssert.Contains("Range", Card.Words);
            StringAssert.DoesNotContain(" v ", Card.Words);
        }

        [Test]
        public void AHoldNamesItsPlaceAndHowLongAndLeavesOutWhatIsNotSent()
        {
            Push(FightFrames.Hold, hasGround: true);
            StringAssert.Contains("keep The Crossroads (B) for 120 s", Card.Words);
            var older = FightFrames.Hold;
            older["objective"].AsObject().Remove("hold_s");
            Push(older);
            StringAssert.Contains("keep The Crossroads (B)", Card.Words);
            StringAssert.DoesNotContain(" for ", Card.Words);
        }

        private static JsonNode Drill(long? target = 180) => Biped(@"{ ""t_ms"": 19000, ""time_left_ms"": 881000, ""score"": null }").With($@"{{ ""ship_sim"": {{ ""hull_name"": ""Salt Moth"", ""others"": false, ""drill_title"": ""Belt Gunnery Qualification"", ""target_s"": {target?.ToString() ?? "null"}, ""docked"": false, ""voyage_dest"": ""Ceres Freeport"", ""voyage_eta_s"": 29, ""leader_pilot"": ""Ada"", ""pace_target_label"": ""Gold Par"" }} }}");

        [Test]
        public void ADrillHasItsTimeAndApartFromItTheTimeToBeatAndGoesOnPastIt()
        {
            Push(Drill());
            CollectionAssert.AreEqual(new[] { "Time", "0:19", "Drill", "Belt Gunnery Qualification", "time to beat 3:00", "14:41 until the match ends", "Ceres Freeport in 0:29" }, Lines(Card));
            Tick(200f);
            StringAssert.Contains("3:39\n", Card.Words);
            StringAssert.Contains("time to beat 3:00", Card.Words);
            StringAssert.DoesNotContain("3:39 of", Card.Words);
            StringAssert.Contains("Ceres Freeport: arriving now", Card.Words);
            // The ghost, the leader and the medals stand on the tab of the drill.
            StringAssert.DoesNotContain("Gold", Card.Words);
            StringAssert.DoesNotContain("Ada", Card.Words);
            Tick(570f);
            StringAssert.Contains("1:51 until the match ends", Card.Words);
            StringAssert.EndsWith(" !", Card.Words);
        }

        [Test]
        public void TheShipGoesOnAlsoWithoutADrillAndOneThatLiesAtAPortDoesNot()
        {
            Push(Biped().With(FightFrames.Ship));
            StringAssert.Contains("Ceres Freeport in 0:29", Card.Words);
            StringAssert.DoesNotContain("time to beat", Card.Words);
            Push(Biped(@"{ ""ship_sim"": { ""hull_name"": ""Salt Moth"", ""docked"": true, ""voyage_dest"": ""Ceres Freeport"", ""voyage_eta_s"": 29 } }"));
            StringAssert.DoesNotContain("Ceres", Card.Words);
        }

        [Test]
        public void AnOpenFieldIsNoMatchAndHasOneLine()
        {
            Push(FightFrames.Field);
            CollectionAssert.AreEqual(new[] { "Open field 1 · Ahuna Flank · party R" }, Lines(Card));
            Assert.Less(Card.High(380f), 50f);
        }

        [Test]
        public void TheSentenceAboutTheOwnEndStandsWholeAndStaysWithTheMatch()
        {
            const string said = "Your tank is destroyed. The match runs on without you: wait it out, or EXIT.";
            Push(Biped(@"{ ""wreck"": true, ""weapons"": [] }").With($@"{{ ""notices"": [{{ ""kind"": ""destroyed"", ""text"": ""{said}"" }}] }}"));
            StringAssert.Contains(said, Card.Words);
            Push(Biped(@"{ ""wreck"": true, ""weapons"": [], ""notices"": [], ""t_ms"": 70000 }"));
            StringAssert.Contains(said, Card.Words);
            Push(Biped(@"{ ""match"": 8, ""notices"": [] }"));
            StringAssert.DoesNotContain("destroyed", Card.Words);
            // After a new start nobody has the sentence any more.
            Push(Biped(@"{ ""match"": 9, ""wreck"": true, ""notices"": [] }"));
            StringAssert.Contains(TacSimFightWords.OwnWreck, Card.Words);
        }

        /// <summary>The captions go first, then the score. What has to be held, the time and the way of the ship stay.</summary>
        [Test]
        public void WithoutRoomWhatCanBeReadElsewhereGoesFirst()
        {
            Push(FightFrames.Hold.With(@"{ ""score"": { ""text"": ""31/52 shots hit (59%), 2 kills"" } }"), hasGround: true);
            Assert.AreEqual(98f, Card.High(380f));
            Assert.IsFalse(Card.IsLow);
            float least = Card.Least(380f);
            Assert.LessOrEqual(least, 66f);
            Card.Draw(new Rect(0f, 0f, 380f, 82f));
            StringAssert.Contains("31/52", Card.Words);
            StringAssert.DoesNotContain("Match", Card.Words);
            StringAssert.Contains("left 14:57", Card.Words);
            Card.Draw(new Rect(0f, 0f, 380f, least));
            Assert.IsTrue(Card.IsLow);
            StringAssert.DoesNotContain("31/52", Card.Words);
            StringAssert.Contains("keep The Crossroads (B) for 120 s", Card.Words);
            StringAssert.Contains("14:57", Card.Words);
        }
    }

    public sealed class TacSimTargetCardTests : TacSimFightRightSeat
    {
        private TacSimFightTargetCard Card => Part<TacSimFightTargetCard>(TacSimFightPlace.Target);
        private TacSimContactList List => Part<TacSimContactList>(TacSimFightPlace.Contacts);

        [Test]
        public void AHostileThatWasReadHasItsFactsPartsAndChances()
        {
            Push(Biped());
            CollectionAssert.AreEqual(new[]
            {
                "BA Mk1 biped | hostile", "104 m · close · front · stands · damaged", "Head vital: mostly whole", "Torso vital: mostly whole", "Left arm: destroyed", "Right arm: badly damaged", "Left leg: damaged", "Right leg: mostly whole",
                "read 15 s ago", "seen just now", "Chance to hit · Cannon 95% · Laser 80% · Machine gun 60%", "one target only",
            }.Take(11), Lines(Card).Take(11));
            CollectionAssert.AreEqual(new[] { 3, 3, 0, 1, 2, 3 }, Card.StepsShown);
            Assert.AreEqual("[Space Fire] [G Volley] [N Scan] [Tab Next]", Lines(Card).Last());
            Assert.AreEqual(267f, Card.High(380f));
        }

        /// <summary>The fullest words of the facts stand where there is room. Here a letter is 8 wide, so the shorter ones do.</summary>
        [Test]
        public void TheFactsAreTheWordsOfTheServerAndNothingIsMadeUp()
        {
            string Facts(JsonNode frame) => TacSimFightParts.FactsOf(TacSimFightFrame.Read(frame)).First();
            Assert.AreEqual("104 m · close · front to you · stands · damaged", Facts(Biped()));
            Assert.AreEqual("104 m · close · left side to you · moves", Facts(Target(@"{ ""aspect"": ""left"", ""moving"": true, ""health"": null }")));
            Assert.AreEqual("104 m · beyond your gun's reach · rear to you · stands · intact", Facts(Target(@"{ ""band"": ""beyond"", ""aspect"": ""rear"", ""health"": ""intact"" }")));
            // Without guns every lock reads `beyond`, whatever its distance: then no word of it stands.
            Assert.AreEqual("104 m · front to you · stands · damaged", Facts(Target(@"{ ""band"": ""beyond"" }").With(@"{ ""weapons"": null }")));
            Assert.AreEqual("front to you", Facts(Target(@"{ ""range_m"": null, ""band"": null, ""moving"": null, ""health"": null }").With(@"{ ""lock_range_m"": null }")));
            Assert.AreEqual("104 m · close", Facts(Target(@"{ ""reads_dead"": true, ""health"": ""wreck"" }")));
        }

        [Test]
        public void TheReadingAgesWithoutAFrameAndTheSightOfItIsThatOfTheFrame()
        {
            Push(Biped());
            Tick(2f);
            StringAssert.Contains("read 17 s ago", Card.Words);
            StringAssert.Contains("seen just now", Card.Words);
            Tick(9f);
            StringAssert.Contains("read 26 s ago", Card.Words);
            StringAssert.Contains("seen just now", Card.Words, "it is seen again and again, and the server sends no frame for that");
            // The same frame again, as after a read order, is as old as it was.
            Push(Biped());
            StringAssert.Contains("read 26 s ago", Card.Words);
            Push(Target(@"{ ""age_ms"": 2400 }"));
            StringAssert.Contains("seen 2 s ago", Card.Words);
            Push(Target(@"{ ""age_ms"": 7000 }"));
            StringAssert.Contains("seen 3 s ago", Card.Words);
        }

        [Test]
        public void WithoutAReadingItSaysHowToGetOneAndStandsAtItsOwnHeight()
        {
            Push(Target(@"{ ""condition"": null, ""health"": null }"));
            StringAssert.Contains("No reading yet. Drive closer.", Card.Words);
            Assert.AreEqual(180f, Card.High(380f));
            CollectionAssert.IsEmpty(Card.StepsShown);
            StringAssert.Contains("Chance to hit", Card.Words);
        }

        private static string Chances(JsonNode frame)
        {
            var (read, guns, clock) = (TacSimFightFrame.Read(frame), new TacSimGunNow.Memory(), new TacSimFightClock());
            guns.Hear(read);
            clock.Hear(read, 0.0);
            return string.Join(" ", TacSimFightParts.Chances(read, guns.Slots.Select(id => TacSimGunNow.Of(id, read, clock, 0.0))).Select(one => $"{one.Gun}:{one.Chance ?? "far"}"));
        }

        [Test]
        public void TheChanceIsThatOfTheServerForAHostileLockAlone()
        {
            Assert.AreEqual("Cannon:95% Laser:80% Machine gun:60%", Chances(Biped()));
            foreach (string other in new[] { "own", "friend", "neutral", "unknown" }) Assert.IsEmpty(Chances(Target($@"{{ ""relation"": ""{other}"" }}")), other);
            Assert.IsEmpty(Chances(Target(@"{ ""reads_dead"": true }")));
            Assert.IsEmpty(Chances(Biped(@"{ ""lock"": null }")));
            // One that was not sent is left out, and never 0.
            var frame = Biped();
            frame["weapons"][1]["percent"] = JsonNode.Null;
            Assert.AreEqual("Cannon:95% Machine gun:60%", Chances(frame));
            frame["weapons"][2].With(@"{ ""percent"": null, ""range_band"": null, ""bands_cm"": [5000] }");
            Assert.AreEqual("Cannon:95% Machine gun:far", Chances(frame));
        }

        [Test]
        public void TwoGunsWithoutReachShareTheWordsForIt()
        {
            var frame = Biped();
            foreach (int at in new[] { 0, 2 }) frame["weapons"][at].With(@"{ ""percent"": null, ""range_band"": null, ""bands_cm"": [5000] }");
            Push(frame);
            StringAssert.Contains("Chance to hit · Laser 80% · out of reach: Cannon, Machine gun", Card.Words);
        }

        [Test]
        public void OneThatNobodyToldApartCanBeFiredAtWithOnePress()
        {
            Push(Biped(@"{ ""lock"": ""3333333333333333"", ""lock_range_m"": 196 }"));
            CollectionAssert.AreEqual(new[] { "X3 a contact | not told apart", TacSimFightWords.NotToldApart }, new[] { Lines(Card)[0], Lines(Card).First(line => line.StartsWith("Not told")) });
            Assert.AreEqual(1, Lines(Card).Count(line => line.Contains("not told apart")), "the side stands once");
            StringAssert.DoesNotContain("%", Card.Words);
            StringAssert.DoesNotContain("Scan it", Card.Words);
            Card.Fire.Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "fire" }, Sent);
        }

        [Test]
        public void AFriendAndAWreckAreLookedAtAndNeverFiredAt()
        {
            Push(Biped(@"{ ""lock"": ""2222222222222222"", ""lock_range_m"": 104 }"));
            StringAssert.Contains("RB line tank | friend", Card.Words);
            Assert.AreEqual(1, Lines(Card).Count(line => line == "RB is friendly. Nothing was fired."));
            Assert.AreEqual("[Space Fire] (off) [G Volley] (off) [N Scan] [Tab Next]", Lines(Card).Last());
            Card.Fire.Button.onClick.Invoke();
            Card.Volley.Button.onClick.Invoke();
            CollectionAssert.IsEmpty(Sent);
            Push(Target(@"{ ""reads_dead"": true, ""health"": ""wreck"" }"));
            StringAssert.Contains("BA Mk1 biped | wreck", Card.Words);
            StringAssert.Contains("BA is a wreck. Nothing was fired.", Card.Words);
            StringAssert.EndsWith("[Space Fire] (off) [G Volley] (off) [N Scan] (off) [Tab Next]", Card.Words);
        }

        [Test]
        public void ANeutralAsksOverTheRowAndTheOthersStayWhereTheyAre()
        {
            Push(Target(@"{ ""designator"": ""N1"", ""relation"": ""neutral"", ""condition"": null }").With(@"{ ""lock_designator"": ""N1"" }"));
            float row = Card.RowTop;
            var places = new[] { Card.Volley, Card.Scan, Card.Next }.Select(button => button.Root.anchoredPosition).ToList();
            Assert.AreEqual(TacSimKitKind.Normal, Card.Fire.Kind, "nothing goes out with this press");
            Card.Fire.Button.onClick.Invoke();
            Tick();
            CollectionAssert.IsEmpty(Sent);
            Assert.AreEqual((TacSimKitState.Armed, "Confirm"), (Card.Fire.State, Card.Fire.Says));
            StringAssert.Contains(TacSimFightWords.IsNeutral("N1"), Card.Words);
            StringAssert.Contains("[Confirm] [G Volley]", Card.Words);
            Assert.AreEqual(row, Card.RowTop);
            CollectionAssert.AreEqual(places, new[] { Card.Volley, Card.Scan, Card.Next }.Select(button => button.Root.anchoredPosition));
            // Any control that fires is the answer, and what was pressed second goes out.
            Card.Volley.Button.onClick.Invoke();
            Tick();
            CollectionAssert.AreEqual(new[] { "fire all" }, Sent);
            StringAssert.DoesNotContain("neutral. Nothing", Card.Words);
        }

        [Test]
        public void TheQuestionEndsAfterEightSeconds()
        {
            Push(Target(@"{ ""designator"": ""N1"", ""relation"": ""neutral"", ""condition"": null }").With(@"{ ""lock_designator"": ""N1"" }"));
            Card.Fire.Button.onClick.Invoke();
            Tick(8.1f);
            Tick();
            StringAssert.DoesNotContain("Confirm", Card.Words);
            Card.Volley.Button.onClick.Invoke();
            Tick();
            CollectionAssert.IsEmpty(Sent);
            Assert.AreEqual("Confirm", Card.Volley.Says);
        }

        [Test]
        public void TheMainGunSaysWhyItWaitsAndTheRowStandsStill()
        {
            Push(Biped(cannonMs: 5_120));
            StringAssert.Contains("Cannon ready in 5.1 s", Card.Words);
            Assert.AreEqual((TacSimKitState.Off, TacSimKitState.Rest), (Card.Fire.State, Card.Volley.State));
            Assert.AreNotEqual(TacSimKitKind.Leads, Card.Fire.Kind, "it is no brighter while it cannot fire");
            float row = Card.RowTop;
            Tick(5.2f);
            Tick();
            StringAssert.DoesNotContain("ready in", Card.Words);
            Assert.AreEqual((TacSimKitState.Rest, TacSimKitKind.Leads, row), (Card.Fire.State, Card.Fire.Kind, Card.RowTop));
        }

        /// <summary>The row stands at one height with parts and at one without, in every state.</summary>
        [Test]
        public void NoWordsMoveTheRow()
        {
            float RowOf(JsonNode frame)
            {
                Push(frame);
                return Card.RowTop;
            }
            var plain = new[] { Target(@"{ ""condition"": null }"), Target(@"{ ""relation"": ""neutral"" }"), Target(@"{ ""relation"": ""own"" }"), Target(@"{ ""relation"": ""unknown"" }"), Target(@"{ ""reads_dead"": true }"), Target(@"{ ""condition"": null }", Biped(@"{ ""power"": ""off"" }")) }.Select(RowOf).Distinct().ToList();
            Assert.AreEqual(1, plain.Count);
            var read = new[] { Biped(), Biped(cannonMs: 9_000), Biped(@"{ ""weapons"": null }"), Target(@"{ ""band"": ""beyond"", ""age_ms"": 2500 }") }.Select(RowOf).Distinct().ToList();
            Assert.AreEqual(1, read.Count);
        }

        [Test]
        public void WithoutALockTheWayToOneLeads()
        {
            Push(Biped(@"{ ""lock"": null, ""lock_range_m"": null }"));
            CollectionAssert.AreEqual(new[] { "No target", "[Tab Next]" }, Lines(Card));
            Assert.AreEqual((62f, TacSimKitKind.Leads), (Card.High(380f), Card.Next.Kind));
            Card.Next.Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "lock BA" }, Sent);
            Push(Biped(@"{ ""lock"": null, ""lock_range_m"": null, ""contacts"": [] }"));
            CollectionAssert.AreEqual(new[] { "No target" }, Lines(Card));
            Push(Biped(@"{ ""wreck"": true }"));
            CollectionAssert.AreEqual(new[] { "No target" }, Lines(Card), "a wreck has no sensors");
        }

        [Test]
        public void NextIsOffWithItsReasonWhereThereIsNoOther()
        {
            var frame = Biped();
            frame.With($@"{{ ""contacts"": [{frame["contacts"][0].ToJson()}] }}");
            Push(frame);
            StringAssert.Contains("one target only", Card.Words);
            StringAssert.EndsWith("[Tab Next] (off)", Card.Words);
        }

        [Test]
        public void EveryPressIsTheActOfTheFight()
        {
            Push(Biped());
            foreach (var button in new[] { Card.Fire, Card.Volley, Card.Scan, Card.Next }) button.Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "fire", "fire all", "scan BA" }, Sent.Take(3));
            StringAssert.StartsWith("lock X", Sent[3]);
        }

        /// <summary>The chance stands on this card, and in no other part of the column.</summary>
        [Test]
        public void NoOtherPartHasAChanceAndNothingIsCalledTheBest()
        {
            Push(ScreenPictures.Eleven());
            StringAssert.Contains("95%", Card.Words);
            foreach (var where in new[] { TacSimFightPlace.Contacts, TacSimFightPlace.Body })
            {
                StringAssert.DoesNotContain("%", Fight.PartOf(where).Words);
                StringAssert.DoesNotContain("hance", Fight.PartOf(where).Words);
            }
            foreach (var where in new[] { TacSimFightPlace.Match, TacSimFightPlace.Target, TacSimFightPlace.Contacts, TacSimFightPlace.Body })
                foreach (string word in new[] { " best", "she ", " her ", " he ", "weapon", "closest", "threat" }) StringAssert.DoesNotContain(word, Fight.PartOf(where).Words.ToLowerInvariant());
        }

        [Test]
        public void NoAmberIsInAnyPartOfAFight()
        {
            foreach (var frame in new[] { ScreenPictures.Eleven(), Biped(@"{ ""time_left_ms"": 50000 }"), Biped(@"{ ""lock"": null }"), FightFrames.Field })
            {
                Push(frame);
                foreach (var where in (TacSimFightPlace[])System.Enum.GetValues(typeof(TacSimFightPlace)))
                    foreach (var graphic in Fight.Into(where).GetComponentsInChildren<UnityEngine.UI.Graphic>(false))
                        Assert.IsFalse(graphic.color.Equals(TacSimPalette.Amber), $"{where} {graphic.name}");
            }
        }

        [Test]
        public void WithoutAConnectionNothingGoes()
        {
            Push(Biped());
            const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var ws = (MushWsClient)typeof(TacSimGameCoordinator).GetField("_ws", hidden).GetValue(Game);
            typeof(MushWsClient).GetProperty("State").SetValue(ws, MushWsConnectionState.Reconnecting);
            typeof(MushWsClient).GetField("_isConnected", hidden).SetValue(ws, false);
            typeof(MushWsClient).GetField("_hasAttemptedConnect", hidden).SetValue(ws, true);
            typeof(TacSimHudController).GetField("_boundWs", hidden).SetValue(Hud, ws);
            Tick();
            string read = Lines(Card).First(line => line.StartsWith("read "));
            Tick(5f);
            StringAssert.Contains(read, Card.Words, "the clocks stand");
            Assert.IsFalse(List.ButtonOf("3333333333333333").interactable);
            StringAssert.EndsWith("[Space Fire] (off) [G Volley] (off) [N Scan] (off) [Tab Next] (off)", Card.Words);
        }
    }

    public sealed class TacSimContactListTests : TacSimFightRightSeat
    {
        private TacSimContactList List => Part<TacSimContactList>(TacSimFightPlace.Contacts);

        [Test]
        public void TheLockStandsFirstThenBySideAndDistance()
        {
            Push(ScreenPictures.Eleven());
            CollectionAssert.AreEqual(new[] { "BA", "BN", "BC", "BK", "X3", "X4", "RD", "RE", "RK", "N1", "BD" }, List.RowWords.Select(row => row.Split(' ')[0]));
            StringAssert.StartsWith("Contacts · 11 on sensors\nlock, then by side and distance\n", List.Words);
            // Other chances move nothing.
            var turned = ScreenPictures.Eleven();
            int chance = 0;
            foreach (var one in turned["contacts"].AsArray()) one["odds"] = JsonNode.Parse($@"[{{ ""weapon"": ""cannon"", ""percent"": {chance += 9} }}]");
            var before = List.RowWords.ToList();
            Push(turned);
            CollectionAssert.AreEqual(before, List.RowWords);
        }

        [Test]
        public void ARowSaysWhatItIsAndWhereAndFromTwoSecondsOnWhenItWasSeen()
        {
            var frame = TacSimFightFrame.Read(ScreenPictures.Eleven());
            TacSimFightFrame.Contact One(string name) => TacSimContacts.Named(frame, name);
            Assert.AreEqual("line tank (laser) · hostile", TacSimContactList.What(One("BC")));
            Assert.AreEqual("not told apart", TacSimContactList.What(One("X3")));
            Assert.AreEqual("Mk1 scout car · wreck", TacSimContactList.What(One("BD")));
            Push(ScreenPictures.Eleven());
            foreach (string row in List.RowWords) Assert.IsTrue(new[] { "hostile", "not told apart", "friend", "neutral", "wreck" }.Any(row.Contains), $"the side is never cut: {row}");
            StringAssert.Contains("… · hostile", List.RowWords.Single(row => row.StartsWith("BK")), "the name of the machine is");
            string Far(string name, long? age)
            {
                var one = One(name);
                one.AgeMs = age;
                return TacSimContactList.Far(frame, one);
            }
            Assert.AreEqual("104 m · 045°", Far("BA", 100L), "the lock has the finer distance");
            Assert.AreEqual("320 m · seen 2 s ago", Far("BC", 2_400L));
            Assert.AreEqual("150 m · 030°", Far("RD", null));
            Push(Target(@"{ ""cell"": null, ""range_m"": null, ""bearing_deg"": null }").With(@"{ ""lock_range_m"": null }"));
            StringAssert.Contains("BA | ", List.RowWords[0], "one that nobody can place is on the list all the same");
        }

        [Test]
        public void AParkedMachineKeepsTheBearingsOfWhatItSeesAllTheTime()
        {
            // The sensors see it anew each second and the age starts again, so the whole seconds of it never change and the server sends nothing.
            var frame = ScreenPictures.Eleven().With(@"{ ""lock"": null }");
            foreach (var one in frame["contacts"].AsArray()) one["age_ms"] = JsonNode.FromLong(0);
            Push(frame);
            var rows = List.RowWords.ToList();
            StringAssert.DoesNotContain("seen", string.Join("\n", rows));
            Tick(10f);
            Tick();
            CollectionAssert.AreEqual(rows, List.RowWords);
        }

        [Test]
        public void APressLocksAlsoAFriendAndNeitherAWreckNorTheLock()
        {
            Push(ScreenPictures.Eleven());
            List.ButtonOf("c1").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "lock RD" }, Sent);
            List.ButtonOf("c4").onClick.Invoke();
            Assert.AreEqual("lock N1", Sent.Last(), "and a neutral with one press, without a rule that would fire");
            Sent.Clear();
            Assert.IsFalse(List.ButtonOf("c6").interactable || List.ButtonOf("1111111111111111").interactable);
            List.ButtonOf("c6").onClick.Invoke();
            List.ButtonOf("1111111111111111").onClick.Invoke();
            CollectionAssert.IsEmpty(Sent);
        }

        /// <summary>The recorded tank has a rule that fires at whatever is locked.</summary>
        [Test]
        public void WhereARuleWouldFireTheRowAsksFirst()
        {
            Push(FightFrames.Tank);
            List.ButtonOf("2222222222222222").onClick.Invoke();
            Tick();
            CollectionAssert.IsEmpty(Sent);
            Assert.AreEqual("Confirm", List.ConfirmOf("2222222222222222").Says);
            Assert.AreEqual(TacSimFightWords.RuleWouldFire("RB"), Fight.Asks);
            List.ConfirmOf("2222222222222222").Button.onClick.Invoke();
            Tick();
            CollectionAssert.AreEqual(new[] { "lock RB" }, Sent);
            Assert.IsNull(List.ConfirmOf("2222222222222222"));
            // A hostile one never asks.
            Sent.Clear();
            List.ButtonOf("3333333333333333").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "lock X3" }, Sent);
        }

        /// <summary>A press goes to whom the mouse went down on, also when the row is used for another one by then.</summary>
        [Test]
        public void ARowThatChangedItsContactUnderTheMouseTakesNoPress()
        {
            Push(Biped());
            var button = List.ButtonOf("3333333333333333");
            var touch = button.GetComponent<TacSimLogTouch>();
            touch.OnPointerEnter(null);
            touch.OnPointerDown(null);
            var other = Biped();
            foreach (var one in other["contacts"].AsArray().Where(one => one.Str("id") == "3333333333333333")) one.With(@"{ ""id"": ""new"", ""designator"": ""X9"" }");
            Push(other);
            Assert.AreSame(button, List.ButtonOf("new"));
            button.onClick.Invoke();
            CollectionAssert.IsEmpty(Sent);
            button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "lock X9" }, Sent);
        }

        [Test]
        public void TheNameCanChangeAndTheRowStays()
        {
            Push(Biped());
            var button = List.ButtonOf("3333333333333333");
            var told = Biped();
            foreach (var one in told["contacts"].AsArray().Where(one => one.Str("id") == "3333333333333333")) one.With(@"{ ""designator"": ""BK"", ""relation"": ""hostile"" }");
            Push(told);
            Assert.AreSame(button, List.ButtonOf("3333333333333333"));
            button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "lock BK" }, Sent, "the line has the name of now");
        }

        [Test]
        public void TheRowAndTheMarkOnTheMapLightUpTogetherAndOneFromTheMapComesIntoSight()
        {
            Push(ScreenPictures.Eleven());
            List.PointForTests("c1", true);
            Assert.AreEqual("c1", Fight.PointedAt);
            Assert.AreNotEqual(List.FillOf("c2"), List.FillOf("c1"));
            List.PointForTests("c1", false);
            Assert.IsNull(Fight.PointedAt);
            Assert.AreEqual(0f, List.Down);
            Fight.Point("c6");
            Assert.Greater(List.Down, 0f);
        }

        [Test]
        public void WithoutContactsItSaysHowFarTheMachineSees()
        {
            Push(Biped(@"{ ""contacts"": [], ""lock"": null }"));
            CollectionAssert.AreEqual(new[] { "Contacts", "Nothing on sensors. Sight 450 m" }, Lines(List));
            Push(Biped(@"{ ""contacts"": [], ""lock"": null, ""sight_m"": 0 }"));
            StringAssert.Contains("Nothing on sensors. No sight", List.Words);
            Push(Biped(@"{ ""contacts"": [], ""lock"": null, ""sight_m"": null }"));
            StringAssert.EndsWith("Nothing on sensors.", List.Words);
            Push(Biped(@"{ ""wreck"": true }"));
            CollectionAssert.AreEqual(new[] { "Contacts", "A wreck has no sensors." }, Lines(List));
        }
    }

    public sealed class TacSimBodyCardTests : TacSimFightRightSeat
    {
        private TacSimBodyCard Card => Part<TacSimBodyCard>(TacSimFightPlace.Body);

        private static TacSimFightFrame.Part One(string json) => TacSimFightFrame.Read(FightFrames.Tank.With($@"{{ ""sections"": [{json}] }}")).Parts[0];

        [Test]
        public void EachPartHasItsWeakestPlateByNameAndWhatIsInsideOnceItIsNotWhole()
        {
            Push(Biped());
            CollectionAssert.AreEqual(new[] { "Your body", "Head: front 170 of 170", "Torso: front 520 of 520", "Left arm: front 230 of 230", "Right arm: front 230 of 230", "Left leg: front 300 of 300", "Right leg: front 300 of 300", "Mind and rules" }, Lines(Card).Take(8));
            var hurt = One(@"{ ""id"": ""torso"", ""condition"": ""damaged"", ""internals"": 140, ""internals_max"": 300, ""facets"": [{ ""id"": ""front"", ""armor"": 169, ""armor_max"": 520 }, { ""id"": ""rear"", ""armor"": 40, ""armor_max"": 250 }] }");
            Assert.AreEqual(("rear 40 of 250", "inside 140 of 300"), (TacSimFightParts.PlateWords(hurt), TacSimFightParts.HurtInside(hurt)));
            Assert.AreEqual(0.16f, TacSimFightParts.BarOf(hurt).Value, 0.001f);
        }

        /// <summary>The front of an arm can be shot away while the arm is there.</summary>
        [Test]
        public void GoneIsOnlyAPartThatTheServerCallsDestroyed()
        {
            var bare = One(@"{ ""id"": ""left_arm"", ""condition"": ""damaged"", ""internals"": 90, ""internals_max"": 130, ""facets"": [{ ""id"": ""front"", ""armor"": 0, ""armor_max"": 230 }] }");
            Assert.AreEqual(("no front armor", "inside 90 of 130"), (TacSimFightParts.PlateWords(bare), TacSimFightParts.HurtInside(bare)));
            var gone = One(@"{ ""id"": ""left_arm"", ""condition"": ""destroyed"", ""internals"": 0, ""internals_max"": 130, ""facets"": [{ ""id"": ""front"", ""armor"": 0, ""armor_max"": 230 }] }");
            Assert.AreEqual(("gone", (string)null), (TacSimFightParts.PlateWords(gone), TacSimFightParts.HurtInside(gone)));
        }

        [Test]
        public void ATankHasItsTracksAndAnEngineWithoutAPlate()
        {
            Push(FightFrames.Tank);
            CollectionAssert.AreEqual(new[] { "Your body", "Hull: front 55 of 80", "Turret: top 18 of 20", "! Left track: armor 4 of 24, inside 6 of 24", "! Right track: gone", "Engine: inside 40 of 40" }, Lines(Card).Take(6));
        }

        /// <summary>A part that has nothing inside reads nothing of it, and never 100 of 100.</summary>
        [Test]
        public void WhatNobodyToldIsNotThere()
        {
            var part = One(@"{ ""id"": ""body"", ""condition"": ""intact"", ""internals"": null, ""internals_max"": null, ""facets"": [{ ""id"": ""front"", ""armor"": 10, ""armor_max"": 20 }] }");
            Assert.AreEqual(("front 10 of 20", (string)null), (TacSimFightParts.PlateWords(part), TacSimFightParts.HurtInside(part)));
            var nothing = One(@"{ ""id"": ""body"", ""condition"": ""intact"", ""internals"": null, ""facets"": [] }");
            Assert.AreEqual(("unknown", (float?)null), (TacSimFightParts.PlateWords(nothing), TacSimFightParts.BarOf(nothing)));
            Push(FightFrames.Tank.With(@"{ ""sections"": [] }"));
            CollectionAssert.AreEqual(new[] { "Your body", "unknown" }, Lines(Card).Take(2));
        }

        [Test]
        public void ThePartsStandInOneOrderWhateverIsHurt()
        {
            var ids = new[] { "engine", "cargo", "right_wheels", "left_arm", "turret", "cab", "torso", "right_leg", "head", "left_wheels", "right_arm", "left_leg" };
            CollectionAssert.AreEqual(new[] { "head", "torso", "turret", "left_arm", "right_arm", "left_leg", "right_leg", "left_wheels", "right_wheels", "engine", "cab", "cargo" }, TacSimFightParts.Ordered(ids, id => id));
        }

        [Test]
        public void ItsFootOpensTheDrawerWithTheMindAndTheRules()
        {
            Fight.BodyIsOpen = true;
            Push(FightFrames.Hold);
            StringAssert.Contains("Mind and rules\nLine · 2 rules", Card.Words);
            Fight.Into(TacSimFightPlace.Body).GetComponentsInChildren<UnityEngine.UI.Button>(true).Single(button => button.name == TacSimBodyCard.MindName).onClick.Invoke();
            Assert.IsTrue(Fight.DrawerIsOpen);
            string Says(string change) => TacSimBodyCard.MindWords(TacSimFightFrame.Read(FightFrames.Hold.With(change)));
            Assert.AreEqual("2 rules", Says(@"{ ""mind"": null }"));
            Assert.AreEqual("no rules", Says(@"{ ""mind"": null, ""rules"": [] }"));
            Assert.AreEqual("built-in mind · 2 rules", Says(@"{ ""mind"": { ""off"": true, ""class"": ""I"", ""active"": 0, ""profiles"": [""Line""] } }"));
        }

        [Test]
        public void WithoutRoomItIsOneLineWithTheWorstPartAndAPressOpensIt()
        {
            Push(ScreenPictures.Eleven());
            Assert.IsTrue(Card.IsFolded);
            CollectionAssert.AreEqual(new[] { "Your body", "left arm gone" }, Lines(Card));
            var fold = Fight.Into(TacSimFightPlace.Body).GetComponentsInChildren<UnityEngine.UI.Button>(true).Single(button => button.name == TacSimBodyCard.FoldName);
            fold.onClick.Invoke();
            Tick();
            Assert.IsFalse(Card.IsFolded);
            StringAssert.Contains("Mind and rules", Card.Words);
            // The column has no room for it, so its foot comes into sight: nothing opens below the edge.
            var content = Fight.Into(TacSimFightPlace.Body);
            Assert.Greater(content.sizeDelta.y, 756f);
            Assert.AreEqual(content.sizeDelta.y - 756f, content.anchoredPosition.y, 0.01f);
            fold.onClick.Invoke();
            Tick();
            Assert.IsTrue(Card.IsFolded);
            string Worst(string change) => TacSimFightParts.Worst(TacSimFightFrame.Read(Biped(change)));
            Assert.AreEqual("all whole", Worst("{}"));
            Assert.IsNull(Worst(@"{ ""sections"": [] }"));
            Assert.AreEqual("left track: armor 4 of 24, inside 6 of 24", TacSimFightParts.Worst(TacSimFightFrame.Read(FightFrames.Tank.With($@"{{ ""sections"": [{FightFrames.Tank["sections"][2].ToJson()}] }}"))));
        }

        /// <summary>A leader with six slots, a target with a reading and eleven contacts: nothing lies outside of the column, and three contacts are in sight.</summary>
        [Test]
        public void TheFullestColumnFits()
        {
            Push(ScreenPictures.Eleven(), hasGround: true);
            var squad = Part<TacSimSquadCard>(TacSimFightPlace.Squad);
            Assert.Greater(squad.High(380f), 0f);
            var cards = new ITacSimGroundCard[] { Part<TacSimMatchCard>(TacSimFightPlace.Match), Part<TacSimFightTargetCard>(TacSimFightPlace.Target), Part<TacSimContactList>(TacSimFightPlace.Contacts), Card };
            // The card of a detachment of six is the highest that there is.
            Assert.LessOrEqual(cards.Sum(card => card.Least(380f)) + 224f + 4f * 8f, 756f);
        }
    }
}
#endif
