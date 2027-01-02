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
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>For sale and Wanted in the window, against the recorded server: the amounts, the two presses, and what comes in between.</summary>
    [TestFixture]
    internal sealed class TacSimSaleViewTests
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

        /// <summary>The whole port, For sale, a lot of 1, and no quest that has an amount of its own.</summary>
        private static void With(Action<ScreenStage> check, Action<ScreenStage> before = null, bool quest = false)
        {
            var picture = new ScreenPicture { Id = "sale", Before = before };
            using var stage = new ScreenStage(picture);
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            if (!quest) stage.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{""schema"":1,""available"":[],""completed"":[],""active"":[]}")));
            stage.Hud.OpenTerminal(TradeTerminalTab.Exchange, view: TacSimTradeView.ForSale);
            stage.Pass(ScreenStage.SettleMs);
            Frame(stage);
            Sent.Clear();
            stage.Game.OnCommandDispatched += Sent.Add;
            check(stage);
        }

        /// <summary>What the client does at the end of each frame.</summary>
        private static void Frame(ScreenStage stage)
        {
            ((RectTransform)stage.Hud.Terminal.Root.transform.parent).sizeDelta = new Vector2(1600f, 900f);
            stage.Minds.SyncPresentationLayer();
            typeof(TacSimHudController).GetMethod("LateUpdate", Hidden).Invoke(stage.Hud, null);
        }

        /// <summary>What the client sent since the window is open.</summary>
        private static readonly List<string> Sent = new List<string>();
        private static List<string> Trades => Sent.Where(TacSimTradeActs.IsTrade).ToList();
        private static JsonNode Trade(ScreenStage stage) => stage.Server.Frames["port.trade"];
        private static JsonNode Listing(ScreenStage stage, long id) => Trade(stage)["listings"].AsArray().First(row => row.Long("id") == id);

        private static void Changes(ScreenStage stage, params string[] sections)
        {
            foreach (string section in sections) stage.Server.Change($"port.trade/{section}");
            stage.Pass(ScreenStage.SettleMs);
        }

        private static void Types(ScreenStage stage, ulong id, string words)
        {
            SaleRig.Amount(stage.Hud, id).Root.GetComponentsInChildren<Button>().Single(button => button.name == TacSimSaleAmount.NumberName).onClick.Invoke();
            stage.Hud.Sale.Field.Input.text = words;
        }

        private static void Leaves(ScreenStage stage) => stage.Hud.Sale.Field.Input.onEndEdit.Invoke(stage.Hud.Sale.Field.Input.text);
        private static Button Of(ScreenStage stage, ulong id, string name) => SaleRig.Amount(stage.Hud, id).Root.GetComponentsInChildren<Button>().Single(button => button.name == name);

        /// <summary>Where the box and the button of a row lie in it, and how wide the button is.</summary>
        private static (float Box, float Act, float Wide) Place(ScreenStage stage, ulong id)
        {
            var act = SaleRig.Act(stage.Hud, id).Root;
            return (SaleRig.Amount(stage.Hud, id).Root.anchoredPosition.x, act.anchoredPosition.x, act.sizeDelta.x);
        }

        // ---- The amount ---------------------------------------------------------------------------------------

        [TestCase("17", "Buy 17 3,400 cr")]
        [TestCase(" 1,000 ", "Buy 100 20,000 cr", Description = "the hold takes 100 t")]
        [TestCase("9999", "Buy 100 20,000 cr")]
        [TestCase("0", "Buy 5 1,000 cr")]
        [TestCase("x", "Buy 5 1,000 cr")]
        [TestCase("-5", "Buy 5 1,000 cr")]
        [TestCase("2.5", "Buy 5 1,000 cr")]
        [TestCase("", "Buy 5 1,000 cr")]
        [TestCase("99999999999999", "Buy 100 20,000 cr", Description = "the field takes seven letters")]
        public void AnAmountCanBeTyped_AndWhatIsNoneChangesNothing(string typed, string reads) => With(stage =>
        {
            stage.PressNamed("ExchangeLot_5");
            Types(stage, 63, typed);
            var field = stage.Hud.Sale.Field;
            Assert.AreEqual((1f, true), (field.Root.GetComponent<CanvasGroup>().alpha, field.Root.IsChildOf(SaleRig.Amount(stage.Hud, 63).Root)));
            Assert.AreEqual((reads, true), SaleRig.Reads(stage.Hud, 63), "the button follows the words");
            Leaves(stage);
            Assert.AreEqual((reads, true), SaleRig.Reads(stage.Hud, 63));
            Assert.AreEqual((0f, string.Empty), (field.Root.GetComponent<CanvasGroup>().alpha, field.Input.text));
            Assert.AreEqual("Buy 5 500 cr", SaleRig.Reads(stage.Hud, 64).Says, "of this row alone");
            CollectionAssert.IsEmpty(Trades);
        });

        /// <summary>
        /// The mouse comes down on the button of a row. The engine takes the keys from the field first, then it tells the button, and the click counts
        /// when the mouse comes up.
        /// </summary>
        private static void Clicks(ScreenStage stage, ulong id, Action meanwhile = null)
        {
            var field = stage.Hud.Sale.Field.Input;
            if (field.isFocused)
            {
                field.DeactivateInputField();
                Leaves(stage);
            }
            var button = SaleRig.Act(stage.Hud, id).Button;
            var touch = button.GetComponent<TacSimKitTouch>();
            touch.OnPointerDown(null);
            meanwhile?.Invoke();
            touch.OnPointerUp(null);
            button.onClick.Invoke();
        }

        private static readonly Action<ScreenStage> HasFittings = stage => FullHoldFeed.Load(Trade(stage), 100, FullHoldFeed.Lot("industrial_parts", "yard fittings, crated", 20, "purchased", null));

        [Test]
        public void EachKeyChangesTheButton_AndDrawsItsRowAlone_AndTheFieldKeepsItsKeys() => With(stage =>
        {
            var (field, list) = (stage.Hud.Sale.Field.Input, stage.Hud.Sale.List);
            SaleRig.AMoment();
            Types(stage, 63, "1");
            Assert.AreEqual("Buy 1 200 cr", SaleRig.Reads(stage.Hud, 63).Says);
            var at = Place(stage, 63);
            string Others() => string.Join("\n", SaleRig.Rows(stage.Hud).Where(row => !row.Contains("#63")));
            string others = Others();
            foreach (var (words, caret, reads) in new[] { ("17", 2, "Buy 17 3,400 cr"), ("1x7", 2, "Buy 17 3,400 cr"), ("167", 2, "Buy 100 20,000 cr"), ("67", 0, "Buy 67 13,400 cr"), ("", 0, "Buy 67 13,400 cr"), ("0", 1, "Buy 67 13,400 cr"), ("4", 1, "Buy 4 800 cr") })
            {
                int written = list.Table.WrittenRows, drawn = list.Drawings;
                field.caretPosition = caret;
                field.text = words;
                Assert.AreEqual((reads, true), SaleRig.Reads(stage.Hud, 63), words);
                Assert.AreEqual((true, caret, words, stage.Hud.Sale.Field.Root.parent), (field.isFocused, field.caretPosition, field.text, (Transform)SaleRig.Amount(stage.Hud, 63).Root), words);
                Assert.LessOrEqual(list.Table.WrittenRows - written, 1, words);
                Assert.AreEqual(drawn, list.Drawings, "the rest of the table is not drawn");
                Assert.AreEqual(at, Place(stage, 63), "nothing moves");
                StringAssert.Contains(reads, stage.Hud.Sale.Words);
                Assert.AreEqual(SaleRig.Amount(stage.Hud, 63).Says, ((Text)field.placeholder).text, "an empty field shows what the button takes");
            }
            Assert.AreEqual(others, Others());
            Assert.IsFalse(stage.Hud.Sale.Desk.IsHeld, "so the button can be pressed at once");
        });

        /// <summary>One click sells, and nobody can bring that back. So it needs no hold: the click that ends the typing sells what the button read before.</summary>
        [TestCase("12", "+market/sell 18=12")]
        [TestCase("500", "+market/sell 18=20")]
        [TestCase("7x", "+market/sell 18=5")]
        public void TheClickThatEndsTheTypingSellsWhatTheButtonRead(string typed, string line) => With(stage =>
        {
            stage.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            stage.PressNamed("ExchangeLot_5");
            SaleRig.AMoment();
            Types(stage, 18, typed);
            string read = SaleRig.Reads(stage.Hud, 18).Says;
            StringAssert.StartsWith($"Sell {line.Split('=')[1]} +", read);
            Clicks(stage, 18, () => Assert.AreEqual(read, SaleRig.Reads(stage.Hud, 18).Says, "the end of the typing changes nothing"));
            CollectionAssert.AreEqual(new[] { line }, Trades);
        }, HasFittings);

        /// <summary>There can be more of it by then than when it was typed.</summary>
        [Test]
        public void TheEndOfTheTypingDoesNotWorkItOutAnew() => With(stage =>
        {
            stage.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            Types(stage, 18, "500");
            HasNow(stage, 30);
            StringAssert.StartsWith("Sell 20 +", SaleRig.Reads(stage.Hud, 18).Says);
            SaleRig.AMoment();
            Clicks(stage, 18);
            CollectionAssert.AreEqual(new[] { "+market/sell 18=20" }, Trades);
        }, HasFittings);

        private static void HasNow(ScreenStage stage, int tonnes)
        {
            FullHoldFeed.Load(Trade(stage), 100, FullHoldFeed.Lot("industrial_parts", "yard fittings, crated", tonnes, "purchased", null));
            Changes(stage, "ship");
        }

        [Test]
        public void AnAnswerThatComesWhileTheMouseIsDownSellsNothingElse() => With(stage =>
        {
            stage.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            stage.PressNamed("ExchangeLot_25");
            SaleRig.AMoment();
            StringAssert.StartsWith("Sell 20 +", SaleRig.Reads(stage.Hud, 18).Says);
            Clicks(stage, 18, () => HasNow(stage, 12));
            StringAssert.StartsWith("Sell 12 +", SaleRig.Reads(stage.Hud, 18).Says);
            CollectionAssert.IsEmpty(Trades);
            SaleRig.AMoment();
            Clicks(stage, 18);
            CollectionAssert.AreEqual(new[] { "+market/sell 18=12" }, Trades);
        }, HasFittings);

        [Test]
        public void AnotherAmountTakesBackTheFirstPress_AndTheFieldStaysOpen() => With(stage =>
        {
            stage.PressNamed("ExchangeLot_5");
            SaleRig.Press(stage.Hud, 63);
            Assert.AreEqual("Confirm 1,000 cr", SaleRig.Reads(stage.Hud, 63).Says);
            Types(stage, 63, "6");
            Assert.AreEqual(("Buy 6 1,200 cr", true), (SaleRig.Reads(stage.Hud, 63).Says, stage.Hud.Sale.Field.Input.isFocused));
            StringAssert.DoesNotContain("Press again", stage.Hud.Sale.Words);
            SaleRig.AMoment();
            Clicks(stage, 63);
            Assert.AreEqual("Confirm 1,200 cr", SaleRig.Reads(stage.Hud, 63).Says, "the click that ends the typing asks for this amount");
            CollectionAssert.IsEmpty(Trades);
        });

        [TestCase(TacSimTradeView.ForSale)]
        [TestCase(TacSimTradeView.Wanted)]
        public void BeforeTheBoxOfTheAmountIsAirForTheFigureAndItsHead(TacSimTradeView view) => With(stage =>
        {
            stage.Hud.Exchange.Pick(view);
            ulong id = view == TacSimTradeView.ForSale ? 63UL : 18UL;
            var part = SaleRig.Amount(stage.Hud, id).Root;
            var row = (RectTransform)part.parent;
            float Ends(IEnumerable<RectTransform> all) => all.Where(one => one != null && one.gameObject.activeSelf && one.offsetMax.x <= part.anchoredPosition.x).Max(one => one.offsetMax.x);
            Assert.AreEqual(20f, part.anchoredPosition.x - Ends(row.GetComponentsInChildren<Text>().Where(text => text.transform.parent == row).Select(text => text.rectTransform)), 0.01f);
            var head = (RectTransform)Part(stage, "SaleList").Find("TableHead");
            Assert.AreEqual(20f, part.anchoredPosition.x - Ends(head.Cast<Transform>().Select(one => (RectTransform)one).Where(one => one.GetComponent<Text>() != null)), 0.01f);
        }, HasFittings);

        private static Transform Part(ScreenStage stage, string name) => stage.Hud.GetComponentsInChildren<Transform>(true).First(one => one.name == name);

        [Test]
        public void TheFieldGoesWhereTheNextNumberIsPressed_AndWithItsRow() => With(stage =>
        {
            Types(stage, 63, "17");
            Leaves(stage);
            Types(stage, 64, "4");
            var field = stage.Hud.Sale.Field;
            Assert.IsTrue(field.Root.IsChildOf(SaleRig.Amount(stage.Hud, 64).Root));
            Leaves(stage);
            Assert.AreEqual(("Buy 17 3,400 cr", "Buy 4 400 cr"), (SaleRig.Reads(stage.Hud, 63).Says, SaleRig.Reads(stage.Hud, 64).Says));
            Types(stage, 64, "9");
            stage.Hud.Exchange.Find("metal concentrate");
            Assert.AreEqual(0f, field.Root.GetComponent<CanvasGroup>().alpha, "the row is gone");
            stage.Hud.Exchange.Find(string.Empty);
            Assert.AreEqual(0f, field.Root.GetComponent<CanvasGroup>().alpha);
        });

        [Test]
        public void TheFirstEscLeavesTheField_AndTheNextOneClosesTheWindow() => With(stage =>
        {
            var before = EventSystem.current;
            var events = new GameObject("Events").AddComponent<EventSystem>();
            EventSystem.current = events;
            try
            {
                Types(stage, 63, "17");
                stage.Hud.Sale.Field.Input.ActivateInputField();
                stage.Hud.NoteWhoHasTheKeys();
                Frame(stage);
                // The engine takes the keys away, and tells the field, before the client hears of the key.
                stage.Hud.Sale.Field.Input.DeactivateInputField();
                Leaves(stage);
                stage.Hud.HandleEscape();
                Assert.AreEqual((true, "Buy 17 3,400 cr"), (stage.Hud.IsTradePanelOpen, SaleRig.Reads(stage.Hud, 63).Says));
                Frame(stage);
                stage.Hud.HandleEscape();
                Assert.IsFalse(stage.Hud.IsTradePanelOpen);
            }
            finally
            {
                EventSystem.current = before;
                UnityEngine.Object.DestroyImmediate(events.gameObject);
            }
        });

        [Test]
        public void OneMoreAndOneLessMoveNothingUnderTheMouse() => With(stage =>
        {
            stage.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            var at = Place(stage, 18);
            Assert.IsFalse(Of(stage, 18, TacSimSaleAmount.LessName).interactable);
            for (int amount = 2; amount <= 17; amount++)
            {
                Of(stage, 18, TacSimSaleAmount.MoreName).onClick.Invoke();
                StringAssert.StartsWith($"Sell {amount} +", SaleRig.Reads(stage.Hud, 18).Says);
                Assert.AreEqual(at, Place(stage, 18), $"at {amount}");
            }
            for (int amount = 16; amount >= 15; amount--)
            {
                Of(stage, 18, TacSimSaleAmount.LessName).onClick.Invoke();
                StringAssert.StartsWith($"Sell {amount} +", SaleRig.Reads(stage.Hud, 18).Says);
            }
            SaleRig.Press(stage.Hud, 18);
            CollectionAssert.AreEqual(new[] { "+market/sell 18=15" }, Trades);
            Assert.AreEqual(at, Place(stage, 18), "nor when it has gone");
        }, stage => FullHoldFeed.Load(Trade(stage), 100, FullHoldFeed.Lot("industrial_parts", "yard fittings, crated", 20, "purchased", null)));

        [Test]
        public void FromALotThatHasNoRoomOnePressLeadsToTheMostThatHas() => With(stage =>
        {
            stage.PressNamed("ExchangeLot_25");
            Assert.AreEqual(("Room for 12 t", false), SaleRig.Reads(stage.Hud, 63));
            Assert.IsFalse(Of(stage, 63, TacSimSaleAmount.MoreName).interactable);
            Of(stage, 63, TacSimSaleAmount.LessName).onClick.Invoke();
            Assert.AreEqual(("Buy 12 2,400 cr", true), SaleRig.Reads(stage.Hud, 63));
        }, stage => Trade(stage)["ship"]["stowage"]["cargo_kg"] = JsonNode.FromLong(88_000));

        [Test]
        public void ALotThatIsPickedEndsTheTypedAmounts_AndSoDoesAnotherCharacter() => With(stage =>
        {
            Types(stage, 63, "17");
            Leaves(stage);
            stage.PressNamed("ExchangeLot_5");
            Assert.AreEqual("Buy 5 1,000 cr", SaleRig.Reads(stage.Hud, 63).Says);
            Types(stage, 63, "17");
            Leaves(stage);
            Types(stage, 64, "9");
            stage.Hud.ResetSessionState();
            Assert.AreEqual((0f, string.Empty), (stage.Hud.Sale.Field.Root.GetComponent<CanvasGroup>().alpha, stage.Hud.Sale.Words));
            Assert.AreEqual(1, stage.Hud.GetListingEffectiveQuantityForTests(63));
        });

        [Test]
        public void AnAmountThatWasTypedNeverGrowsByItself_AndShrinksWithTheStock() => With(stage =>
        {
            Types(stage, 63, "9999");
            Leaves(stage);
            Assert.AreEqual("Buy 12 2,400 cr", SaleRig.Reads(stage.Hud, 63).Says);
            Trade(stage)["ship"]["stowage"]["cargo_kg"] = JsonNode.FromLong(10_000);
            Changes(stage, "ship");
            Assert.AreEqual("Buy 12 2,400 cr", SaleRig.Reads(stage.Hud, 63).Says);
            Listing(stage, 63)["available_qty"] = JsonNode.FromLong(7);
            Changes(stage, "listings");
            Assert.AreEqual("Buy 7 1,400 cr", SaleRig.Reads(stage.Hud, 63).Says);
        }, stage => Trade(stage)["ship"]["stowage"]["cargo_kg"] = JsonNode.FromLong(88_000));

        [Test]
        public void AtAnotherPortNothingThatWasSetHereHolds() => With(stage =>
        {
            Types(stage, 63, "17");
            Leaves(stage);
            Trade(stage)["venue"] = JsonNode.FromString("stickney");
            Changes(stage, "listings", "ship");
            Assert.AreEqual(("stickney", 1), (stage.Hud.Trade.ActiveVenue, stage.Hud.GetListingEffectiveQuantityForTests(63)));
        });

        [Test]
        public void AnotherViewBeginsAtItsTop() => With(stage =>
        {
            var list = stage.Hud.Sale.List;
            var content = (RectTransform)list.Table.PartOf("Listing_63").Root.parent.parent.parent;
            content.anchoredPosition = new Vector2(content.anchoredPosition.x, 40f);
            var small = new Vector2(1066f, 300f);
            stage.Hud.Sale.Draw(TacSimTradeView.ForSale, small);
            Assert.AreEqual(40f, list.Down, 0.01f, "the same rows stay where they are read");
            stage.Hud.Sale.Draw(TacSimTradeView.Wanted, small);
            Assert.AreEqual(0f, list.Down);
        });

        // ---- The two presses ----------------------------------------------------------------------------------

        [Test]
        public void ADoubleClickOnAPurchaseBuysOnce_AndASecondOneNothing() => With(stage =>
        {
            SaleRig.Press(stage.Hud, 63);
            for (int i = 0; i < 4; i++) SaleRig.Act(stage.Hud, 63).Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+market/buy #63=1 go max=20000" }, Trades);
            Assert.AreEqual(("Sent", false), SaleRig.Reads(stage.Hud, 63));
            SaleRig.Press(stage.Hud, 64);
            SaleRig.Press(stage.Hud, 64);
            Assert.AreEqual(2, Trades.Count, "another offer can go meanwhile");
        });

        [Test]
        public void APriceThatMovesBetweenThePressesAsksAgain() => With(stage =>
        {
            SaleRig.Press(stage.Hud, 63);
            Assert.AreEqual("Confirm 200 cr", SaleRig.Reads(stage.Hud, 63).Says);
            Listing(stage, 63)["unit_price_minor"] = JsonNode.FromLong(20_100);
            Changes(stage, "listings");
            Assert.AreEqual(("Buy 1 201 cr", true), SaleRig.Reads(stage.Hud, 63));
            SaleRig.Press(stage.Hud, 63);
            CollectionAssert.IsEmpty(Trades);
            SaleRig.Press(stage.Hud, 63);
            CollectionAssert.AreEqual(new[] { "+market/buy #63=1 go max=20100" }, Trades);
        });

        [Test]
        public void AStockThatShrinksBelowTheAmountBuysWhatIsThere_AndAsksAgain() => With(stage =>
        {
            stage.PressNamed("ExchangeLot_25");
            SaleRig.Press(stage.Hud, 63);
            Listing(stage, 63)["available_qty"] = JsonNode.FromLong(3);
            Changes(stage, "listings");
            Assert.AreEqual(("Buy 3 600 cr", true), SaleRig.Reads(stage.Hud, 63));
            SaleRig.Press(stage.Hud, 63);
            CollectionAssert.IsEmpty(Trades);
            Trade(stage)["listings"].AsArray().Remove(Listing(stage, 63));
            Changes(stage, "listings");
            Assert.IsNull(SaleRig.Row(stage.Hud, 63));
            CollectionAssert.IsEmpty(Trades);
        });

        [Test]
        public void APageThatComesWhileARowWaitsLeavesItWhereItIs() => With(stage =>
        {
            var list = stage.Hud.Sale.List;
            void Page(string good, long id)
            {
                var more = Trade(stage).Clone();
                var row = Listing(stage, 72).Clone();
                row["id"] = JsonNode.FromLong(id);
                row["good"] = row["good_label"] = JsonNode.FromString(good);
                more["listings"] = JsonNode.NewArray();
                more["listings"].Add(row);
                more["next_after"] = JsonNode.Null;
                stage.Server.Frames["port.trade after"] = more;
                Trade(stage)["next_after"] = JsonNode.FromLong(9);
            }
            // Further down in the list, with the row still to be seen.
            var content = list.Table.PartOf("Listing_63").Root.parent.parent.parent as RectTransform;
            content.anchoredPosition = new Vector2(content.anchoredPosition.x, 60f);
            float Seen() => list.Table.TopOf("Listing_63").Value - list.Down;
            SaleRig.Press(stage.Hud, 63);
            float at = Seen();
            // Its rows stand above the one that waits.
            Page("carbonado", 8);
            Changes(stage, "listings");
            stage.Pass(ScreenStage.SettleMs);
            Assert.IsNotNull(SaleRig.Row(stage.Hud, 8));
            Assert.AreEqual("Confirm 200 cr", SaleRig.Reads(stage.Hud, 63).Says);
            Assert.AreEqual(at, Seen(), 0.01f);
            Assert.IsTrue(stage.Hud.Sale.Desk.IsHeld, "another row can lie under the mouse");
            SaleRig.Act(stage.Hud, 8).Button.onClick.Invoke();
            Assert.AreEqual("Confirm 200 cr", SaleRig.Reads(stage.Hud, 63).Says, "so that press did nothing");
            SaleRig.Act(stage.Hud, 63).Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+market/buy #63=1 go max=20000" }, Trades, "the one that waits can go");
        }, stage => Trade(stage)["next_after"] = JsonNode.Null);

        [Test]
        public void ANewAnswerAboutTheTripDoesNotDropTheFirstPress() => With(stage =>
        {
            stage.PressNamed("ExchangeLot_25");
            SaleRig.Press(stage.Hud, 63);
            Assert.AreEqual("Confirm 5,000 cr", SaleRig.Reads(stage.Hud, 63).Says);
            StringAssert.EndsWith("for 5,000 cr", SaleRig.Row(stage.Hud, 63));
            stage.Hud.Trade.PickTrip("stickney");
            stage.Hud.DrawTerminal();
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.EndsWith("for 5,000 cr. Then 700 cr stay; fuel and stores for Stickney Yards cost 2,180 cr as the ship is loaded now.", SaleRig.Row(stage.Hud, 63));
            Assert.AreEqual("Confirm 5,000 cr", SaleRig.Reads(stage.Hud, 63).Says);
            SaleRig.Press(stage.Hud, 63);
            Assert.AreEqual(1, Trades.Count);
        }, stage => Trade(stage)["balance_minor"] = JsonNode.FromLong(570_000));

        [Test]
        public void ARefusalStandsWholeUnderItsRow_UntilTheNextPress() => With(stage =>
        {
            const string words = "Price moved: Freeport Exchange now asks 201.00cr for 1 metals (above your 200.00cr limit). Refresh the board and buy again.";
            SaleRig.Press(stage.Hud, 63);
            SaleRig.Press(stage.Hud, 63);
            stage.Tell("sys", JsonNode.Parse($@"[{{""text"":""{words}"",""tag"":""error""}}]"));
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.EndsWith(" | " + words, SaleRig.Row(stage.Hud, 63));
            StringAssert.DoesNotContain(words, SaleRig.Row(stage.Hud, 64));
            Assert.AreEqual(("Buy 1 200 cr", true), SaleRig.Reads(stage.Hud, 63), "the board was read again");
            SaleRig.Press(stage.Hud, 64);
            StringAssert.DoesNotContain("Price moved", stage.Hud.Sale.Words);
        });

        [Test]
        public void WithoutAConnectionTheReasonStandsOnce_AndNothingGoes() => With(stage =>
        {
            SaleRig.Press(stage.Hud, 63);
            stage.SetConnection(MushWsConnectionState.Reconnecting, 14.0);
            stage.Hud.Sale.Desk.Tick();
            string why = stage.Hud.WhyNothingGoes;
            Assert.IsNotEmpty(why);
            Assert.AreEqual(1, stage.Hud.Sale.Words.Split('\n').Count(line => line.Contains(why)));
            Assert.AreEqual(("Buy 1 200 cr", false), SaleRig.Reads(stage.Hud, 63));
            SaleRig.Press(stage.Hud, 63);
            CollectionAssert.IsEmpty(Trades);
            Assert.IsFalse(stage.Hud.Sale.LoadMore.Button.interactable);
            // The amounts are the player's own, and can still be set.
            Types(stage, 63, "17");
            Leaves(stage);
            stage.SetConnection(MushWsConnectionState.Online, 0.0);
            stage.Hud.Sale.Desk.Tick();
            Assert.AreEqual(("Buy 17 3,400 cr", true), SaleRig.Reads(stage.Hud, 63));
        });

        [Test]
        public void WhileARunGoesItIsSaidOnce_AndNoOtherTradeCanBeSent() => With(stage =>
        {
            stage.Hud.BatchQueue.Enqueue(new[] { "+market/buy #65=1 go max=4000", "+market/buy #66=1 go max=1000" }, _ => { });
            stage.Hud.DrawTerminal();
            Assert.AreEqual("A run of trades is on its way. It goes on by itself.", stage.Hud.Sale.Words.Split('\n')[0]);
            Assert.AreEqual(("Buy 1 200 cr", false), SaleRig.Reads(stage.Hud, 63));
            stage.Hud.BatchQueue.Stop(null);
            stage.Hud.DrawTerminal();
            Assert.IsTrue(SaleRig.Reads(stage.Hud, 63).IsOn);
        });

        // ---- Over the table and under it ----------------------------------------------------------------------

        [Test]
        public void WithoutAShipHereALockerIsOpenedOnOnePress_AndTheRowsCanBeBought() => With(stage =>
        {
            Assert.AreEqual(("No locker", false), SaleRig.Reads(stage.Hud, 63));
            SaleRig.AMoment();
            stage.Hud.Sale.ActOf("Buys need a locker").Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+locker/open" }, Sent);
            Assert.AreEqual("Sent", stage.Hud.Sale.ActOf("Buys need a locker").Says);
            Trade(stage)["locker"]["open"] = JsonNode.FromBool(true);
            stage.Pass(ScreenStage.SettleMs);
            stage.Pass(ScreenStage.SettleMs);
            Assert.IsNull(stage.Hud.Sale.ActOf("Buys need a locker"));
            Assert.AreEqual(("Buy 1 200 cr", true), SaleRig.Reads(stage.Hud, 63));
            stage.PressNamed("ExchangeLot_25");
            Assert.AreEqual("Room for 20 t", SaleRig.Reads(stage.Hud, 63).Says);
        }, stage => Trade(stage)["ship"]["port"] = JsonNode.FromString("stickney_port"));

        [Test]
        public void AboardThereIsNoTable_AndOneActLeadsAshore() => With(stage =>
        {
            foreach (string key in new[] { "venue", "port_name", "locker" }) Trade(stage)[key] = JsonNode.Null;
            Trade(stage)["aboard_docked_port"] = JsonNode.FromString("Ceres Freeport");
            Trade(stage)["listings"] = JsonNode.NewArray();
            SaleRig.AMoment();
            Changes(stage, "listings", "ship");
            Assert.AreEqual((TacSimTradeView.ForSale, "You are aboard. | Step ashore to trade"), (stage.Hud.Exchange.View, stage.Hud.Sale.Words));
            var ashore = stage.Hud.Sale.ActOf("You are aboard.").Button;
            ashore.onClick.Invoke();
            CollectionAssert.IsEmpty(Sent, "it has just come, and can lie under the mouse");
            SaleRig.AMoment();
            ashore.onClick.Invoke();
            ashore.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+ship/leave" }, Sent);

            Trade(stage)["ship"]["voyage"] = JsonNode.Parse(@"{""status"":""departing"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards""}");
            for (int i = 0; i < 6; i++) SaleRig.AMoment();
            Changes(stage, "ship");
            Assert.AreEqual("You are aboard. | Under way", stage.Hud.Sale.Words);
            Trade(stage)["aboard_docked_port"] = JsonNode.Null;
            Changes(stage, "ship");
            Assert.AreEqual("There is no market here.", stage.Hud.Sale.Words);
        });

        [Test]
        public void TheTopUpOfThePickedTripStandsInTheFoot_AndItsDeedGrowsUpOverIt() => With(stage =>
        {
            var sale = stage.Hud.Sale;
            Assert.IsEmpty(sale.TopUp.Says, "nobody picked a trip");
            stage.Hud.Trade.PickTrip("stickney");
            stage.Hud.DrawTerminal();
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual("Top up for Stickney Yards 2,180 cr", sale.TopUp.Says);
            float Bottom() => ((RectTransform)sale.TopUp.Root.parent).offsetMax.y + sale.TopUp.Root.anchoredPosition.y;
            float at = Bottom();
            SaleRig.AMoment();
            sale.TopUp.Button.onClick.Invoke();
            Assert.AreEqual("Confirm 2,180 cr", sale.TopUp.Says);
            StringAssert.Contains("Press again to send: buys 52 t of reaction mass and 10 crew-days of provisions for 2,180 cr", sale.Words);
            Assert.AreEqual(at, Bottom(), 0.01f, "the button stays under the mouse");
            sale.TopUp.Button.onClick.Invoke();
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.StartsWith("+market/buy #65=52 ", Trades[0]);
            stage.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            Assert.IsEmpty(sale.TopUp.Says, "it is for what is for sale");
        });

        [Test]
        public void WhatTheServerSaysAgainstTheSuppliesStandsWholeOverTheirButton_UntilTheNextPress() => With(stage =>
        {
            const string words = "That price has moved, so nothing was bought.";
            var sale = stage.Hud.Sale;
            stage.Hud.Trade.PickTrip("stickney");
            stage.Hud.DrawTerminal();
            stage.Pass(ScreenStage.SettleMs);
            float Bottom() => ((RectTransform)sale.TopUp.Root.parent).offsetMax.y + sale.TopUp.Root.anchoredPosition.y;
            float at = Bottom();
            for (int press = 0; press < 2; press++)
            {
                SaleRig.AMoment();
                sale.TopUp.Button.onClick.Invoke();
            }
            Assert.AreEqual(1, Trades.Count);
            stage.Tell("sys", JsonNode.Parse($@"[{{""text"":""{words}"",""tag"":""error""}}]"));
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.Contains(sale.Words.Split('\n'), words);
            Assert.AreEqual(at, Bottom(), 0.01f, "it grows up over the button");
            stage.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            StringAssert.DoesNotContain(words, sale.Words);
        });

        /// <summary>No hint tells that a sale can go again, so whoever shows it asks.</summary>
        [Test]
        public void ASaleThatHasToWaitIsReadAgainWhileItIsSeen_AndCanGoThen() => With(stage =>
        {
            int Asked() => stage.Server.Asked.Count(ask => ask == @"port.trade {""sections"":[""ship""]}");
            void Moments(int seconds)
            {
                for (int i = 0; i < seconds; i++)
                {
                    SaleRig.AMoment();
                    stage.Pass(ScreenStage.SettleMs);
                    stage.Hud.Sale.Follow();
                }
            }
            Moments(12);
            int before = Asked();
            Moments(12);
            Assert.AreEqual(before, Asked(), "For sale shows no sale that waits");
            stage.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            Assert.IsFalse(SaleRig.Reads(stage.Hud, 18).IsOn);
            StringAssert.EndsWith(FullHoldFeed.TooManySales, SaleRig.Row(stage.Hud, 18));
            Moments(12);
            Assert.Greater(Asked(), before);
            FullHoldFeed.Load(Trade(stage), 100, FullHoldFeed.Held("industrial_parts", 20, 52_000, FullHoldFeed.Bid(18, 60_000, 5_166)));
            Moments(12);
            Assert.IsTrue(SaleRig.Reads(stage.Hud, 18).IsOn, "without a word of the server that something changed");
            before = Asked();
            Moments(12);
            Assert.AreEqual(before, Asked(), "nothing waits any more");
        }, stage => FullHoldFeed.Load(Trade(stage), 100, FullHoldFeed.Held("industrial_parts", 20, 52_000, FullHoldFeed.Bid(18, 60_000, 5_166, FullHoldFeed.TooManySales, waits: true))));

        [Test]
        public void GoodsInTheLockerHereAreHeld_ThoughASaleTakesFromTheHold() => With(stage =>
        {
            stage.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            StringAssert.Contains(" | 20 t | in your locker", SaleRig.Row(stage.Hud, 18));
            StringAssert.DoesNotContain("none", SaleRig.Row(stage.Hud, 18));
            Assert.IsNull(SaleRig.Act(stage.Hud, 18), "nothing of it can go from there");
            stage.Hud.Exchange.Pick(TacSimTradeView.ForSale);
            StringAssert.Contains(" · you hold 3 t · in your locker: 7 t · ", SaleRig.Row(stage.Hud, 63));
            HasNow(stage, 5);
            stage.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            StringAssert.Contains(" | 5 t | ", SaleRig.Row(stage.Hud, 18));
            StringAssert.DoesNotContain("locker", SaleRig.Row(stage.Hud, 18), "what can be sold here goes first");
        }, stage =>
        {
            FullHoldFeed.Load(Trade(stage), 100, FullHoldFeed.Lot("metals", "metal concentrate", 3, "purchased", null));
            Trade(stage)["locker"]["open"] = JsonNode.FromBool(true);
            Trade(stage)["locker"]["items"] = JsonNode.NewArray();
            Trade(stage)["locker"]["items"].Add(FullHoldFeed.Lot("industrial_parts", "yard fittings, crated", 20, "purchased", null));
            Trade(stage)["locker"]["items"].Add(FullHoldFeed.Lot("metals", "metal concentrate", 7, "purchased", null));
        });

        /// <summary>In another shop the quest has a row that is for sale, or one that is wanted. Its `Open shop` leads to that row from either view.</summary>
        [TestCase("market_sale", "industrial_parts", 18UL, TacSimTradeView.Wanted)]
        [TestCase("market_purchase", "metals", 63UL, TacSimTradeView.ForSale)]
        public void TheShopOfTheQuestOpensOnItsRow(string kind, string good, ulong id, TacSimTradeView view) => With(stage =>
        {
            stage.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(
                $@"{{""schema"":1,""available"":[],""completed"":[],""active"":[{{""key"":""a/quest"",""title"":""A sample"",""checkpoints"":[{{""id"":""trade"",""title"":""Trade it"",""checked"":false,""live_ready"":false,
                    ""objective"":{{""kind"":""{kind}"",""market"":""ceres"",""commodity"":""{good}"",""quantity"":10}}}}]}}]}}")));
            foreach (var from in new[] { TacSimTradeView.ForSale, TacSimTradeView.Wanted })
            {
                stage.Hud.OpenTerminal(TradeTerminalTab.Exchange, "ice", from);
                SaleRig.AMoment();
                var open = stage.Hud.Sale.ActOf("Your quest's ");
                Assert.AreEqual(("Open shop", TacSimKitKind.Way), (open.Says, open.Kind), from.ToString());
                open.Button.onClick.Invoke();
                Assert.AreEqual(view, stage.Hud.Exchange.View);
                StringAssert.Contains(" | for the quest: ", SaleRig.Row(stage.Hud, id));
            }
        });

        [Test]
        public void TheFootSaysWhereThePricesOfOtherPortsComeFrom_AndWhatIsOffTheFigureOfASale() => With(stage =>
        {
            StringAssert.EndsWith("What other ports pay is from the bulletin of the day.", stage.Hud.Sale.Words);
            StringAssert.DoesNotContain("what you get", stage.Hud.Sale.Words);
            stage.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            StringAssert.Contains("The figure on Sell is about what you get: what the port and the Co-op take is off it.", stage.Hud.Sale.Words, "a chartered ship");
        }, stage => FullHoldFeed.Load(Trade(stage), 100, FullHoldFeed.Lot("industrial_parts", "yard fittings, crated", 20, "purchased", null)));

        [Test]
        public void WithoutABulletinTheFootSaysThatThePricesAreMissing() => With(stage =>
            StringAssert.EndsWith("The bulletin was not read, so no row says what other ports pay.", stage.Hud.Sale.Words), stage => Trade(stage)["market_bulletins"] = JsonNode.Null);

        [Test]
        public void TheShopOfTheSearchOpensWithTheSearch() => With(stage =>
        {
            stage.Hud.Exchange.Pick(TacSimTradeView.Wanted);
            stage.Hud.Exchange.Find("star");
            SaleRig.AMoment();
            stage.Hud.Sale.List.Table.ButtonOf("ShopGroup_assay").Button.onClick.Invoke();
            Assert.AreEqual(("assay", "star"), (stage.Hud.Trade.OpenShopId, stage.Hud.Exchange.Search));
            SaleRig.AMoment();
            stage.Press("Whole port");
            Assert.IsNull(stage.Hud.Trade.OpenShopId);
        }, stage =>
        {
            var bid = Listing(stage, 18).Clone();
            bid["id"] = JsonNode.FromLong(8);
            bid["good"] = JsonNode.FromString("star_iron_ore");
            bid["good_label"] = JsonNode.FromString("star iron");
            bid["shop"] = JsonNode.FromString("assay");
            Trade(stage)["listings"].Add(bid);
            Trade(stage)["next_after"] = JsonNode.Null;
        });

        [Test]
        public void TheTableEndsOverTheFoot_AndTheViewFitsItsRoom() => With(stage =>
        {
            var sale = stage.Hud.Sale;
            foreach (var size in new[] { new Vector2(1066f, 617f), new Vector2(1599f, 617f), new Vector2(1386f, 797f), new Vector2(1066f, 560f) })
                foreach (var view in new[] { TacSimTradeView.ForSale, TacSimTradeView.Wanted })
                {
                    sale.Draw(view, size);
                    var box = stage.Hud.GetComponentsInChildren<RectTransform>(true).First(one => one.name == "SaleList");
                    var foot = stage.Hud.GetComponentsInChildren<RectTransform>(true).First(one => one.name == "SaleFoot");
                    Assert.AreEqual(size.x, box.sizeDelta.x);
                    float under = -box.offsetMin.y;
                    if (foot.gameObject.activeSelf)
                    {
                        Assert.LessOrEqual(under, -foot.offsetMax.y, $"{view} at {size}");
                        Assert.AreEqual(size.y, -foot.offsetMin.y, 0.01f);
                    }
                    else Assert.AreEqual(size.y, under, 0.01f);
                    foreach (var act in sale.List.Table.Standing.Where(row => row.Key.StartsWith("Listing_")).Select(row => sale.List.Table.ButtonOf(row.Key)).Where(act => act != null))
                        Assert.LessOrEqual(act.Root.anchoredPosition.x + act.Root.sizeDelta.x, size.x - 7.99f);
                }
        });
    }
}
