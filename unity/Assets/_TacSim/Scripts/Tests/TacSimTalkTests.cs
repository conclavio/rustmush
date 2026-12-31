using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>Presses an act of the panel at the right as a player does, who needs a moment before the next press.</summary>
    internal static class TalkPress
    {
        internal static bool PressInTalk(TacSimHudController hud, string label)
        {
            Time.unscaledTime += TacSimKitDesk.HoldSeconds;
            return hud.TriggerDetailModalButtonContaining(label);
        }
    }

    /// <summary>What was said, without a client.</summary>
    [TestFixture]
    public sealed class TacSimTalkWordsTests
    {
        private const string Id = "#326", Name = "Rosalind Qureshi-Mbeki";

        private static TacSimLogLine Line(string plain) => TacSimLogLine.OfServer(null, plain, $"<b>{plain}</b>");
        private static string[] Of(TacSimTalk talk) => talk.Entries.Select(entry => $"{entry.Kind}: {entry.Words}").ToArray();

        [Test]
        public void ASecondQuestionKeepsTheFirstAnswer()
        {
            var talk = new TacSimTalk(Id, Name);
            talk.Asked("Ask about survey work");
            Assert.IsTrue(talk.Said(Id, Name, "Work first."));
            talk.Asked("  and the pay? ");
            CollectionAssert.AreEqual(new[] { "Asked: Ask about survey work", "Said: Work first.", "Asked: and the pay?" }, Of(talk));
        }

        [Test]
        public void ItGoesByTheId_AndByTheWholeNameWithoutOne()
        {
            var talk = new TacSimTalk(Id, Name);
            Assert.IsFalse(talk.Said("#7", Name, "Another of the same name."));
            Assert.IsFalse(talk.Said(null, "Rosalind", "A part of the name."));
            Assert.IsTrue(talk.Said(null, "rosalind qureshi-mbeki", "An older server."));
            Assert.IsTrue(talk.Said(Id, "Rosalind in a hood", "Under another name."));
            Assert.IsFalse(new TacSimTalk().Said(null, null, "Nobody."));
        }

        [Test]
        public void ThinkingHasFourEnds()
        {
            var talk = new TacSimTalk(Id, Name);
            Assert.IsFalse(talk.Thinking("#7", "Ann", true));
            Assert.IsTrue(talk.Thinking(Id, Name, true));
            Assert.IsFalse(talk.Thinking(Id, Name, true), "no news");
            Assert.IsTrue(talk.Thinking(Id, Name, false));
            Assert.IsFalse(talk.Thinks);
            talk.Thinking(Id, Name, true);
            talk.Said(Id, Name, "Well.");
            Assert.IsFalse(talk.Thinks);
            talk.Thinking(Id, Name, true);
            Time.unscaledTime += TacSimTalk.ThinkSeconds - 1f;
            Assert.IsFalse(talk.Tick());
            Time.unscaledTime += 1.1f;
            Assert.IsTrue(talk.Tick());
            Assert.AreEqual((false, false), (talk.Thinks, talk.Tick()));
        }

        [Test]
        public void ThirtyLinesAreKept_TheOldestEntryGoesFirst()
        {
            var talk = new TacSimTalk(Id, Name);
            for (int i = 0; i < 29; i++) talk.Said(Id, Name, $"{i}");
            talk.Said(Id, Name, "a\nb");
            Assert.AreEqual((29, "1"), (talk.Entries.Count, talk.Entries[0].Words));
            talk.Said(Id, Name, string.Join("\n", Enumerable.Repeat("long", 40)));
            Assert.AreEqual(1, talk.Entries.Count, "the newest stands whole");
        }

        [Test]
        public void ALineOfTheServerIsTaken_OnlyWhileAnActWaitsForIt()
        {
            var talk = new TacSimTalk(Id, Name);
            Assert.IsFalse(talk.Hear(Line("The lights flicker.")));
            talk.Asked("Ask for a fare", "+passage/offer #805");
            talk.Sent("+passage/offer #805");
            Assert.IsTrue(talk.Hear(Line("Nadia names 300 cr.")));
            Assert.IsTrue(talk.Hear(Line("To take it: +passage/accept.")));
            talk.Sent("+who");
            Assert.IsFalse(talk.Hear(Line("4 online.")), "that is the answer to another line");
            talk.Asked("Ask for a fare", "+passage/offer #805");
            talk.Asked("Who's in port?");
            Assert.IsFalse(talk.Hear(Line("Late.")), "the next press is over it");
            talk.Asked("Crew terms", "+sortie/crew");
            Time.unscaledTime += TacSimTalk.AnswerSeconds + 0.1f;
            Assert.IsFalse(talk.Hear(Line("Much later.")));
        }

        [Test]
        public void ARefusalOfAnActStandsInThePanel_AndThatOfAnotherLineDoesNot()
        {
            var talk = new TacSimTalk(Id, Name);
            TacSimLogLine Refusal(string plain) => TacSimLogLine.OfServer("error", plain, plain);
            Assert.IsFalse(talk.Hear(Refusal("Nobody pressed anything.")));
            talk.Pressed("+market/buy #65=70 go max=280000");
            talk.Sent("+market/buy #65=70 go max=280000");
            Assert.IsFalse(talk.Hear(Line("You buy 70 t.")), "the log has it, and the amounts change");
            Assert.IsTrue(talk.Hear(Refusal("Your account has not enough.")));
            talk.Sent("+who");
            Assert.IsFalse(talk.Hear(Refusal("Huh?")));
            CollectionAssert.AreEqual(new[] { "Refused: Your account has not enough." }, Of(talk));
        }

        [TestCase("Ilse Oduya-Brandt", "How do I enroll a Dray?")]
        [TestCase("ilse oduya-brandt ", "How do I enroll a Dray?")]
        [TestCase("Ilse Achterberg-Mensah", "Ask about First Captain hulls")]
        [TestCase("Nkem Halvorsen", "Ask about Clearing & +credit")]
        [TestCase("Maren Halvorsen", "Ask about First Captain hulls")]
        [TestCase("Yusra \"Ma\" Petrossian", "Ask about bunks & crew calls")]
        [TestCase(null, "Ask about First Captain hulls")]
        public void TopicsGoByTheWholeName(string name, string first) => Assert.AreEqual(first, TacSimTalkTopics.Of(name)[0].Label);

        [TestCase("Yusra \"Ma\" Petrossian", "Ask Ma something")]
        [TestCase("Rosalind Qureshi-Mbeki", "Ask Rosalind something")]
        [TestCase("Dockmaster Aurelio Kowalczyk-Amadi", "Ask Aurelio something")]
        [TestCase("Guest", "Ask Guest something")]
        [TestCase("Broken \"quote", "Ask Broken something")]
        [TestCase("", "Ask something")]
        [TestCase(null, "Ask something")]
        public void TheHintHasTheNameThatOneSays(string name, string hint) => Assert.AreEqual(hint, TacSimTalkTopics.Hint(name));

        [TestCase("Counter hand; knows all.", "Counter hand")]
        [TestCase("The clerk of the Yard's one listing, the fittings ask (doc 18 §4.3; signs only that).", "The clerk of the Yard's one listing, the fittings ask")]
        [TestCase("Signs the offers (ice and fuel); quotes the board", "Signs the offers (ice and fuel)")]
        [TestCase("Sells at 1.5 times the list. Knows all.", "Sells at 1.5 times the list")]
        [TestCase("Registrar of the Concord's Registry at Ceres", "Registrar of the Concord's Registry at Ceres")]
        [TestCase("The server cut this in the mid...", "The server cut this in the…")]
        [TestCase("", "")]
        [TestCase(null, "")]
        public void ARoleIsTheFirstClause_Whole(string says, string role) => Assert.AreEqual(role, TacSimContentLoader.RoleOf(says));

        [Test]
        public void ALongRoleOfTheCastIsNotCut()
        {
            var rosalind = TacSimContentLoader.LoadNeighborhoodPackById("neighborhood.ceres_freeport").FindSeedNpcByName(Name);
            Assert.Greater(rosalind.ShortDesc.Length, 96);
            StringAssert.EndsWith("Occator's standing offers (volatiles and reaction mass)", rosalind.ShortDesc);
        }
    }

    /// <summary>A talk, a thing and a small desk in the whole client.</summary>
    [TestFixture]
    internal sealed class TacSimTalkTests
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string Rosalind = ScreenPictures.TalkKeeper, Nadia = "Nadia Okafor-Sato", NadiaId = "#805";
        private static readonly Vector2 Board = new Vector2(1600f, 900f);

        private static void With(string id, Action<ScreenStage> check, Action<ScreenStage> before = null)
        {
            var known = ScreenPictures.All.First(one => one.Id == id);
            var picture = new ScreenPicture { Id = known.Id, Room = known.Room, Go = known.Go, Before = stage => { known.Before?.Invoke(stage); before?.Invoke(stage); } };
            using var stage = new ScreenStage(picture);
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            Frame(stage);
            check(stage);
        }

        /// <summary>What the client does at the end of each frame.</summary>
        private static void Frame(ScreenStage stage)
        {
            ((RectTransform)stage.Hud.Room.Named("TradeAndSailingTerminal").parent).sizeDelta = Board;
            stage.Minds.SyncPresentationLayer();
            typeof(TacSimHudController).GetMethod("LateUpdate", Hidden).Invoke(stage.Hud, null);
        }

        private static WorldInteractable Person(ScreenStage stage, string name) =>
            stage.Game.StationWorld.GetActiveRoomTargetables().First(one => one.kind == InteractableKind.NpcActor && TacSimNearby.NameOf(one) == name);

        private static void F(ScreenStage stage, string name) => typeof(TacSimGameCoordinator).GetMethod("PressTalkTo", Hidden).Invoke(stage.Game, new object[] { Person(stage, name) });
        private static void E(ScreenStage stage, string name) => stage.Game.TriggerWorldInteractableForTests(Person(stage, name));

        private static bool Press(ScreenStage stage, string label)
        {
            ScreenStage.AMoment();
            return stage.Hud.TriggerDetailModalButtonContaining(label);
        }

        private static void Says(ScreenStage stage, string id, string name, string words) => stage.Tell("narrative", JsonNode.Parse(
            $@"{{""kind"":""say"",""actor"":{{""id"":""{id}"",""name"":""{name}""}},""text"":[{{""text"":""{words}""}}]}}"));

        /// <summary>The last line that left the client.</summary>
        private static string Sent(ScreenStage stage)
        {
            stage.Pass(20);
            return stage.Server.Commands.LastOrDefault();
        }

        private static string Words(ScreenStage stage) => stage.Hud.DetailModalBodySnapshot;
        private static TacSimSidePanel Panel(ScreenStage stage) => stage.Hud.Talks.Panel;
        private static TacSimKitButton Kit(ScreenStage stage, string label) => stage.Hud.DetailModalButton(label).GetComponent<TacSimKitTouch>().On;
        private static string[] Acts(ScreenStage stage) => Panel(stage).ActsPane.Column.Labeled().Select(one => one.Label).ToArray();

        // ---- What was said ------------------------------------------------------------------------------------

        [Test]
        public void ATalkKeepsWhatWasSaid_AndTakesOnlyThePerson() => With("person-vendor", stage =>
        {
            StringAssert.StartsWith($"Talk\n{Nadia}\nSeeking paid passage to Stickney Yards\nSpeak directly with {Nadia}. Type a question below or choose a topic.", Words(stage));
            Assert.IsTrue(Press(stage, "Ask about First Captain hulls"));
            Assert.AreEqual($"say {Nadia}, how do I charter a Co-op Dray?", Sent(stage));
            Says(stage, "#7", "Ann", $"{Nadia}, how do I charter a Co-op Dray?");
            Says(stage, NadiaId, Nadia, "At the Registry.");
            Says(stage, "#3", "Bob", "Who is in?");
            stage.Pass(100);
            Assert.IsTrue(Press(stage, "Ask about Stickney & Kirkwood lane"));
            stage.Game.ExecutePlayerCommand("+who");
            stage.Pass(100);
            StringAssert.Contains($"> Ask about First Captain hulls\n{Nadia} says, \"At the Registry.\"\n> Ask about Stickney & Kirkwood lane\n", Words(stage));
            foreach (string other in new[] { "Who is in?", "Ann", "+who" }) StringAssert.DoesNotContain(other, Words(stage), other);
        });

        [Test]
        public void WhatThePlayerWritesStandsThereWithoutTheName_AndTheFieldIsReadyAgain() => With("person-vendor", stage =>
        {
            var field = Panel(stage).Field.Input;
            Assert.AreEqual("Ask Nadia something", ((Text)field.placeholder).text);
            ScreenStage.AMoment();
            field.ActivateInputField();
            field.text = "is the notebook cargo?";
            field.onSubmit.Invoke(field.text);
            Assert.AreEqual($"say {Nadia}, is the notebook cargo?", Sent(stage));
            StringAssert.Contains("> is the notebook cargo?", Words(stage));
            Assert.AreEqual(string.Empty, field.text);
        });

        [Test]
        public void ThePersonThinks_UntilTheyAnswer() => With("person-vendor", stage =>
        {
            void Thinks(string id, bool active)
            {
                stage.Push("npc.thinking", JsonNode.Parse($@"{{""npc"":""{id}"",""name"":""x"",""active"":{(active ? "true" : "false")}}}"));
                stage.Pass(20);
            }
            Thinks("#325", true);
            StringAssert.DoesNotContain("thinking", Words(stage), "somebody else");
            Thinks(NadiaId, true);
            StringAssert.Contains($"{Nadia} is thinking...", Words(stage));
            Says(stage, NadiaId, Nadia, "Well.");
            stage.Pass(50);
            StringAssert.DoesNotContain("thinking", Words(stage));
            Thinks(NadiaId, true);
            Thinks(NadiaId, false);
            StringAssert.DoesNotContain("thinking", Words(stage));
            Thinks(NadiaId, true);
            stage.Hud.CloseDetailModal();
            F(stage, Nadia);
            StringAssert.DoesNotContain("thinking", Words(stage), "another talk");
        });

        [Test]
        public void TheAnswerToTheFareStandsInTheTalk_AndNoOtherLine() => With("person-vendor", stage =>
        {
            void Server(string line) => stage.Tell("sys", JsonNode.Parse($@"[{{""text"":""{line}""}}]"));
            Server("The lights flicker.");
            stage.Pass(50);
            Assert.IsTrue(Press(stage, "Ask for a fare"));
            Assert.AreEqual("+passage/offer #805", Sent(stage));
            Server("Nadia names a fare of 300 cr.");
            stage.Pass(50);
            StringAssert.Contains("> Ask for a fare\nNadia names a fare of 300 cr.", Words(stage));
            stage.Game.ExecutePlayerCommand("+coop");
            Server("The terms of the charter.");
            stage.Pass(50);
            StringAssert.DoesNotContain("The terms", Words(stage));
            StringAssert.DoesNotContain("flicker", Words(stage));
            StringAssert.Contains("ASK\nAsk for a fare\n", Words(stage), "the caption of the topics");
        });

        [Test]
        public void WordsThatWereNotSentWaitForTheSamePerson_AndForNobodyElse() => With("person-vendor", stage =>
        {
            Panel(stage).Field.Input.text = "half a sentence";
            stage.Hud.CloseDetailModal();
            F(stage, Nadia);
            Assert.AreEqual("half a sentence", Panel(stage).Field.Input.text);
            F(stage, ScreenPictures.TalkMa);
            Assert.AreEqual(string.Empty, Panel(stage).Field.Input.text);
            Panel(stage).Field.Input.text = "for Ma";
            stage.Hud.ResetSessionState();
            Assert.IsFalse(stage.Hud.IsDetailModalOpen);
            Assert.AreEqual((string.Empty, (string)null), (stage.Hud.Talks.Draft, stage.Hud.OpenTalkName));
        });

        // ---- The keys -----------------------------------------------------------------------------------------

        [Test]
        public void FAlwaysTalks_AndEOpensTheQuest() => With("main-log", stage =>
        {
            stage.Game.Player.FocusAmong(new[] { Person(stage, ScreenPictures.TalkMa) });
            F(stage, ScreenPictures.TalkMa);
            Assert.AreEqual((ScreenPictures.TalkMa, false), (stage.Hud.OpenTalkName, stage.Hud.QuestJournal.IsQuestDialogOpen));
            StringAssert.Contains("Someone at the next table\nOptional · Quest offered", Words(stage));
            Panel(stage).Field.Input.text = "half";
            Says(stage, "#325", "Yusra", "Sit down.");
            stage.Pass(50);
            F(stage, ScreenPictures.TalkMa);
            StringAssert.Contains("Sit down.", Words(stage), "it is open already");
            Assert.IsTrue(Press(stage, "Open quest"));
            Assert.IsTrue(stage.Hud.QuestJournal.IsQuestDialogOpen);
            stage.Hud.QuestJournal.CloseQuestDialog();
            stage.Hud.CloseDetailModal();
            E(stage, ScreenPictures.TalkMa);
            Assert.AreEqual((false, true), (stage.Hud.IsDetailModalOpen, stage.Hud.QuestJournal.IsQuestDialogOpen));
        });

        [Test]
        public void TheKeyFReachesTheTalk() => With("main-log", stage =>
        {
            var player = stage.Game.Player;
            var nadia = Person(stage, Nadia);
            player.transform.position = nadia.transform.position + new Vector3(0f, 0f, -2f);
            player.SelectTarget(nadia);
            player.FocusAmong(new[] { nadia });
            player.PressTalk();
            Assert.AreEqual(Nadia, stage.Hud.OpenTalkName);
        });

        [Test]
        public void AnotherPlayerIsNoTalk_ButTheTarget() => With("main-log", stage =>
        {
            E(stage, "Bob");
            Assert.IsFalse(stage.Hud.IsDetailModalOpen);
            Assert.AreEqual("Bob", TacSimNearby.NameOf(stage.Game.Player.SelectedTarget));
            F(stage, "Bob");
            Assert.IsFalse(stage.Hud.IsDetailModalOpen);
        });

        // ---- The groups ---------------------------------------------------------------------------------------

        [Test]
        public void AKeeperHasAllGroups_InTheirOrder_AndTheBodyKeepsItsRoom() => With("person-keeper", stage =>
        {
            string words = Words(stage);
            string[] order =
            {
                "Fit Out for the Surface", "Turn in here", "Open quest", "AT THIS COUNTER", "Press again to send: buys 70 t reaction mass at Ice and fuel for 2,800 cr", "Buy 10 t water ice 1,000 cr",
                "DESK", "License: ", "prospecting license, 7 days 2,500 cr", "Lease a surface rig 1,400 cr + 5,000 cr deposit", "has no vehicle bay", "Open shop: Ice and fuel", "Ground chart",
                "TOPICS", "Ask about volatiles & fuel", "Ask Rosalind something",
            };
            int at = -1;
            foreach (string next in order)
            {
                int found = words.IndexOf(next, at + 1, StringComparison.OrdinalIgnoreCase);
                Assert.Greater(found, at, $"{next}\n{words}");
                at = found;
            }
            Assert.GreaterOrEqual(Panel(stage).Body.Room, TacSimSidePanel.LeastBody);
            Assert.AreEqual(TacSimKitState.Off, Kit(stage, "Lease a surface rig").State);
            foreach (string sign in new[] { "[", "(+", "She ", "her " }) StringAssert.DoesNotContain(sign, string.Join("\n", Acts(stage)));
            Assert.AreEqual(TacSimPanelFeeds.Board | TacSimPanelFeeds.License | TacSimPanelFeeds.Rigs, Panel(stage).Page.Feeds);
        });

        [Test]
        public void ATradeGoesOutOnTheSecondPress_ByteForByte_AndHoldsTheCounter() => With("person-keeper", stage =>
        {
            Assert.IsTrue(Press(stage, "70 t reaction mass"));
            Assert.AreEqual("+market/buy #65=70 go max=280000", Sent(stage));
            StringAssert.Contains(TacSimCounter.OneIsOut, Words(stage));
            Assert.AreEqual(TacSimKitState.Sent, Kit(stage, "reaction mass").State);
            Assert.AreEqual(TacSimKitState.Off, Kit(stage, "water ice").State);
            stage.Tell("sys", JsonNode.Parse(@"[{""text"":""The ask has moved."",""tag"":""error""}]"));
            stage.Pass(20);
            StringAssert.Contains("The ask has moved.", Words(stage), "a refusal stands where the player looks");
            int sent = stage.Server.Commands.Count;
            Assert.IsFalse(Press(stage, "reaction mass") || Press(stage, "water ice"));
            Assert.AreEqual(sent, stage.Server.Commands.Count);
            // The ship has the fuel, and the board was read again.
            stage.Server.Frames["port.trade"]["ship"]["stowage"]["tank_kg"] = JsonNode.FromLong(70_000);
            stage.Server.Change("port.trade/ship", "port.trade/listings");
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.DoesNotContain(TacSimCounter.OneIsOut, Words(stage));
            CollectionAssert.Contains(Acts(stage), "Top up 10 t reaction mass");
            Assert.AreEqual(TacSimKitState.Rest, Kit(stage, "water ice").State);
        });

        /// <summary>Fuel is no exception, and each button says why it is off.</summary>
        [Test]
        public void WhileTheShipIsClearedToLeaveAKeeperSellsNothing() => With("person-keeper", stage =>
        {
            Assert.AreEqual(TacSimKitState.Armed, Kit(stage, "reaction mass").State);
            stage.Server.Frames["port.trade"]["ship"]["voyage"] = JsonNode.Parse(@"{""status"":""departing"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards""}");
            stage.Server.Change("port.trade/ship");
            stage.Pass(ScreenStage.SettleMs);
            foreach (string good in new[] { "reaction mass", "water ice" }) Assert.AreEqual((TacSimKitState.Off, TacSimTradeActs.ClearedReason), (Kit(stage, good).State, Kit(stage, good).Line));
            int sent = stage.Server.Commands.Count;
            Assert.IsFalse(Press(stage, "reaction mass") || Press(stage, "water ice"));
            Assert.AreEqual(sent, stage.Server.Commands.Count);
        });

        /// <summary>Without the ship the goods go into the locker, and a run wants them in the hold.</summary>
        [Test]
        public void AKeeperSaysWhatDoesNotCountForTheRun() => With("person-keeper", stage =>
        {
            const string not = "do not count for \"A sample quest\", which wants them bought into the hold of your ship.";
            stage.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse($@"{{""schema"":1,""available"":[],""completed"":[],""active"":[{TradeCallStage.Quest(TradeCallStage.Step("trade", "volatiles", 40, @"""origin"":""ceres"",""destination"":""stickney""", @"{""have"":0,""need"":40,""stage"":""buy""}"))}]}}")));
            string DeedOf(string good)
            {
                if (Kit(stage, good).State != TacSimKitState.Armed) Assert.IsTrue(Press(stage, good));
                return Kit(stage, good).Line;
            }
            StringAssert.DoesNotContain(not, DeedOf("water ice"));
            stage.Server.Frames["port.trade"]["ship"]["port"] = JsonNode.FromString("stickney_port");
            stage.Server.Change("port.trade/ship");
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.EndsWith(not, DeedOf("water ice"));
            StringAssert.DoesNotContain(not, DeedOf("reaction mass"));
        });

        [Test]
        public void APriceThatChangesTakesTheFirstPressBack() => With("person-keeper", stage =>
        {
            StringAssert.Contains("Press again to send: buys 70 t", Words(stage));
            var row = stage.Server.Frames["port.trade"]["listings"].AsArray().First(one => one.Long("id") == 65);
            row["unit_price_minor"] = JsonNode.FromLong(4_100);
            row["price_text"] = JsonNode.FromString("41.00cr");
            stage.Server.Change("port.trade/listings");
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.DoesNotContain("Press again", Words(stage));
            StringAssert.Contains("t reaction mass 2,870 cr", Words(stage));
            int sent = stage.Server.Commands.Count;
            Assert.IsTrue(Press(stage, "t reaction mass"));
            Assert.AreEqual(sent, stage.Server.Commands.Count, "the new price asks again");
        });

        [Test]
        public void TheLicenseWaitsForItsOwnSection_AndNotForTheBoard() => With("person-keeper", stage =>
        {
            const string license = "the prospecting license, 7 days";
            Assert.IsTrue(Press(stage, license));
            Assert.IsTrue(Press(stage, license));
            Assert.AreEqual("+license/buy go", Sent(stage));
            Assert.AreEqual(TacSimKitState.Sent, Kit(stage, license).State);
            Assert.AreEqual(TacSimKitState.Rest, Kit(stage, "reaction mass").State, "a trade can go beside it");
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(TacSimKitState.Rest, Kit(stage, license).State, "it was read again");
        });

        [Test]
        public void SalesStandInTheSameRows_AndAPartGoesOneAtATime() => With("person-keeper", stage =>
        {
            var trade = stage.Game.TradeState;
            MarketListingRow Bid(ulong id, string good, string name, int amount, long price) =>
                new MarketListingRow { ListingId = id, GoodCode = good, ItemName = name, Quantity = amount, UnitPriceMinor = price, IsWantedBid = true, IsFunded = true, Shop = "ice" };
            var rows = new List<MarketListingRow> { Bid(5, "metals", "metal concentrate", 60, 28_000), Bid(6, "tacsim.part.plant.light_mk1", "light plant", 4, 300_000), Bid(7, "volatiles", "water ice, first grade", 4, 9_700) };
            trade.CargoLots.Clear();
            foreach (var (good, amount) in new[] { ("metals", 30), ("tacsim.part.plant.light_mk1", 3), ("volatiles", 9) }) trade.CargoLots.Add(new HoldCargoLot { GoodId = good, Label = good, Quantity = amount, MovableQuantity = amount });
            trade.Listings.Clear();
            trade.Listings.AddRange(rows);
            TacSimTalkGroups Of(string quest)
            {
                var groups = new TacSimTalkGroups();
                new TacSimCounter { Trade = trade, Rows = rows, QuestGood = quest, QuestSells = quest.Length > 0 }.AddTo(groups);
                return groups;
            }
            CollectionAssert.AreEqual(new[] { "Sell 30 t metal concentrate +7,800 cr +market/sell 5=30", "Sell 1 light plant +3,000 cr +market/sell 6=1" }, Of("").Counter.Select(act => $"{act.Label} {act.Price} {act.Command}"));
            Assert.IsTrue(Of("").Counter.All(act => act.IsIncome && act.Kind == TacSimKitKind.Normal));
            // The Salt Moth is on a charter.
            Assert.AreEqual("sells 30 t metal concentrate at Ice and fuel for 8,400 cr, of which you get about 7,800 cr after the Co-op's share", Of("").Counter[0].Names);
            var first = Of("volatiles").Counter[0];
            Assert.AreEqual(("Sell 4 t water ice", TacSimKitKind.Quest), (first.Label, first.Kind), "what the quest wants comes first");
        });

        [Test]
        public void TheActOfTheQuestIsFilledOnce() => With("person-keeper", stage =>
        {
            var hud = stage.Hud;
            TacSimKitKind KindOfNext(bool atCounter)
            {
                hud.OpenTalk("#1", "Somebody", null, () =>
                {
                    var groups = new TacSimTalkGroups { Next = new TacSimAct { Id = "next", Label = "Buy the cargo at the Exchange", Local = () => { }, Kind = TacSimKitKind.Quest } };
                    if (atCounter) groups.Counter.Add(new TacSimAct { Id = "buy", Label = "Buy 5 t reaction mass", Command = "x", Kind = TacSimKitKind.Quest });
                    return groups;
                });
                return Kit(stage, "Buy the cargo").Kind;
            }
            Assert.AreEqual(TacSimKitKind.Quest, KindOfNext(false));
            Assert.AreEqual(TacSimKitKind.Way, KindOfNext(true), "the counter has the step itself");
        });

        [Test]
        public void TheBoardIsReadOnForTheShopsOfTheKeeper_AndNotForOthers() => With("person-keeper", stage =>
        {
            var trade = stage.Game.TradeState;
            Assert.IsTrue(trade.NextAfterListingId.HasValue, "the sample has a further page");
            Assert.IsTrue(stage.Server.Asked.Any(ask => ask.Contains("\"after\"")));
            stage.Hud.CloseDetailModal();
            F(stage, ScreenPictures.TalkMa);
            stage.Server.Asked.Clear();
            stage.Pass(ScreenStage.SettleMs);
            Assert.IsFalse(stage.Server.Asked.Any(ask => ask.Contains("\"after\"")), "Ma keeps no shop");
        });

        [Test]
        public void WithoutAConnectionTheTalkStaysAndNothingGoes() => With("person-keeper", stage =>
        {
            Panel(stage).Field.Input.text = "is it cold there?";
            stage.SetConnection(MushWsConnectionState.Reconnecting, 14.5);
            stage.Hud.Panels.Redraw();
            string words = Words(stage);
            Assert.AreEqual(1, words.Split(new[] { "Reconnecting. Nothing can be sent now." }, StringSplitOptions.None).Length - 1, words);
            StringAssert.Contains("is it cold there?", words);
            Assert.AreEqual((false, false, true), (Press(stage, "Ask about survey work"), Press(stage, "reaction mass"), stage.Hud.DetailModalButton("Open shop: Ice and fuel").interactable));
        });

        /// <summary>They stand behind the counters of the hall, whose keepers are not there. The prompt names them at the desk, but the shop is not theirs.</summary>
        [TestCase("person-long-talk")]
        [TestCase("person-crew")]
        public void OnlyTheKeeperHasTheShop(string picture) => With(picture, stage =>
        {
            Assert.IsTrue(stage.Game.StationWorld.GetActiveRoomTargetables().Any(who => who.kind == InteractableKind.NpcActor && who.Desks.Count > 0), "nobody stands at a desk");
            StringAssert.DoesNotContain("Open shop", Words(stage));
        });

        [TestCase(@"{""status"":""in_force"",""remaining_ic_secs"":8640000}", "in force, 4 d 4 h left (100 game days)")]
        [TestCase(@"{""status"":""grace"",""remaining_ic_secs"":86400}", "it has ended, and its grace has 1 h 00 min left (1 game day)")]
        [TestCase(@"{""status"":""in_force"",""remaining_ic_secs"":7200}", "in force, 5 min left (2 game hours)")]
        [TestCase(@"{""status"":""grace"",""remaining_ic_secs"":null}", "it has ended, and its grace has an unknown time left")]
        public void TheTimeOfALicenseIsInBothClocks(string row, string says) => Assert.AreEqual(says, TacSimTreasury.LicenseWords(JsonNode.Parse(row)));

        [Test]
        public void TheLicenseSaysTheTimeOfThePlayerFirst() => With("person-keeper", stage =>
            StringAssert.IsMatch(@"License: in force, \d d \d+ h left \(1\d\d game days\)", Words(stage)));

        [Test]
        public void ThePersonLeaves_AndTheTalkEnds_AlsoWithARoomOfItsOwn() => With("person-keeper", stage =>
        {
            var room = stage.Parts["rooms"]["exchange"].Clone();
            room["contents"] = JsonNode.NewArray();
            stage.Tell("room", room);
            stage.Pass(ScreenStage.SettleMs);
            Assert.IsFalse(stage.Hud.IsDetailModalOpen);
            StringAssert.Contains($"{Rosalind} is no longer here.", string.Join("\n", stage.Hud.GetRecentCommsLogLines()));
        });

        // ---- The offers ---------------------------------------------------------------------------------------

        [Test]
        public void ThePressOnAnOfferLeavesItsButtonUnderTheMouse() => With("main-offers-talk", stage =>
        {
            // The fare goes at once, but a hire asks again.
            stage.Hud.ShowDetailModal("ROOK ADEYEMI", "Yes?", npcName: "Rook Adeyemi");
            Assert.AreEqual(1, stage.Hud.VisibleModalOfferCount);
            string id = stage.Hud.Talks.Offers[0].Id;
            ScreenStage.AMoment();
            float before = stage.Hud.Talks.TopOfOffer(id);
            Assert.Greater(before, Panel(stage).ActsPane.Top);
            Assert.IsTrue(stage.Hud.TriggerModalOfferButtonForTests());
            string row = stage.Hud.ModalOfferTextsForTests.Single();
            StringAssert.Contains("Press again to send: ", row);
            Assert.AreEqual(before, stage.Hud.Talks.TopOfOffer(id), 0.5f);
            Assert.AreEqual(stage.Hud.Talks.Offers[0].Id, Panel(stage).ActsPane.Column.Armed?.Id, "the pane brings it into sight");
            Assert.IsTrue(stage.Hud.TriggerModalOfferButtonForTests());
            StringAssert.Contains("#803", Sent(stage));
        });

        [Test]
        public void AnOfferThatMovesTakesNoPressForAMoment() => With("main-offers-talk", stage =>
        {
            ScreenStage.AMoment();
            Frame(stage);
            var desk = (TacSimKitDesk)typeof(TacSimHudController).GetField("_offerDesk", Hidden).GetValue(stage.Hud);
            Assert.IsFalse(desk.IsHeld);
            // The mark goes, and the foot has one row less.
            stage.Hud.QuestJournal.ApplyMarks("#110", new List<MushNpcQuestMarker>());
            stage.Hud.Panels.Redraw();
            StringAssert.DoesNotContain("Ask for a fare", Words(stage));
            Frame(stage);
            Assert.IsTrue(desk.IsHeld);
        });

        // ---- Things -------------------------------------------------------------------------------------------

        [Test]
        public void ABoardHasItsNameAndItsRoom_AndNoActs() => With("detail-note", stage =>
        {
            StringAssert.StartsWith("Look\nExchange Hall board\nExchange Hall\nA long hall under a price board", Words(stage));
            Assert.AreEqual((TacSimPanelAccent.Plain, true, true), (Panel(stage).Page.Head.Accent, Panel(stage).FootPane.Column.IsEmpty, Panel(stage).Page.Field == null));
            stage.Pass(50);
            var board = stage.Game.StationWorld.GetActiveRoomTargetables().First(one => one.kind == InteractableKind.RoomDetailPlaque);
            string key = Panel(stage).Page.Key;
            stage.Game.TriggerWorldInteractableForTests(board);
            Assert.AreEqual(key, Panel(stage).Page.Key, "E does not open it again");
        });

        [Test]
        public void TheLookAtAPlaqueIsAnsweredUnderItsText_AndItEndsWithTheRoom() => With("main-log", stage =>
        {
            var plaque = new GameObject("Plaque").AddComponent<WorldInteractable>();
            (plaque.kind, plaque.thingName, plaque.commandOrKey, plaque.detailBody) = (InteractableKind.RoomDetailPlaque, "Sample tap", "look sample tap", "It drips into a <grating>.");
            stage.Game.TriggerWorldInteractableForTests(plaque);
            UnityEngine.Object.DestroyImmediate(plaque.gameObject);
            Assert.AreEqual("look sample tap", Sent(stage));
            foreach (string line in new[] { "It drips into a <grating>.", "The tap is cold." }) stage.Tell("sys", JsonNode.Parse($@"[{{""text"":""{line}""}}]"));
            stage.Pass(50);
            StringAssert.StartsWith("Look\nSample tap\nExchange Hall\nIt drips into a ", Words(stage));
            Assert.AreEqual(1, Words(stage).Split(new[] { "drips" }, StringSplitOptions.None).Length - 1);
            StringAssert.EndsWith("\nThe tap is cold.", Words(stage));
            var room = stage.Parts["rooms"]["exchange"].Clone();
            room["id"] = JsonNode.FromString("#901");
            stage.Tell("room", room);
            stage.Pass(ScreenStage.SettleMs);
            Assert.IsFalse(stage.Hud.IsDetailModalOpen);
        });

        [Test]
        public void ADeskShowsWhatTheServerAnswers() => With("main-log", stage =>
        {
            stage.Game.ExecutePlayerCommand("ui:open_ship_hold");
            StringAssert.StartsWith("Desk\nCargo hold\nSalt Moth\n", Words(stage));
            Assert.IsTrue(Press(stage, "Audit hold"));
            Assert.AreEqual("+ship/hold", Sent(stage));
            stage.Tell("sys", JsonNode.Parse(@"[{""text"":""3 t metal concentrate, sound.""}]"));
            stage.Pass(50);
            StringAssert.Contains("> Audit hold\n3 t metal concentrate, sound.\n", Words(stage));
            foreach (string act in new[] { "Ship status", "Walk to Engineering Sim Bay", "Walk to Bridge" }) Assert.IsNotNull(stage.Hud.DetailModalButton(act), act);
            stage.Game.ExecutePlayerCommand("ui:open_ship_log");
            foreach (string act in new[] { "Voyage orders", "Async leaderboard", "Walk to Engineering Sim Bay", "Walk to Bridge" }) Assert.IsNotNull(stage.Hud.DetailModalButton(act), act);
            typeof(TacSimGameCoordinator).GetMethod("OpenServiceDeskModal", Hidden).Invoke(stage.Game, new object[] { "desk:refit" });
            foreach (string act in new[] { "Show the Co-op yard", "Inspect works", "Rig status", "Check ship status" }) Assert.IsNotNull(stage.Hud.DetailModalButton(act), act);
        });

        [Test]
        public void InTheBayTheFinishedQuestLeadsToItsPage_AndHandsNothingIn() => With("main-log", stage =>
        {
            stage.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse($@"{{""schema"":1,""available"":[],""completed"":[],""active"":[{{""key"":""{PeopleRig.Mining}"",""title"":""Scan, Sound, and Mine a Landing Site"",
                ""turn_in_id"":""#326"",""turn_in_name"":""{Rosalind}"",""ready_to_finish"":true,""can_finish_now"":true,""finish_cmd"":""+quest/finish #326=tok"",""next_room_entry"":""room.c07_exchange"",""checkpoints"":[
                {{""id"":""mine_carbon_ore"",""title"":""Mine 1t carbon_ore"",""checked"":true,""live_ready"":true}}]}}]}}")));
            var bay = new GameObject("Bay").AddComponent<WorldInteractable>();
            bay.kind = InteractableKind.VehicleBayRig;
            stage.Game.TriggerWorldInteractableForTests(bay);
            UnityEngine.Object.DestroyImmediate(bay.gameObject);
            StringAssert.StartsWith("Look\nVehicle bay\n", Words(stage));
            foreach (string act in new[] { "Return to Ceres Freeport", "Step ashore", "Return to the hold", "Lease a surface rig" }) Assert.IsNotNull(stage.Hud.DetailModalButton(act), $"{act}\n{Words(stage)}");
            Assert.AreEqual(TacSimKitKind.Quest, Kit(stage, "Turn in").Kind);
            Assert.IsTrue(Press(stage, "Turn in"));
            Assert.AreEqual((false, true), (stage.Hud.IsDetailModalOpen, stage.Hud.QuestJournal.IsQuestDialogOpen));
            StringAssert.DoesNotContain("+quest/finish", string.Join("\n", stage.Server.Commands));
        });

        /// <summary>The player has this quest in hand, and uses the bay.</summary>
        private static void OpensTheBay(ScreenStage stage, string key, string title, string steps)
        {
            stage.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse($@"{{""schema"":1,""available"":[],""completed"":[],""active"":[{{""key"":""{key}"",
                ""title"":""{title}"",""next_room_entry"":""room.c07_exchange"",""checkpoints"":[{steps}]}}]}}")));
            var bay = new GameObject("Bay").AddComponent<WorldInteractable>();
            bay.kind = InteractableKind.VehicleBayRig;
            stage.Game.TriggerWorldInteractableForTests(bay);
            UnityEngine.Object.DestroyImmediate(bay.gameObject);
            Assert.AreEqual("Vehicle bay", Panel(stage).TitleText.text);
        }

        [Test]
        public void WhatIsShortBeforeTheFlightIsBoughtAtTheExchange_AndNoListGoesToTheLog() => With("main-log", stage =>
        {
            OpensTheBay(stage, PeopleRig.Mining, "Scan, Sound, and Mine a Landing Site", @"{""id"":""scan_landing_site"",""title"":""Complete a surface scan"",""instructions"":""Run +tv/1 scan go."",""checked"":false,""live_ready"":false},
                {""id"":""mine_carbon_ore"",""title"":""Mine 1t carbon_ore"",""instructions"":""Run +tv/1 mine go."",""checked"":false,""live_ready"":false}");
            Assert.IsTrue(stage.Hud.QuestJournal.TryGetStowageAwareSuggestedCommand(stage.Hud.QuestJournal.GetTrackedActiveQuest(), out _, out string lists));
            Assert.AreEqual("+market/list", lists, "the sample is short of nothing");
            StringAssert.DoesNotContain("(+market", Words(stage));
            string next = Panel(stage).FootPane.Column.Labeled().First().Label;
            Assert.AreEqual(("Buy provisions at Co-op Chandlery", TacSimKitKind.Quest), (next, Kit(stage, next).Kind));
            Assert.IsTrue(Press(stage, "Buy provisions"));
            stage.Pass(50);
            Assert.AreEqual((false, true), (stage.Hud.IsDetailModalOpen, stage.Hud.IsTradePanelOpen));
            CollectionAssert.DoesNotContain(stage.Server.Commands, lists);
        });

        [TestCase(TacSimQuestJournal.LicenseStep, "the prospecting license, 7 days", "Lease a surface rig")]
        [TestCase(TacSimQuestJournal.RigStep, "Lease a surface rig", "the prospecting license, 7 days")]
        public void TheLicenseAndTheRigOfTheQuestStandInTheBayOnce(string kind, string next, string other) => With("thing-acts", stage =>
        {
            OpensTheBay(stage, QuestFrames.KeyOf(QuestFrames.Tour, QuestFrames.FitOut), "Fit Out for the Surface",
                $@"{{""id"":""fit_out"",""title"":""Fit out"",""instructions"":"""",""checked"":false,""live_ready"":false,""objective"":{{""kind"":""{kind}""}}}}");
            Assert.AreEqual((TacSimKitKind.Quest, TacSimKitKind.Normal), (Kit(stage, next).Kind, Kit(stage, other).Kind));
            Assert.AreEqual(1, Panel(stage).FootPane.Column.Labeled().Count(act => act.Button.GetComponent<TacSimKitTouch>().On.Kind == TacSimKitKind.Quest));
        });

        [Test]
        public void ThePriceThatThePlayerGetsIsGreen_AndAPilotHasAPromptOfTheirOwn() => With("main-log", stage =>
        {
            stage.Hud.OpenTalk("#1", "Somebody", null, () =>
            {
                var groups = new TacSimTalkGroups();
                groups.Counter.Add(new TacSimAct { Id = "sell", Label = "Sell 1 t water ice", Price = "+97 cr", IsIncome = true, Names = "sells", Command = "x" });
                groups.Counter.Add(new TacSimAct { Id = "buy", Label = "Buy 1 t water ice", Price = "97 cr", Names = "buys", Command = "y" });
                return groups;
            });
            Color Price(string label) => stage.Hud.DetailModalButton(label).GetComponentsInChildren<Text>().Last().color;
            Assert.AreEqual((TacSimPalette.Green, TacSimPalette.Text), (Price("Sell"), Price("Buy")));
            Assert.IsTrue(Press(stage, "Sell"));
            Assert.AreNotEqual(TacSimPalette.Green, Price("Sell"), "it waits on a light ground");
            var prompt = TacSimDeskTalk.Prompt(Person(stage, "Bob"), null, TacSimNearby.Of).Single();
            Assert.AreEqual(("Bob", "Page, look or mail"), (prompt.Title, prompt.Line));
        });

        [Test]
        public void AnotherWindowOfTheGameTakesTheTalkAway_AndTheTalkTheTradeWindow() => With("person-keeper", stage =>
        {
            Assert.IsTrue(Press(stage, "Open shop: Ice and fuel"));
            Assert.AreEqual((false, true, "ice"), (stage.Hud.IsDetailModalOpen, stage.Hud.IsTradePanelOpen, stage.Game.TradeState.OpenShop?.Id));
            F(stage, Rosalind);
            Assert.AreEqual((true, false), (stage.Hud.IsDetailModalOpen, stage.Hud.IsTradePanelOpen));
        });
    }
}
