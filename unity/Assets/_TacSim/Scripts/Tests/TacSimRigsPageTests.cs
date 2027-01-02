using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Arena;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The page `Rigs` of the dossier: the rigs of the player by ship and by place, their leases, the way to the bay, and the machine of a fight.</summary>
    [TestFixture]
    internal sealed class TacSimRigsPageTests
    {
        private static readonly List<string> Sent = new List<string>();

        /// <summary>A picture of the page as a whole client.</summary>
        /// <param name="change">What the recorded server has differently.</param>
        internal static void With(string id, Action<ScreenStage> check, Action<ScreenStage> change = null)
        {
            var picture = ScreenPictures.All.Single(one => one.Id == id);
            using var stage = new ScreenStage(new ScreenPicture { Id = id, Room = picture.Room, At = picture.At, Words = picture.Words, Before = on => { picture.Before(on); change?.Invoke(on); } });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var go in picture.Go)
            {
                go(stage);
                Settle(stage);
            }
            Sent.Clear();
            stage.Game.OnCommandDispatched += Sent.Add;
            check(stage);
        }

        internal static void Settle(ScreenStage stage)
        {
            stage.Pass(ScreenStage.SettleMs);
            Frame(stage);
        }

        private static void Frame(ScreenStage stage)
        {
            ((RectTransform)stage.Hud.Dossier.Frame.Root.transform.parent).sizeDelta = new Vector2(1600f, 900f);
            typeof(TacSimHudController).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(stage.Hud, null);
        }

        private static string Words(ScreenStage stage) => stage.Hud.RigsPage.Words;
        private static JsonNode RigsOn(ScreenStage stage) => stage.Server.Frames["port.operations"]["rigs"];
        private static JsonNode Recorded() => RecordedPortServer.Sample("port_operations.json");
        private static TacSimKitButton Way(ScreenStage stage) => stage.Hud.Dossier.ButtonOf(TacSimRigsPage.BayId);

        /// <summary>The groups as a player reads them: a line for each ship and for each card.</summary>
        private static string Read(JsonNode frame, double passed = 0d, bool termEnded = false) => string.Join("\n", TacSimRigsRows.GroupsOf(frame["rigs"], frame, passed, termEnded).SelectMany(group =>
            new[] { $"[{group.Ship}] {group.Places}".Trim() }.Concat(group.Cards.Select(card => string.Join(" | ", new[] { card.Place, card.Mark, card.Beside }.Concat(card.Gauges.Select(gauge => $"{gauge.Name} {gauge.Figure ?? "?"}"))
                .Concat(card.Rows.Select(row => $"{row.Name}: {row.Words} {row.Quiet}".Trim())).Append(card.Warns ? $"! {card.Note}" : card.Note).Where(words => !string.IsNullOrEmpty(words)))))));

        /// <summary>The recorded rig with these fields changed, as its card reads.</summary>
        private static string Card(string fields, double passed = 0d, bool termEnded = false)
        {
            var frame = Recorded();
            ScreenPictures.Puts(frame["rigs"]["rows"][0], fields);
            return Read(frame, passed, termEnded).Split('\n')[1];
        }

        // ---- What a card says ---------------------------------------------------------------------------------------------------

        [Test]
        public void TheRecordedRigHasItsPlaceItsChargeAndItsLease() => Assert.AreEqual(
            "[Salt Moth] a bay with 2 places\nPlace 1 of 2 | OWP-TV-01 | on the ground at the stern ramp on Ahuna Flank | Charge 100% | Hopper 0 of 12 t | Posture with nobody at its controls: Return | Lease: 1,400 cr with a deposit of 5,000 cr | Runs out in: 6 d 23 h (167 game days)\nPlace 2 of 2 | empty",
            Read(Recorded()));

        [TestCase(@"{""past_term"":true,""terms_due"":1,""owed_minor"":280000,""remaining_term_ic_secs"":0}", "! Past its term: you owe 2,800 cr at your next lease or return.")]
        [TestCase(@"{""past_term"":true,""owed_minor"":null}", "! Past its term: you owe an unknown sum at your next lease or return.")]
        [TestCase(@"{""status"":""forfeit""}", "Its deposit is forfeit: hand it back.")]
        [TestCase(@"{""lease_ended"":true,""status"":""active""}", "Its lease has ended: hand it back.")]
        public void ALeaseThatIsOverSaysWhatToDo_AndOnlyTheOneThatCostsTheDepositHasTheSign(string fields, string note)
        {
            string card = Card(fields);
            StringAssert.EndsWith($"| {note}", card);
            StringAssert.DoesNotContain("Runs out in", card);
        }

        [Test]
        public void ARigByTitleHasNoLeaseAndNoPrice() => StringAssert.EndsWith("Return | Lease: yours by title, no lease",
            Card(@"{""standing"":""title"",""status"":null,""lease_ended"":null,""past_term"":null,""fee_minor"":null,""deposit_minor"":null,""remaining_term_ic_secs"":null}"));

        [Test]
        public void WhatNobodyToldIsUnknown_AndNeverNothing()
        {
            StringAssert.Contains("where it is, is unknown | Charge ? | Hopper ? | Posture with nobody at its controls: Guard", Card(@"{""where"":null,""charge_pct"":null,""hopper_kg"":null,""hopper_capacity_kg"":null,""posture"":""guard""}"));
            StringAssert.Contains("Charge 100% | Hopper ? | Posture with nobody at its controls: unknown", Card(@"{""hopper_kg"":null,""posture"":null}"));
            StringAssert.Contains("Hopper 3.5 t", Card(@"{""hopper_kg"":3500,""hopper_capacity_kg"":null}"));
            StringAssert.Contains("Runs out in: unknown", Card(@"{""remaining_term_ic_secs"":null}"));
            StringAssert.Contains("Runs out in: unknown", Card(@"{""past_term"":null}"));
            StringAssert.Contains("Lease: unknown with a deposit of unknown", Card(@"{""fee_minor"":null,""deposit_minor"":null}"));
        }

        [Test]
        public void ARigWithoutAHopperHasNoBarForIt_AndOneThatIsGoneHasNone()
        {
            StringAssert.DoesNotContain("Hopper", Card(@"{""hopper_kg"":0,""hopper_capacity_kg"":0}"));
            string gone = Card(@"{""where"":null,""charge_pct"":null,""hopper_kg"":null,""hopper_capacity_kg"":null,""posture"":null,""status"":""forfeit""}");
            Assert.AreEqual("Place 1 of 2 | OWP-TV-01 | Lease: 1,400 cr with a deposit of 5,000 cr | Its deposit is forfeit: hand it back.", gone);
        }

        [Test]
        public void TheTimeGoesOnByItself_AndStopsAtItsEnd()
        {
            StringAssert.EndsWith("Runs out in: 1 h 00 min (1 game day)", Card(@"{""remaining_term_ic_secs"":172800}", passed: 3600d));
            StringAssert.EndsWith("Runs out in: at any moment now", Card(@"{""remaining_term_ic_secs"":172800}", passed: 9000d));
        }

        // ---- Places and ships -----------------------------------------------------------------------------------------------------

        [TestCase(@"{""holder"":""other"",""mark"":""OWP-TV-09""}", "Place 2 of 2 | OWP-TV-09 | taken")]
        [TestCase(@"{""holder"":""unlisted"",""mark"":""OWP-TV-09""}", "Place 2 of 2 | OWP-TV-09 | no lease names it")]
        [TestCase(@"{""holder"":""lent"",""mark"":""OWP-TV-09""}", "Place 2 of 2 | OWP-TV-09 | unknown")]
        [TestCase(@"{""holder"":""own"",""mark"":""OWP-TV-09"",""tv_id"":""#999""}", "Place 2 of 2 | OWP-TV-09 | yours")]
        [TestCase(@"{""slot"":3}", "Place 3 | empty")]
        public void EachOtherPlaceSaysWhoseItIs(string slot, string line)
        {
            var frame = Recorded();
            ScreenPictures.Puts(frame["rigs"]["bay"]["slots"][1], slot);
            StringAssert.EndsWith($"\n{line}", Read(frame));
        }

        [Test]
        public void RigsOfSeveralShipsStandByShip_AndTheOneOfTheBayIsFirst()
        {
            var frame = Recorded();
            foreach (string more in new[] { @"{""tv_id"":""#790"",""mark"":""OWP-TV-03"",""hull_id"":""#500"",""hull_name"":""Long Haul""}", @"{""tv_id"":""#791"",""mark"":""OWP-TV-04"",""hull_id"":""#501"",""hull_name"":""Ash Runner"",""slot"":2}", @"{""tv_id"":""#792"",""mark"":""OWP-TV-05"",""hull_id"":""#501"",""hull_name"":""Ash Runner""}" })
                frame["rigs"]["rows"].Add(ScreenPictures.RestRig(frame["rigs"], more));
            var groups = TacSimRigsRows.GroupsOf(frame["rigs"], frame, 0d, false);
            CollectionAssert.AreEqual(new[] { "Salt Moth: OWP-TV-01 at Place 1 of 2,  at Place 2 of 2", "Ash Runner: OWP-TV-05 at Place 1, OWP-TV-04 at Place 2", "Long Haul: OWP-TV-03 at Place 1" },
                groups.Select(group => $"{group.Ship}: {string.Join(", ", group.Cards.Select(card => $"{card.Mark} at {card.Place}"))}"));
        }

        /// <summary>The number of a place counts within one ship, so a rig is found by its id.</summary>
        [Test]
        public void ARigInTheSamePlaceOfAnotherShipIsNotTakenForIt()
        {
            var frame = Recorded();
            var rows = JsonNode.NewArray();
            rows.Add(ScreenPictures.RestRig(frame["rigs"], @"{""tv_id"":""#790"",""mark"":""OWP-TV-03"",""hull_id"":""#500"",""hull_name"":""Long Haul""}"));
            rows.Add(frame["rigs"]["rows"][0]);
            frame["rigs"]["rows"] = rows;
            StringAssert.StartsWith("[Salt Moth] a bay with 2 places\nPlace 1 of 2 | OWP-TV-01 |", Read(frame));
            StringAssert.Contains("\n[Long Haul]\nPlace 1 | OWP-TV-03 |", Read(frame));
        }

        [Test]
        public void ARigOfTheBayShipOnNoPlaceStandsWithoutANumber()
        {
            var frame = Recorded();
            frame["rigs"]["rows"].Add(ScreenPictures.RestRig(frame["rigs"], @"{""tv_id"":""#790"",""mark"":""OWP-TV-03"",""status"":""forfeit""}"));
            StringAssert.Contains("\nPlace 2 of 2 | empty\nOWP-TV-03 | ", Read(frame));
        }

        [Test]
        public void OnThePageTwoShipsHaveAHeadEach() => With("rigs-past-term", stage =>
        {
            string words = Words(stage);
            foreach (string line in new[] { "Salt Moth", "a bay with 2 places", "Long Haul", "yours by title, no lease", "no lease names it", "Past its term: you owe 1,400 cr at your next lease or return." }) StringAssert.Contains(line, words);
            StringAssert.DoesNotContain("taken", words);
            Assert.AreEqual(1, Signs(stage));
        });

        [Test]
        public void OneShipHasNoHeadOfItsOwn() => With("rigs-two", stage =>
        {
            StringAssert.Contains("a bay with 2 places on the Salt Moth", Words(stage));
            Assert.AreEqual(0, Signs(stage));
            Assert.AreEqual(3, Meters(stage).Length, "the escort has no hopper");
        });

        private static int Signs(ScreenStage stage) => stage.Hud.RigsPage.View.GetComponentsInChildren<RectTransform>(true).Count(one => one.name == TacSimKitAlert.Name && one.gameObject.activeInHierarchy);
        private static RectTransform[] Meters(ScreenStage stage) => stage.Hud.RigsPage.View.GetComponentsInChildren<RectTransform>(true).Where(one => one.name == TacSimKitMeter.Name && one.gameObject.activeInHierarchy).ToArray();

        // ---- Without a rig, without a bay -------------------------------------------------------------------------------------------

        [Test]
        public void WithoutARigTheLeastPriceStandsThere_AndNoDesign() => With("rigs-none", stage =>
        {
            string words = Words(stage);
            StringAssert.Contains("You have no rig. A lease costs from 1,400 cr for 7 days (168 game days), with a deposit.", words);
            Assert.AreEqual(2, Regex.Matches(words, "empty").Count);
            Assert.IsFalse(Regex.IsMatch(words, "escort|tender|wrecker|prospector|best|cheap", RegexOptions.IgnoreCase), words);
        });

        [TestCase(@"{""lease_offers"":null}")]
        [TestCase(@"{""lease_offers"":[]}")]
        [TestCase(@"{""lease_offers"":[{""fee_minor"":140000,""term_ic_days"":168},{""fee_minor"":null,""term_ic_days"":168}]}")]
        public void WithoutThePriceOfEachOfferNobodyKnowsTheLeast(string fields)
        {
            var rigs = Recorded()["rigs"];
            ScreenPictures.Puts(rigs, fields);
            Assert.AreEqual(TacSimRigsRows.NoPrice, TacSimRigsRows.PriceOf(rigs));
        }

        [Test]
        public void WithoutABayTheServerSaysWhy_Whole() => With("rigs-no-bay", stage =>
        {
            StringAssert.Contains(ScreenPictures.RestNoBay, Words(stage));
            StringAssert.DoesNotContain("Place", Words(stage));
        });

        [Test]
        public void AListThatIsNotWholeIsNeverCalledEmpty()
        {
            string Lines(string fields)
            {
                var frame = Recorded();
                ScreenPictures.Puts(frame["rigs"], fields);
                return string.Join("\n", TacSimRigsRows.LinesOf(frame["rigs"], frame));
            }
            Assert.AreEqual(string.Empty, Lines("{}"));
            Assert.AreEqual("A record cannot be read, so there can be more.", Lines(@"{""rows"":[],""record_unreadable"":true}"));
            Assert.AreEqual(TacSimFeedWords.UnknownList, Lines(@"{""rows"":null}"));
            Assert.AreEqual("4 more not shown.", Lines(@"{""total"":5,""truncated"":true}"));
            Assert.AreEqual(TacSimRigsRows.NoBay, Lines(@"{""bay"":null,""bay_blocked_text"":null}"));
        }

        [Test]
        public void BeforeTheAnswerNothingIsSaidOfAnyRig() => With("rigs-none", stage =>
        {
            StringAssert.Contains("Loading...", Words(stage));
            foreach (string claim in new[] { TacSimRigsRows.NoRig, TacSimRigsRows.NoBay, TacSimRigsPage.AtTheBay }) StringAssert.DoesNotContain(claim, Words(stage));
        }, stage => stage.Server.Frames.Remove("port.operations"));

        [Test]
        public void AnOldAnswerIsPalerAndSaysSoOnce() => With("rigs-two", stage =>
        {
            CanvasGroup Fade() => stage.Hud.RigsPage.View.GetComponentsInChildren<CanvasGroup>(true).Single();
            Assert.AreEqual(1f, Fade().alpha);
            stage.Server.Refusal = "Too many requests.";
            stage.Server.Change("port.operations/rigs");
            Settle(stage);
            stage.Hud.Dossier.Draw();
            Assert.AreEqual(1, Regex.Matches(Words(stage), @"This may be out of date\. Too many requests\.").Count);
            Assert.AreEqual(TacSimKitRows.OldAlpha, Fade().alpha);
            StringAssert.Contains("OWP-TV-01", Words(stage));
        });

        // ---- The end of a term -------------------------------------------------------------------------------------------------------

        [TestCase(false, TacSimRigsRows.TermHasEnded)]
        [TestCase(true, TacSimRigsRows.OneMoreHasEnded)]
        public void ATermThatEndsWhileThePageIsOpenIsSaidAtOnce_AndOfThatRigAlone(bool isPast, string line) => With("rigs-two", stage =>
        {
            StringAssert.DoesNotContain("has ended", Words(stage));
            double left = TacSimSquadFeeds.NextTermEnd(stage.Hud.Dossier.State.Rigs).Value;
            for (int i = 0; i < Mathf.CeilToInt((float)left - 0.5f); i++) ScreenStage.AMoment();
            stage.Hud.FollowPortFeeds(stage.Server.Client.PortFeeds);
            Assert.IsTrue(stage.Hud.RigTermEnded);
            StringAssert.Contains(line, Words(stage));
            Assert.AreEqual(1, Regex.Matches(Words(stage), "ended").Count);
            Assert.AreEqual(1, Signs(stage));
            StringAssert.Contains("Runs out in", Words(stage), "the other one still runs");
        }, stage =>
        {
            long now = stage.Server.Frames["port.operations"].Long("now_ic"), day = 86_400L;
            ScreenPictures.Puts(RigsOn(stage)["rows"][0], isPast
                ? $@"{{""past_term"":true,""terms_due"":1,""terms_paid"":1,""owed_minor"":140000,""leased_at_ic"":{now + 7200 - 2 * day},""term_ends_ic"":{now + 7200 - day},""remaining_term_ic_secs"":0}}"
                : $@"{{""term_ends_ic"":{now + 7200},""remaining_term_ic_secs"":7200}}");
            ScreenPictures.Puts(RigsOn(stage)["rows"][1], $@"{{""term_ends_ic"":{now + 1_900_000},""remaining_term_ic_secs"":1900000}}");
        });

        // ---- The way to the bay ------------------------------------------------------------------------------------------------------

        private static MushRoomView Room(string tacsim) => MushProtocol.ParseRoomView(JsonNode.Parse($@"{{""id"":""#201"",""name"":""Somewhere"",""exits"":[],""contents"":[],""ambient"":{{""tacsim"":{tacsim}}}}}"));

        [TestCase(@"{""mode"":""interior"",""hull_id"":""#411"",""room"":""bridge""}", false, "action:goto_bay")]
        [TestCase(@"{""mode"":""interior"",""hull_id"":""411"",""room"":""engineering""}", false, "action:goto_bay")]
        [TestCase(@"{""mode"":""interior"",""hull_id"":""#411"",""room"":""hold""}", false, "+tv/bay in")]
        [TestCase(@"{""mode"":""interior"",""hull_id"":""#411"",""room"":""bay""}", false, null)]
        [TestCase(@"{""mode"":""interior"",""hull_id"":""#500"",""room"":""hold""}", false, null)]
        [TestCase(@"{""mode"":""interior"",""hull_id"":""#411"",""room"":""engineering"",""in_pod"":true}", false, null)]
        [TestCase(@"{""mode"":""interior"",""hull_id"":""#411"",""room"":""bridge""}", true, null)]
        [TestCase(@"{""mode"":""berth_gallery"",""hull_id"":""#411""}", false, null)]
        public void OnlyAboardTheShipOfTheBayIsThereAWay(string room, bool isHeld, string line)
        {
            var rigs = Recorded()["rigs"];
            Assert.AreEqual(line, TacSimRigsRows.WayToBay(rigs, Room(room), isHeld));
            rigs["bay"] = JsonNode.Null;
            Assert.IsNull(TacSimRigsRows.WayToBay(rigs, Room(room), isHeld));
            Assert.IsNull(TacSimRigsRows.WayToBay(rigs, null, isHeld));
        }

        [TestCase("bridge", "action:goto_bay")]
        [TestCase("hold", "+tv/bay in")]
        public void ThePressClosesTheWindowAndGoes(string room, string line) => With("rigs-two", stage =>
        {
            StringAssert.DoesNotContain(TacSimRigsPage.AtTheBay, Words(stage));
            var went = new List<(string, bool)>();
            stage.Hud.OnCommandSubmitted += command => went.Add((command, stage.Hud.IsDossierOpen));
            ScreenStage.AMoment();
            Way(stage).Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { (line, false) }, went);
        }, stage => stage.Parts["rooms"]["bridge"]["ambient"]["tacsim"]["room"] = JsonNode.FromString(room));

        [Test]
        public void AshoreOneLineStandsInPlaceOfTheButton() => With("rigs-none", stage =>
        {
            Assert.IsNull(Way(stage));
            StringAssert.Contains(TacSimRigsPage.AtTheBay, Words(stage));
        });

        [Test]
        public void InAnEncounterThereIsNoWay() => With("rigs-two", stage =>
        {
            Assert.IsNotNull(Way(stage));
            stage.Push("space.cockpit", ScreenStage.Fixture("space/space_cockpit.json"));
            stage.Pass(100);
            stage.Hud.Dossier.Draw();
            Assert.IsNull(Way(stage));
        });

        [Test]
        public void WithoutAConnectionTheWayIsOff() => With("rigs-two", stage =>
        {
            stage.SetConnection(MushWsConnectionState.Reconnecting, 5.0);
            stage.Hud.Dossier.Draw();
            Assert.IsFalse(Way(stage).Button.interactable);
            StringAssert.Contains(stage.Hud.WhyNothingGoes, stage.Hud.Dossier.Words);
        });

        [Test]
        public void TheSimulatorOpensOverTheWindow_AndNothingIsSentByThat() => With("rigs-none", stage =>
        {
            var link = stage.Hud.RigsPage.View.parent.GetComponentsInChildren<Button>(true).First(one => one.name == TacSimPagePen.LinkName && one.gameObject.activeInHierarchy);
            Assert.AreEqual(TacSimRigsPage.ToSimulator, link.GetComponentInChildren<Text>().text);
            link.onClick.Invoke();
            Frame(stage);
            Assert.IsTrue(stage.Hud.Overlays.IsArenaLobbyModalOpen && stage.Hud.Dossier.IsOpen && !stage.Hud.Dossier.IsSeen);
            stage.Hud.WindowStack.CloseTop();
            Frame(stage);
            Assert.IsTrue(stage.Hud.Dossier.IsSeen, "Esc leads back");
        });

        // ---- The machine of a fight ---------------------------------------------------------------------------------------------------

        [Test]
        public void InAMatchTheGunsAndTheHeatStandOnTop_AndNothingElseOfTheFight() => With("sheet-ground", stage =>
        {
            string words = Words(stage);
            foreach (string line in new[] { "RA · line tank", "Cannon", "14 of 20 rounds", "Machine gun", "380 of 500 rounds", "Heat", "40 of 100", "OWP-TV-01" }) StringAssert.Contains(line, words);
            Assert.Less(words.IndexOf("RA · line tank", StringComparison.Ordinal), words.IndexOf("OWP-TV-01", StringComparison.Ordinal));
            StringAssert.Contains(TacSimRigsPage.AtTheBay, words);
            var acts = stage.Hud.RigsPage.View.parent.GetComponentsInChildren<TacSimKitTouch>(true).Where(one => one.gameObject.activeInHierarchy).ToList();
            CollectionAssert.IsEmpty(acts, "the page has no act of a fight");
        });

        [Test]
        public void ThePageFollowsTheFightByItself() => With("sheet-ground", stage =>
        {
            var next = ScreenStage.Fixture("cockpit/cockpit_frame.json");
            next["weapons"][0]["rounds"] = JsonNode.FromLong(13);
            stage.Push("arena.cockpit", next);
            stage.Pass(50);
            ScreenStage.AMoment();
            stage.Hud.RigsPage.Follow();
            StringAssert.Contains("13 of 20 rounds", Words(stage));
        });

        [Test]
        public void TheMachineOfAFight()
        {
            string Of(ArenaCockpitState state) => TacSimDossierUnit.Of(state).Reads;
            var mk2 = new ArenaCockpitState { Callsign = "RB", UnitType = "tacsim.unit.biped_mk2", Heat = 12, HeatMax = 60 };
            mk2.Weapons.Add(new ArenaWeaponSlotState { Id = "laser", Rounds = 500, RoundsMax = 500, HitPercent = 95 });
            mk2.Weapons.Add(new ArenaWeaponSlotState { Id = "cannon", Rounds = 0, RoundsMax = 24 });
            mk2.Weapons.Add(new ArenaWeaponSlotState { Id = "coil_gun" });
            Assert.AreEqual("RB · Mk2 biped|Laser 500 of 500|Cannon 0 of 24 rounds|Coil gun unknown|(12, 60)", Of(mk2));
            Assert.AreEqual("RA · odd thing||", Of(new ArenaCockpitState { Callsign = "RA", UnitType = "odd_thing" }), "a heat that nobody told is none");
            Assert.AreEqual("RA · line tank||(0, 100)", Of(new ArenaCockpitState { Callsign = "RA", HeatMax = 100 }));
        }

        [Test]
        public void WithoutAFightThereIsNoMachine() => With("rigs-none", stage =>
        {
            Assert.IsNull(TacSimDossierUnit.Of(stage.Hud));
            StringAssert.DoesNotContain("IN THE FIGHT", Words(stage));
        });

        // ---- Words and places ----------------------------------------------------------------------------------------------------------

        [TestCase("sheet-ground")]
        [TestCase("rigs-two")]
        [TestCase("rigs-past-term")]
        [TestCase("rigs-none")]
        [TestCase("rigs-no-bay")]
        [TestCase("sheet-page")]
        [TestCase("sheet-refused")]
        [TestCase("sheet-missing")]
        public void TheWordsKeepTheRulesOfTheOwner(string id) => With(id, stage =>
        {
            string words = (id.StartsWith("sheet-", StringComparison.Ordinal) && id != "sheet-ground" ? stage.Hud.SheetPage.Words : Words(stage)).Replace(ScreenPictures.RestNoBay, string.Empty);
            Assert.IsFalse(Regex.IsMatch(words, @"\b(weapons?|she|he|her|his|him|IC|hit|odds|chance|lock|target|best|damage)\b", RegexOptions.None), words);
            CollectionAssert.IsEmpty(Regex.Matches(words, @"[^\n]*%").Cast<Match>().Select(one => one.Value).Where(one => one != "100%" && one != "64%" && one != "38%"), "only the charge has a percent");
            foreach (var graphic in stage.Hud.Dossier.Into.GetComponentsInChildren<Graphic>(true).Where(one => one.gameObject.activeInHierarchy))
                Assert.AreNotEqual((Color32)TacSimPalette.Amber, (Color32)graphic.color, $"{graphic.name} is amber");
        });

        [TestCase("sheet-ground")]
        [TestCase("rigs-two")]
        [TestCase("rigs-past-term")]
        [TestCase("rigs-none")]
        public void TheCardsStandInTwoColumnsAndOverNothing(string id) => With(id, stage =>
        {
            var view = stage.Hud.RigsPage.View;
            var cards = view.GetComponentsInChildren<RectTransform>(true).Where(one => (one.name == TacSimRigsPage.CardName || one.name == TacSimRigsPage.UnitName) && one.gameObject.activeInHierarchy)
                .Select(one => new Rect(one.offsetMin.x, -one.offsetMax.y, one.offsetMax.x - one.offsetMin.x, one.offsetMax.y - one.offsetMin.y)).ToList();
            Assert.GreaterOrEqual(cards.Count, 2);
            foreach (var card in cards) Assert.IsTrue(card.xMin >= 0f && card.xMax <= stage.Hud.Dossier.Size.x + 0.5f && card.height >= TacSimRigCardView.Low, At(card));
            for (int i = 0; i < cards.Count; i++)
                for (int k = i + 1; k < cards.Count; k++) Assert.IsFalse(cards[i].Overlaps(cards[k]), $"{At(cards[i])} {At(cards[k])}");
        });

        private static string At(Rect one) => $"({one.x}, {one.y}, {one.width}, {one.height})";

        [Test]
        public void AnotherCharacterFindsNothingOfTheLastOne() => With("rigs-two", stage =>
        {
            // As the client does it when another one signs in.
            stage.Server.Client.PortFeeds.Clear();
            stage.Hud.ResetSessionState();
            Assert.IsFalse(stage.Hud.Dossier.IsOpen);
            stage.Hud.OpenDossier(TacSimDossierPage.Rigs);
            StringAssert.DoesNotContain("OWP-TV-01", Words(stage));
        });
    }
}
