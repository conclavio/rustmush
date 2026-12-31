using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The desk of the Co-op: its terms in each state, the name of the ship, the press that signs, and where its ways lead.</summary>
    [TestFixture]
    internal sealed class TacSimCoopDeskTests
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private const string Taken = "The Registry already lists a Dray by that name.";
        private const string BadName = "A ship's name is 1 to 32 letters, digits, spaces, hyphens, apostrophes or full stops, starting with a letter.";

        // ---- The terms, without a client ----------------------------------------------------------------------

        private static JsonNode Of(string section, string changes = "{}")
        {
            var row = RecordedPortServer.Sample("port_finance.json")[section];
            foreach (var value in JsonNode.Parse(changes).AsObject()) row[value.Key] = value.Value;
            return row;
        }

        private static JsonNode Open(string changes = "{}")
        {
            var row = Of("coop_offer", @"{""can_enroll"":true,""enroll_blocked_text"":null,""pays_stake"":true}");
            foreach (var value in JsonNode.Parse(changes).AsObject()) row[value.Key] = value.Value;
            return row;
        }

        private static PortSectionView Here(JsonNode row) => row == null ? PortSectionView.NotHere : new PortSectionView(PortSectionState.Data, row);

        private static TacSimCoopCard Card(JsonNode coop, JsonNode offer, string name = "Lark", bool isQuest = false, TacSimCoopPlace at = default) =>
            TacSimCoopTerms.Card(Here(coop), Here(offer), name, isQuest, at);

        private static string Row(TacSimCoopCard card, string name) => card.Rows.Where(row => row.Name == name).Select(row => row.Value).SingleOrDefault();

        [Test]
        public void TheOfferHasAllItsTerms()
        {
            var card = Card(null, Open(@"{""share_words"":""three tenths""}"), at: new TacSimCoopPlace { PersonName = "Ilse Oduya-Brandt" });
            Assert.AreEqual((TacSimCoopStand.Offer, (string)null, "Registry & Co-op Desk, Ceres Freeport · Ilse Oduya-Brandt at the desk"), (card.Stand, card.Status, card.Line));
            CollectionAssert.AreEqual(new[]
            {
                ("Stake paid into your account", "25,000 cr"), ("Co-op share of your trading margin", "three tenths, until buyout"), ("Buyout price", "90,000 cr"),
                ("Charter lapses", "after 7 real days without a departure"), ("Your ship", "Dray, 100 t hold"), ("Free ships left", "5 of 8"),
            }, card.Rows.Select(row => (row.Name, row.Value)));
            Assert.AreEqual(("Sign on as Lark", "+coop/enroll Lark", TacSimKitKind.Normal), (card.SignOn.Label, card.SignOn.Command, card.SignOn.Kind));
            Assert.AreEqual("signs on with the Lark: the Co-op takes three tenths of the trading margin, the buyout is 90,000 cr, and it takes the ship back after 7 real days without a departure", card.SignOn.Names);
            Assert.AreEqual(TacSimKitKind.Quest, Card(null, Open(), isQuest: true).SignOn.Kind);
        }

        [TestCase(@"{""pays_stake"":false}", "Stake paid into your account", "none: your account has had its 25,000 cr")]
        [TestCase(@"{""pays_stake"":null}", "Stake paid into your account", "25,000 cr, and whether your account gets it cannot be read")]
        [TestCase(@"{""ship_class"":null,""cargo_limit_kg"":null,""free_ship_count"":0}", "Your ship", "none is free now")]
        [TestCase(@"{""ship_class"":null,""cargo_limit_kg"":null,""free_ship_count"":0}", "Free ships left", "0 of 8")]
        [TestCase(@"{""dormancy_utc_secs"":86400}", "Charter lapses", "after 1 real day without a departure")]
        [TestCase(@"{""dormancy_utc_secs"":5400}", "Charter lapses", "after 1.5 real hours without a departure")]
        [TestCase(@"{""dormancy_utc_secs"":null}", "Charter lapses", "unknown")]
        [TestCase(@"{""buyout_minor"":null}", "Buyout price", "unknown")]
        public void ATermIsSaidAsItIs(string changes, string row, string says) => Assert.AreEqual(says, Row(Card(null, Open(changes)), row));

        [Test]
        public void NobodySignsWhatIsNotSaid()
        {
            foreach (string key in new[] { "share_words", "buyout_minor", "dormancy_utc_secs" })
            {
                var act = Card(null, Open($@"{{""{key}"":null}}")).SignOn;
                Assert.IsFalse(act.IsOn, key);
                Assert.AreEqual("The server did not say all of its terms.", act.Reason, key);
            }
            var blank = Card(null, Open(), "  ").SignOn;
            Assert.AreEqual((false, "Sign on", "Give the ship a name first."), (blank.IsOn, blank.Label, blank.Reason));
            var shut = Card(null, Of("coop_offer"), "").SignOn;
            Assert.AreEqual((false, "Enrollment is signed at the Registry & Co-op Desk in Ceres Freeport."), (shut.IsOn, shut.Reason), "the reason of the server comes first");
            Assert.AreEqual("+coop/enroll Drift Barge 31", Card(null, Open(), "  Drift   Barge 31 ").SignOn.Command);
        }

        [TestCase(@"{}", TacSimCoopStand.InForce, TacSimPanelTone.Done, "Charter active · Passenger Moth · FPC-D-0403")]
        [TestCase(@"{""in_force"":false}", TacSimCoopStand.NotInForce, TacSimPanelTone.Trouble, "The charter of the Passenger Moth is not in force.")]
        [TestCase(@"{""in_force"":null}", TacSimCoopStand.Unsaid, TacSimPanelTone.Note, "Your charter of the Passenger Moth: unknown.")]
        [TestCase(@"{""status"":""buyout_pending"",""in_force"":false}", TacSimCoopStand.BuyoutPending, TacSimPanelTone.Note, "The buyout is being entered.")]
        [TestCase(@"{""status"":""graduated"",""in_force"":false,""title_is_own"":true}", TacSimCoopStand.BoughtOut, TacSimPanelTone.Done, "Bought out, and the ship is yours.")]
        [TestCase(@"{""status"":""graduated"",""in_force"":false,""title_is_own"":false}", TacSimCoopStand.BoughtOut, TacSimPanelTone.Note, "Bought out, and the ship is not yours any more.")]
        [TestCase(@"{""status"":""revoked"",""in_force"":false}", TacSimCoopStand.OfferAgain, TacSimPanelTone.Note, "The charter of the Passenger Moth (FPC-D-0403) has ended.")]
        [TestCase(@"{""record_unreadable"":true}", TacSimCoopStand.Unreadable, TacSimPanelTone.Trouble, "Your charter cannot be read.")]
        public void ACharterIsCalledWhatItIs(string changes, TacSimCoopStand stand, TacSimPanelTone tone, string says)
        {
            var card = Card(Of("coop", changes), Of("coop_offer"));
            Assert.AreEqual((stand, tone, says), (card.Stand, card.Tone, card.Status));
            bool signs = stand == TacSimCoopStand.OfferAgain || stand == TacSimCoopStand.Unreadable;
            Assert.AreEqual(signs, card.SignOn != null);
            if (!signs) Assert.AreEqual("Passenger Moth, FPC-D-0403", Row(card, "Your ship"));
        }

        [Test]
        public void ASignedCharterHasItsOwnTerms_AndOnlyTheLapseOfTheProgram()
        {
            var card = Card(Of("coop", @"{""share_words"":""a fifth"",""buyout_minor"":8000000}"), Open());
            Assert.AreEqual(("25,000 cr, paid", "a fifth, until buyout", "80,000 cr", "after 7 real days without a departure"),
                (Row(card, "Stake paid into your account"), Row(card, "Co-op share of your trading margin"), Row(card, "Buyout price"), Row(card, "Charter lapses")));
            Assert.AreEqual("none: your account has had one", Row(Card(Of("coop", @"{""stake_minor"":0}"), Open()), "Stake paid into your account"));
            var over = Card(Of("coop", @"{""status"":""graduated"",""title_is_own"":true}"), Open());
            Assert.AreEqual(("90,000 cr, paid", (string)null, (string)null), (Row(over, "Buyout price"), Row(over, "Charter lapses"), Row(over, "Co-op share of your trading margin")));
            Assert.AreEqual(null, Row(Card(Of("coop"), null), "Charter lapses"), "without a program nobody says it");
        }

        [Test]
        public void TheWayToTheShipIsForTheShipOfTheCharterThatLiesHere()
        {
            string[] Acts(TacSimCoopPlace at) => Card(Of("coop"), Open(), at: at).Ship.Select(act => $"{act.Label} = {act.Command}").ToArray();
            CollectionAssert.AreEqual(new[] { "Walk to your ship · 3 rooms = ui:walk_to x" }, Acts(new TacSimCoopPlace { HullHere = "#449", Walk = "ui:walk_to x", Rooms = 3 }));
            CollectionAssert.AreEqual(new[] { "Walk to your ship · 1 room = ui:walk_to x" }, Acts(new TacSimCoopPlace { HullHere = "#449", Walk = "ui:walk_to x", Rooms = 1 }));
            CollectionAssert.AreEqual(new[] { "Board the Passenger Moth = +ship/board" }, Acts(new TacSimCoopPlace { HullHere = "#449", IsAtBerths = true }));
            CollectionAssert.IsEmpty(Acts(new TacSimCoopPlace { HullHere = "#450", Walk = "ui:walk_to x", Rooms = 3 }), "another ship");
            CollectionAssert.IsEmpty(Acts(new TacSimCoopPlace { Walk = "ui:walk_to x", Rooms = 3 }), "it lies at another port");
            CollectionAssert.IsEmpty(Acts(new TacSimCoopPlace { HullHere = "#449" }), "no way leads there");
        }

        [Test]
        public void WhatIsNotReadIsNoOffer()
        {
            var trouble = PortSectionView.Loading;
            Assert.AreEqual(TacSimCoopStand.NotRead, TacSimCoopTerms.StandOf(PortSectionView.Loading, Here(Open())), "a charter could be there");
            Assert.AreEqual(TacSimCoopStand.NotRead, TacSimCoopTerms.StandOf(PortSectionView.NotHere, trouble));
            Assert.AreEqual(TacSimCoopStand.NoProgram, TacSimCoopTerms.StandOf(PortSectionView.NotHere, PortSectionView.NotHere));
        }

        // ---- In the client ------------------------------------------------------------------------------------

        private readonly List<string> _sent = new List<string>();

        private void With(string id, Action<ScreenStage> check)
        {
            _sent.Clear();
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            Frame(stage);
            ScreenStage.AMoment();
            stage.Server.Commands.Clear();
            stage.Server.Asked.Clear();
            check(stage);
        }

        private static void Frame(ScreenStage stage)
        {
            ((RectTransform)stage.Hud.Room.Named("TradeAndSailingTerminal").parent).sizeDelta = new Vector2(1600f, 900f);
            stage.Minds.SyncPresentationLayer();
            typeof(TacSimHudController).GetMethod("LateUpdate", Hidden).Invoke(stage.Hud, null);
        }

        private static TacSimSidePanel Panel(ScreenStage stage) => stage.Hud.CoopPanel;
        private static TacSimCoopDesk Desk(ScreenStage stage) => stage.Hud.CoopDesk;
        private static List<string> Signed(ScreenStage stage) => stage.Server.Commands.Where(line => line.StartsWith("+coop/enroll")).ToList();
        private static void Refuse(ScreenStage stage, string words) => stage.Tell("sys", JsonNode.Parse($@"[{{""text"":{JsonNode.FromString(words).ToJson()},""tag"":""error""}}]"));

        private static void Press(ScreenStage stage, string label)
        {
            ScreenStage.AMoment();
            Assert.IsTrue(Panel(stage).Press(label), label);
        }

        /// <summary>Whether all of the field with the line under it is in the part of the body that the player sees.</summary>
        private static bool SeesTheField(ScreenStage stage)
        {
            var body = Panel(stage).Body;
            var field = Desk(stage).Field.Root;
            return -field.offsetMax.y >= body.Down && -field.offsetMin.y <= body.Down + body.Room;
        }

        [Test]
        public void TwoPressesSign_AndOnlyOnce() => With("coop-sign-on", stage =>
        {
            Assert.AreEqual((TacSimPanelAccent.Amber, "First Papers at the Registry"), (Panel(stage).Page.Head.Accent, Panel(stage).Page.Head.Kicker));
            Assert.AreEqual("Registry & Co-op Desk, Ceres Freeport · Ilse Oduya-Brandt at the desk", Panel(stage).LineText.text);
            Press(stage, "Sign on");
            StringAssert.Contains("Press again to send: signs on with the Drift Barge 31", Panel(stage).Words);
            stage.Pass(400);
            CollectionAssert.IsEmpty(Signed(stage));
            Press(stage, "Sign on");
            ScreenStage.AMoment();
            Panel(stage).ButtonOf("Sign on").onClick.Invoke();
            stage.Pass(100);
            CollectionAssert.AreEqual(new[] { "+coop/enroll Drift Barge 31" }, Signed(stage));
            Assert.IsFalse(Panel(stage).ButtonOf("Sign on").interactable, "until the terms were read again");
            stage.Pass(500);
            Assert.IsTrue(stage.Server.Asked.Exists(ask => ask.Contains(@"""coop_offer""")) && stage.Server.Asked.Exists(ask => ask.Contains(@"""coop""")), "both sections");
            Assert.IsTrue(Panel(stage).ButtonOf("Sign on").interactable);
        });

        [Test]
        public void EnterInTheFieldIsAPressOfTheButton() => With("coop-sign-on", stage =>
        {
            var input = Desk(stage).Field.Input;
            void Enter()
            {
                Time.unscaledTime += 2f;
                ScreenStage.AMoment();
                ScreenStage.AMoment();
                input.onSubmit.Invoke(input.text);
            }
            Enter();
            StringAssert.Contains("Press again to send", Panel(stage).Words);
            Assert.IsTrue(input.isFocused, "the keys stay for the second one");

            // Another name is another ship, so the wait falls back.
            input.text = "Drift Barge 32";
            StringAssert.DoesNotContain("Press again to send", Panel(stage).Words);
            Assert.IsNotNull(Panel(stage).ButtonOf("Sign on as Drift Barge 32"));
            Enter();
            stage.Pass(50);
            CollectionAssert.IsEmpty(Signed(stage));
            Enter();
            stage.Pass(50);
            CollectionAssert.AreEqual(new[] { "+coop/enroll Drift Barge 32" }, Signed(stage));
        });

        [TestCase(Taken, false)]
        [TestCase(BadName, false)]
        [TestCase(BadName, true)]
        public void WhatTheServerSaysAgainstTheName_StandsWholeInSight_AndTheNameStays(string says, bool hasTerms) => With("coop-sign-on", stage =>
        {
            if (hasTerms)
            {
                Press(stage, "Read the full terms");
                stage.Pass(50);
                for (int i = 0; i < 6; i++) stage.Tell("sys", JsonNode.Parse($@"[{{""text"":""Term {i}: {string.Join(" ", Enumerable.Repeat("many words", 20))}"",""tag"":""port""}}]"));
                stage.Pass(50);
                StringAssert.Contains("THE FULL TERMS\nTerm 0:", Panel(stage).Words);
                Assert.Greater(Panel(stage).Body.Height, Panel(stage).Body.Room);
                Assert.IsFalse(SeesTheField(stage), "the player reads the terms");
            }
            Press(stage, "Sign on");
            Press(stage, "Sign on");
            Refuse(stage, says);
            stage.Pass(50);
            Assert.AreEqual((says, "Drift Barge 31", says), (Desk(stage).Refused, Desk(stage).Field.Input.text, Desk(stage).Field.Line));
            Assert.IsTrue(SeesTheField(stage), "without a hunt");
            Assert.IsTrue(Panel(stage).ButtonOf("Sign on").interactable, "and the button is back");
            stage.Pass(500);
            Frame(stage);
            Assert.IsTrue(SeesTheField(stage));

            // While the name is corrected the sentence can still be read, but it is not about this one.
            Desk(stage).Field.Input.text = "Drift Barge 33";
            Assert.IsNull(Desk(stage).Refused);
            Assert.AreEqual(says, Desk(stage).Field.Line);
            Press(stage, "Roll a name");
            Assert.AreEqual("No other ship may have it.", Desk(stage).Field.Line);
            Assert.AreNotEqual("Drift Barge 33", Desk(stage).Name);
        });

        [Test]
        public void ARefusalOfSomethingElseIsNotTakenForOneOfTheName() => With("coop-sign-on", stage =>
        {
            Refuse(stage, "I don't understand that.");
            stage.Pass(50);
            Assert.IsNull(Desk(stage).Refused);
            Press(stage, "Sign on");
            Refuse(stage, "I don't understand that.");
            stage.Pass(50);
            Assert.IsNull(Desk(stage).Refused, "nothing went out yet");
        });

        [Test]
        public void TheFieldTakesNoMoreThanANameHas_AndAnEmptyOneSignsNothing() => With("coop-sign-on", stage =>
        {
            Assert.AreEqual(32, Desk(stage).Field.Input.characterLimit);
            Desk(stage).Field.Input.text = string.Empty;
            Assert.IsFalse(Panel(stage).ButtonOf("Sign on").interactable);
            StringAssert.Contains("Give the ship a name first.", Panel(stage).Words);
        });

        [Test]
        public void WithoutAConnectionTheNameStays() => With("coop-sign-on", stage =>
        {
            stage.SetConnection(MushWsConnectionState.Reconnecting, 20.0);
            Frame(stage);
            Assert.IsFalse(Panel(stage).ButtonOf("Sign on").interactable);
            StringAssert.Contains("Reconnecting. Nothing can be sent now.", Panel(stage).Words);
            Desk(stage).Field.Input.text = "Lark";
            stage.SetConnection(MushWsConnectionState.Online, 0.0);
            Frame(stage);
            Assert.IsTrue(Panel(stage).ButtonOf("Sign on as Lark").interactable);
        });

        [Test]
        public void TheNameOutlivesThePanel_ButNoOtherCharacter() => With("coop-sign-on", stage =>
        {
            Desk(stage).Field.Input.text = "Lark";
            Assert.IsTrue(stage.Hud.TryCloseTopmostModal());
            stage.Game.ExecutePlayerCommand("ui:open_coop_enrol");
            Assert.AreEqual("Lark", Desk(stage).Field.Input.text);
            stage.Hud.ResetSessionState();
            Assert.AreEqual((false, string.Empty), (Desk(stage).IsOpen, Desk(stage).Name));
        });

        private static string[] QuickActs(ScreenStage stage) =>
            Enumerable.Range(0, 9).Select(at => stage.Hud.GetQuickActionLabelForTests(at)).Where(label => !string.IsNullOrEmpty(label)).ToArray();

        [Test]
        public void TheBarOffersAShipToThoseWhoCanSign_AndToNobodyElse()
        {
            With("coop-signed", stage =>
            {
                CollectionAssert.IsNotEmpty(QuickActs(stage));
                Assert.IsFalse(QuickActs(stage).Any(label => label.Contains("Enroll a ship")), string.Join(", ", QuickActs(stage)));
                // The charter ends while the player stands here.
                stage.Server.Frames["port.finance"]["coop"]["status"] = JsonNode.FromString("revoked");
                stage.Server.Change("port.finance/coop");
                stage.Pass(ScreenStage.SettleMs);
                Assert.IsTrue(QuickActs(stage).Any(label => label.Contains("Enroll a ship")), string.Join(", ", QuickActs(stage)));
            });
            With("coop-sign-on", stage => Assert.IsTrue(QuickActs(stage).Any(label => label.Contains("Enroll a ship")), string.Join(", ", QuickActs(stage))));
        }

        [TestCase(null, false, true)]
        [TestCase(null, true, true)]
        [TestCase(@"{""status"":""active"",""in_force"":true}", true, false)]
        [TestCase(@"{""status"":""graduated""}", true, false)]
        [TestCase(@"{""status"":""revoked""}", false, true)]
        public void WhoHasACharterDoesNotSignAnother(string coop, bool hasShip, bool can)
        {
            var view = Here(coop == null ? null : Of("coop", coop));
            Assert.AreEqual(can, TacSimCoopTerms.CanEnroll(view, hasShip));
            // Neither an old answer nor none tells of a ship that has come since.
            Assert.AreEqual(!hasShip, TacSimCoopTerms.CanEnroll(view.AsOld(0, null), hasShip));
            Assert.AreEqual(!hasShip, TacSimCoopTerms.CanEnroll(PortSectionView.Loading, hasShip));
        }

        [Test]
        public void ANewCharterTurnsThePageByItself() => With("coop-sign-on", stage =>
        {
            Press(stage, "Sign on");
            Press(stage, "Sign on");
            var mine = Of("coop", @"{""hull_name"":""Drift Barge 31"",""mark"":""FPC-D-0401""}");
            stage.Server.Frames["port.finance"]["coop"] = mine;
            stage.Server.Frames["port.finance"]["coop_offer"] = Of("coop_offer", @"{""free_ship_count"":7}");
            stage.Pass(600);
            StringAssert.Contains("Charter active · Drift Barge 31 · FPC-D-0401", Panel(stage).Words);
            StringAssert.Contains("Free ships left 7 of 8", Panel(stage).Words);
            Assert.IsNull(Panel(stage).ButtonOf("Sign on"));
            Assert.IsNull(Panel(stage).ButtonOf("Roll a name"));
            Assert.AreEqual(TacSimPanelAccent.Cyan, Panel(stage).Page.Head.Accent);
        });

        [Test]
        public void WithACharterItLeadsToTheShip_ToTheQuest_AndToTheOtherDesks() => With("coop-signed", stage =>
        {
            StringAssert.Contains("First Papers at the Registry\nGuided tour, step 1 of 8 · Turn in here", Panel(stage).Words);
            Assert.IsNotNull(Panel(stage).ButtonOf("Open quest"));
            StringAssert.Contains("Walk to your ship · 3 rooms", Panel(stage).Words);
            Assert.AreEqual("ui:walk_to room.c01_berth_gallery", Desk(stage).Card.Ship.Single().Command);
            foreach (var (label, tab) in new[] { ("Fuel and cargo at the Exchange", TradeTerminalTab.Exchange), ("Show the Co-op yard", TradeTerminalTab.Industry) })
            {
                Press(stage, label);
                Assert.AreEqual((false, true, tab), (Desk(stage).IsOpen, stage.Hud.IsTradePanelOpen, stage.Hud.ActiveTradeTab));
                stage.Hud.TryCloseTopmostModal();
                stage.Game.ExecutePlayerCommand("ui:open_coop_enrol");
            }
            stage.Pass(50);
            CollectionAssert.IsEmpty(stage.Server.Commands);
            Press(stage, "Open quest");
            Assert.IsTrue(stage.Hud.QuestJournal.IsQuestDialogOpen);
        });

        [Test]
        public void WhoLeavesTheRoomLeavesTheDesk() => With("coop-sign-on", stage =>
        {
            stage.StandIn("neighborhood.ceres_freeport", "room.c07_exchange");
            stage.Pass(300);
            Assert.IsFalse(Desk(stage).IsOpen);
        });

        [Test]
        public void ATroubledFeedSaysSo_AndCanBeAskedAgain() => With("main-log", stage =>
        {
            stage.Server.Refusal = "Too fast.";
            stage.Game.ExecutePlayerCommand("ui:open_coop_enrol");
            Frame(stage);
            StringAssert.Contains("Loading...", Panel(stage).Words);
            stage.Pass(1000);
            Frame(stage);
            StringAssert.Contains("Too fast.", Panel(stage).Words);
            Assert.IsNull(Panel(stage).ButtonOf("Sign on"));
            stage.Server.Refusal = null;
            Press(stage, "Try again");
            stage.Pass(1000);
            Frame(stage);
            StringAssert.Contains("Charter active", Panel(stage).Words);
        });
    }
}
