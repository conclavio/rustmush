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
    /// <summary>The card of a quote in the whole client, against the recorded server: each of its states, what it orders, and for whom.</summary>
    [TestFixture]
    internal sealed class TacSimWorksQuoteTests
    {
        private const string Alloys = "structural_alloys", Metals = "metals", Dray = "dray";

        /// <summary>The player has the tab open at Stickney, or at Ceres.</summary>
        internal static void With(Action<ScreenStage> before, Action<ScreenStage> check, TacSimWorksSection section = TacSimWorksSection.Refining)
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "works-quote", Before = before });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            ScreenPictures.OpensCatalog(section)(stage);
            stage.Pass(ScreenStage.SettleMs);
            check(stage);
        }

        private static TacSimWorksQuoteCard Card(ScreenStage stage) => stage.Hud.WorksCatalog.Card;
        private static string Words(ScreenStage stage) => Card(stage).Frame.Shown;
        private static TacSimKitButton Book(ScreenStage stage) => Card(stage).Frame.ButtonOf(TacSimWorksState.BookId);
        private static TacSimKitButton Fund(ScreenStage stage, int org = 30) => Card(stage).Frame.ButtonOf($"{TacSimWorksState.FundId}{org}");

        private static void Ask(ScreenStage stage, string recipe)
        {
            ScreenPictures.AsksFor(recipe)(stage);
            stage.Pass(ScreenStage.SettleMs);
        }

        /// <summary>The clock of a picture goes by its frames.</summary>
        private static void Wait(float seconds) => Time.frameCount += Mathf.CeilToInt(seconds / TacSim.Time.PictureFrame) + 1;

        private static void Press(ScreenStage stage, TacSimKitButton button)
        {
            ScreenStage.AMoment();
            button.Button.onClick.Invoke();
        }

        private static List<string> Orders(ScreenStage stage) => stage.Server.Commands.Where(line => line.StartsWith("+works") || line.StartsWith("+yard")).ToList();
        private static JsonNode Held(string good, int quantity) => FullHoldFeed.Held(good, quantity, 20_000);
        private static JsonNode Quote(ScreenStage stage, string front) => stage.Server.Frames["port.industry recipe"]["recipes"][front]["rows"][0]["quote"];

        // ---- The figures ------------------------------------------------------------------------------------------------

        [Test]
        public void NothingIsPicked_UntilThePlayerPicks() => With(stage => ScreenPictures.WorksAtStickney(stage), stage =>
        {
            Assert.AreEqual($"Quote\n{TacSimWorksQuote.Pick}", Words(stage));
            Assert.IsNull(Book(stage));
            Assert.IsFalse(stage.Server.Asked.Any(ask => ask.Contains("quantity")));
        });

        [Test]
        public void AQuote_SaysWhatIsMissing_AndWhatItCosts() => With(stage =>
        {
            ScreenPictures.WorksAtCeres(stage, Held(Metals, 3));
            ScreenPictures.QuoteOf(stage, Alloys, 1, 39_700);
        }, stage =>
        {
            Ask(stage, Alloys);
            string words = Words(stage);
            foreach (string line in new[]
            {
                "Alloy refining", "It takes | Needed | In hold | Missing", "metal concentrate | 5 t | 3 t | 2 t", "It makes 4 t structural alloy stock", "Time 23 min (9.0 game hours)", "Fee of the work 397 cr when the work starts",
                "Booking fee 847 cr held now, back when the order is done", "Sells, by flight time", "Ceres 520 cr, takes 7,000, here", "2 t of metal concentrate are missing. The order is booked short and waits for them.",
            }) StringAssert.Contains(line, words);
            StringAssert.DoesNotContain(TacSimWorksQuote.Pick, words);
            Assert.AreEqual("Book 1 run 847 cr", Book(stage).Says);
            StringAssert.DoesNotContain("must cover", words, "15,800 cr cover both");
        });

        /// <summary>Ten runs of 89 cr cost 882 cr, by the server. The client multiplies nothing but the goods that come out.</summary>
        [Test]
        public void TenRuns_AreAskedFor_AndNoFeeIsMultiplied() => With(stage =>
        {
            ScreenPictures.WorksAtCeres(stage, Held("metal_ore", 100));
            ScreenPictures.QuoteOf(stage, Metals, 1, 8_900);
        }, stage =>
        {
            Ask(stage, Metals);
            ScreenPictures.QuoteOf(stage, Metals, 10, 88_200);
            stage.Server.Asked.Clear();
            Card(stage).Runs.Box.Number.onClick.Invoke();
            Card(stage).Runs.Input.text = "10";
            stage.Hud.Works.Draw();
            Assert.AreEqual((10, true), (stage.Hud.Works.State.Runs, Card(stage).Quote.IsOld));
            Assert.IsTrue(Card(stage).Frame.IsOld);
            StringAssert.Contains("Fee of the work 89 cr when the work starts", Words(stage), "the figures of before stand there, paler");
            Assert.AreEqual(("Book 10 runs", TacSimKitState.Off), (Book(stage).Says, Book(stage).State));
            CollectionAssert.IsEmpty(stage.Server.Asked, "the next key can come");
            Wait(TacSimWorksState.TypedWait);
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.AreEqual(new[] { @"port.industry {""recipe"":""metals"",""quantity"":10,""sections"":[""recipes""]}" }, stage.Server.Asked.Where(ask => ask.StartsWith("port.industry")));
            Assert.IsFalse(Card(stage).Frame.IsOld);
            foreach (string line in new[] { "metal ore, run-of-mine | 100 t | 100 t | –", "It makes 40 t metal concentrate", "882 cr when the work starts", "1 to 100 in one order" })
                StringAssert.Contains(line, Words(stage) + "\n" + string.Join("\n", Card(stage).Frame.Root.GetComponentsInChildren<UnityEngine.UI.Text>().Select(text => text.text)));
            StringAssert.DoesNotContain("missing", Words(stage).Replace("Missing", string.Empty));
            Press(stage, Book(stage));
            Assert.AreEqual(TacSimKitState.Armed, Book(stage).State);
            StringAssert.Contains("Press again to send: books 10 runs of metal ore milling: 847 cr held now, back when the order is done, and a fee of 882 cr when the work starts.", Words(stage));
            CollectionAssert.IsEmpty(Orders(stage));
            Press(stage, Book(stage));
            CollectionAssert.AreEqual(new[] { "+works/order metals 10" }, Commanded(stage));
        });

        private static List<string> Commanded(ScreenStage stage)
        {
            stage.Pass(100);
            return Orders(stage);
        }

        [Test]
        public void TheRuns_GoAsFarAsTheRecipeAllows() => With(stage => ScreenPictures.WorksAtStickney(stage), stage =>
        {
            Ask(stage, Metals);
            Assert.AreEqual(100, Card(stage).Quote.MostRuns);
            stage.Hud.OpenWorks(TacSimWorksSection.Parts, "plant_light");
            Assert.AreEqual(6, Card(stage).Quote.MostRuns);
            stage.Hud.OpenWorks(TacSimWorksSection.LightYard, Dray);
            Assert.IsNull(Card(stage).Quote.MostRuns, "a hull is one to an order");
            Assert.IsFalse(Card(stage).Runs.Root.gameObject.activeInHierarchy);
        });

        /// <summary>A yard builds one hull to an order, and its line never has a number.</summary>
        [Test]
        public void AHull_IsBookedWithoutANumber() => With(stage =>
        {
            ScreenPictures.WorksAtStickney(stage, Held(Alloys, 40));
            stage.Server.Frames["port.industry recipe"] = RecordedPortServer.Sample("port_industry_recipe.json");
        }, stage =>
        {
            Ask(stage, Dray);
            string words = Words(stage);
            StringAssert.Contains("structural alloy stock | 163 t | 40 t | 123 t", words);
            StringAssert.Contains("hauler power plant | 1 | 0 | 1", words);
            StringAssert.Contains("3 kinds are missing. The order is booked short and waits for them.", words);
            StringAssert.Contains("Time 12 h 00 min (12.0 game days)", words);
            StringAssert.DoesNotContain("Sells", words, "the kit of a hull is no good of the market");
            Press(stage, Book(stage));
            StringAssert.Contains("books one Dray hull: 1,631 cr held now, back when the order is done, and a fee of 24,459 cr when the work starts.", Words(stage));
            Press(stage, Book(stage));
            CollectionAssert.AreEqual(new[] { "+yard/order dray" }, Commanded(stage));
        }, TacSimWorksSection.LightYard);

        [Test]
        public void WithoutAShipHere_NothingIsComparedWithAHold() => With(stage =>
        {
            ScreenPictures.WorksAtStickney(stage);
            stage.Server.Frames["port.trade"]["ship"]["port"] = JsonNode.FromString("ceres_port");
            ScreenPictures.QuoteOf(stage, Alloys, 1, 39_700);
        }, stage =>
        {
            Ask(stage, Alloys);
            StringAssert.Contains("It takes | Needed\nmetal concentrate | 5 t\n", Words(stage));
            StringAssert.DoesNotContain("issing", Words(stage));
            StringAssert.Contains(TacSimWorksCatalogView.NoShip, stage.Hud.WorksCatalog.Words);
            StringAssert.Contains("\nSells\n", Words(stage), "nobody knows how far the others are");
            Assert.IsTrue(Book(stage).Button.interactable, "an order needs no ship");
        });

        [Test]
        public void CreditsShortOfBothFees_SayWhatThatMeans()
        {
            void Case(long credits, bool isShort) => With(stage =>
            {
                ScreenPictures.WorksAtCeres(stage);
                stage.Server.Frames["port.trade"]["balance_minor"] = JsonNode.FromLong(credits);
                ScreenPictures.QuoteOf(stage, Alloys, 1, 39_700);
            }, stage =>
            {
                Ask(stage, Alloys);
                Assert.AreEqual(isShort, Words(stage).Contains("The account must cover the fee too when the work starts. Else the works cancels the order and keeps the booking fee."), $"{credits}");
            });
            Case(84_700 + 39_700, false);
            Case(84_700 + 39_699, true);
        }

        [Test]
        public void AFeeThatWasNotSent_TurnsTheButtonOff() => With(stage =>
        {
            ScreenPictures.WorksAtCeres(stage);
            ScreenPictures.QuoteOf(stage, Alloys, 1, 39_700);
            Quote(stage, "works").RemoveKey("fee_minor");
        }, stage =>
        {
            Ask(stage, Alloys);
            StringAssert.Contains("Fee of the work unknown", Words(stage));
            Assert.AreEqual((TacSimKitState.Off, TacSimBayDesk.NotSaidHowMuch), (Book(stage).State, Book(stage).Line));
        });

        // ---- The states -------------------------------------------------------------------------------------------------

        [Test]
        public void WithoutAnAnswer_TheCardSaysSo_AndCanAskAgain() => With(stage =>
        {
            ScreenPictures.WorksAtCeres(stage);
            ScreenPictures.QuoteOf(stage, Alloys, 1, 39_700);
        }, stage =>
        {
            stage.Server.Silent = true;
            Ask(stage, Alloys);
            StringAssert.Contains(TacSimWorksQuote.Asks, Words(stage));
            Assert.AreEqual((TacSimKitState.Off, string.Empty), (Book(stage).State, Book(stage).Line));
            stage.Pass(12_000);
            Assert.AreEqual(TacSimWorksQuoteStage.NoAnswer, Card(stage).Quote.Stage);
            StringAssert.Contains("No answer from the game.", Words(stage));
            stage.Server.Silent = false;
            Press(stage, Card(stage).Frame.ButtonOf(TacSimWorksQuote.AskAgainId));
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(TacSimWorksQuoteStage.Here, Card(stage).Quote.Stage);
            Assert.IsNull(Card(stage).Frame.ButtonOf(TacSimWorksQuote.AskAgainId));
        });

        [Test]
        public void ARefusal_StandsWhole_InPlaceOfTheFigures() => With(stage =>
        {
            ScreenPictures.WorksAtCeres(stage);
            ScreenPictures.QuoteOf(stage, Alloys, 1, 39_700, "One order takes 1 to 100 runs.");
        }, stage =>
        {
            Ask(stage, Alloys);
            Assert.AreEqual((TacSimWorksQuoteStage.Refused, "One order takes 1 to 100 runs."), (Card(stage).Quote.Stage, Card(stage).Quote.Says));
            StringAssert.DoesNotContain("It takes", Words(stage));
            Assert.IsFalse(Book(stage).Button.interactable);
            // Without a reason the server has refused nothing: it was not asked for these runs.
            stage.Server.Frames["port.industry recipe"]["recipes"]["works"]["rows"][0]["quote_blocked_text"] = JsonNode.Null;
            stage.Hud.Works.AskAgain();
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual((TacSimWorksQuoteStage.NoAnswer, TacSimWorksQuote.NotSaidWhat), (Card(stage).Quote.Stage, Card(stage).Quote.Says));
            stage.Server.Frames["port.industry recipe"]["recipes"]["works"]["rows"] = JsonNode.NewArray();
            stage.Hud.Works.AskAgain();
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual((TacSimWorksQuoteStage.Refused, TacSimWorksQuote.NotMade), (Card(stage).Quote.Stage, Card(stage).Quote.Says));
        });

        /// <summary>The first list of the orders can be older than the booking, and a second press must not book again.</summary>
        [Test]
        public void ABooking_IsOut_UntilItsOrderIsThere() => With(stage =>
        {
            ScreenPictures.WorksAtCeres(stage);
            ScreenPictures.QuoteOf(stage, Alloys, 1, 39_700);
        }, stage =>
        {
            Ask(stage, Alloys);
            Press(stage, Book(stage));
            Press(stage, Book(stage));
            Assert.AreEqual(TacSimKitState.Sent, Book(stage).State);
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.Works.Acts.Tick();
            Assert.AreEqual(TacSimKitState.Sent, Book(stage).State, "the orders were read, and it is not among them");
            Press(stage, Book(stage));
            CollectionAssert.AreEqual(new[] { "+works/order structural_alloys" }, Commanded(stage));

            stage.Server.Frames["port.industry"]["orders"]["rows"].Add(ScreenPictures.OrderAtWorks(stage, 173, Alloys, 1));
            Wait(TacSimWorksState.AgainAfter);
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.Contains("Order 173 is booked.\nYour orders", Words(stage));
            Assert.IsNull(Book(stage));
            Assert.IsTrue(stage.Hud.WorksCatalog.List.Table.ButtonOf(TacSimWorksCatalog.KeyOf + Alloys).Button.interactable, "its row asks for the next quote");
            ScreenStage.AMoment();
            Card(stage).Frame.LinkOf("Your orders").onClick.Invoke();
            Assert.AreEqual(TacSimWorksSection.Orders, stage.Hud.Works.Section);
            stage.Hud.OpenWorks(TacSimWorksSection.Refining);
            Ask(stage, Alloys);
            Assert.AreEqual(TacSimKitState.Rest, Book(stage).State);
        });

        [Test]
        public void ABookingThatIsRefused_SaysSoUnderItsButton_AndCanBeTriedAgain() => With(stage =>
        {
            ScreenPictures.WorksAtCeres(stage);
            ScreenPictures.QuoteOf(stage, Alloys, 1, 39_700);
        }, stage =>
        {
            const string why = "Your account cannot cover the booking fee.";
            Ask(stage, Alloys);
            Press(stage, Book(stage));
            Press(stage, Book(stage));
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.Works.Hear(TacSimLogLine.OfServer("error", why, why));
            Assert.AreEqual(TacSimKitState.Rest, Book(stage).State);
            StringAssert.Contains(why, Words(stage));
            Press(stage, Book(stage));
            StringAssert.DoesNotContain(why, Words(stage), "until the next press");
            // Another press takes the words away, and the booking does not come back with that.
            stage.Hud.Works.Acts.Press(new TacSimAct { Id = "other", Label = "Other", Local = () => { } });
            stage.Hud.Works.Acts.Disarm();
            stage.Hud.Works.Draw();
            Assert.AreEqual(TacSimKitState.Rest, Book(stage).State);
        });

        /// <summary>Neither an order nor a refusal: after a while the button is back, and nobody has to leave the page for that.</summary>
        [Test]
        public void ABookingWithoutAWord_IsOverAfterAWhile() => With(stage =>
        {
            ScreenPictures.WorksAtCeres(stage);
            ScreenPictures.QuoteOf(stage, Alloys, 1, 39_700);
        }, stage =>
        {
            Ask(stage, Alloys);
            Press(stage, Book(stage));
            Press(stage, Book(stage));
            stage.Pass(ScreenStage.SettleMs);
            Wait(TacSimWorksState.AgainAfter);
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.Works.Acts.Tick();
            // The engine calls it in each frame, and a test without one does not.
            stage.Hud.Works.Follow();
            Assert.AreEqual(TacSimKitState.Sent, Book(stage).State);
            // Nothing comes from the server any more that would draw the page.
            Wait(TacSimWorksState.BookingWait);
            stage.Hud.Works.Follow();
            Assert.AreEqual(TacSimKitState.Rest, Book(stage).State);
        });

        // ---- For an organization ----------------------------------------------------------------------------------------

        private static void PickFor(ScreenStage stage, string id)
        {
            ScreenStage.AMoment();
            stage.Pass(0);
            stage.PressNamed(TacSimWorksQuoteCard.ForName);
            stage.PressNamed($"{TacSimWorksQuoteCard.ForName}List_{id}");
            stage.Pass(100);
        }

        private static void Organizations(ScreenStage stage)
        {
            ScreenPictures.WorksAtStickney(stage);
            ScreenPictures.ForOrganizations(stage);
            stage.Server.Frames["port.industry recipe"] = RecordedPortServer.Sample("port_industry_recipe.json");
        }

        [Test]
        public void AnOrder_IsForWhomThePlayerPicks() => With(Organizations, stage =>
        {
            Ask(stage, Dray);
            Assert.AreEqual("you", Card(stage).For.Shown);
            Assert.IsNull(Fund(stage), "the treasury of nobody is asked for");
            stage.PressNamed(TacSimWorksQuoteCard.ForName);
            Assert.AreEqual("✓ you\nMeridiani\nLarkline", Card(stage).List.Shown);
            Assert.IsTrue(stage.Hud.WorksCatalog.Leaves());
            Assert.IsFalse(stage.Hud.WorksCatalog.Leaves());
            PickFor(stage, "30");
            Assert.AreEqual("Meridiani", Card(stage).For.Shown);
            StringAssert.Contains("From the treasury of Meridiani: 165,582 cr, in 1 d 8 h (32 game days).", Words(stage));
            Press(stage, Book(stage));
            StringAssert.Contains("when the work starts. You pay, and Meridiani gets it.", Words(stage));
            Press(stage, Book(stage));
            CollectionAssert.AreEqual(new[] { "+yard/order dray=org:30" }, Commanded(stage));
        }, TacSimWorksSection.LightYard);

        [Test]
        public void ATreasury_PaysOnTheSecondPress_WithALineOfItsOwn() => With(Organizations, stage =>
        {
            Ask(stage, Dray);
            PickFor(stage, "30");
            Assert.AreEqual("Fund 165,582 cr", Fund(stage).Says);
            Assert.AreEqual(TacSimWorksQuoteCard.Wide - 2f * Card(stage).Frame.SidePad, Fund(stage).Root.sizeDelta.x, "half of the card has no room for `Confirm` with the price");
            Press(stage, Fund(stage));
            StringAssert.Contains("orders one Dray hull for Meridiani from its treasury for 165,582 cr, in 1 d 8 h (32 game days).", Words(stage));
            CollectionAssert.IsEmpty(Commanded(stage));
            Press(stage, Fund(stage));
            CollectionAssert.AreEqual(new[] { "+yard/fund dray=org:30" }, Commanded(stage));
            Assert.AreEqual((TacSimKitState.Sent, TacSimKitState.Rest), (Fund(stage).State, Book(stage).State), "two acts");
        }, TacSimWorksSection.LightYard);

        /// <summary>
        /// The server takes the money at once, and the yard agent of the organization books the order later, so its row is not one of the player. The button
        /// does not come back as if nothing had gone.
        /// </summary>
        [Test]
        public void AnOrderOutOfATreasury_SaysThatItWent_UntilTheAgentHasBookedIt() => With(Organizations, stage =>
        {
            Ask(stage, Dray);
            PickFor(stage, "30");
            Press(stage, Fund(stage));
            Press(stage, Fund(stage));
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.Works.Follow();
            Assert.AreEqual(TacSimKitState.Sent, Fund(stage).State, "a refusal can come still");
            Wait(TacSimWorksState.BookingWait);
            stage.Hud.Works.Follow();
            Assert.AreEqual("Quote\nDray hull\nSent to the treasury of Meridiani. Its yard agent books the order, and then it stands in the list.\nYour orders", Words(stage));
            Assert.IsNull(Fund(stage) ?? Book(stage));
            // It is no answer to who wants a hull for somebody else.
            stage.Hud.Works.State.For = null;
            stage.Hud.Works.Draw();
            Assert.AreEqual(TacSimKitState.Rest, Book(stage).State);
            stage.Hud.Works.State.For = "30";
            stage.Hud.Works.Draw();

            void Booked(int id, int org)
            {
                var order = ScreenPictures.OrderAtWorks(stage, id, Dray, 1);
                (order["front"], order["is_requester"], order["requester"]) = (JsonNode.FromString("yard"), JsonNode.FromBool(false), JsonNode.Null);
                order["beneficiary"] = JsonNode.Parse($@"{{""kind"":""organization"",""id"":{org},""name"":""Somebody""}}");
                stage.Server.Frames["port.industry"]["orders"]["rows"].AsArray().Insert(0, order);
                stage.Server.Change("port.industry/orders");
                stage.Pass(ScreenStage.SettleMs);
            }
            Booked(180, 31);
            StringAssert.Contains("Sent to the treasury of Meridiani.", Words(stage), "an order for another organization is not it");
            Booked(181, 30);
            StringAssert.Contains("Order 181 is booked.\nYour orders", Words(stage));
            CollectionAssert.AreEqual(new[] { "+yard/fund dray=org:30" }, Commanded(stage));
            // The next quote is a new one.
            Ask(stage, Dray);
            Assert.AreEqual("Fund 165,582 cr", Fund(stage).Says);
        }, TacSimWorksSection.LightYard);

        [Test]
        public void ATreasuryThatIsRefused_SaysSo_AndHasItsButtonAgain() => With(Organizations, stage =>
        {
            const string why = "That organization has eight hulls on order already; wait for one to be handed over.";
            Ask(stage, Dray);
            PickFor(stage, "30");
            Press(stage, Fund(stage));
            Press(stage, Fund(stage));
            stage.Hud.Works.Hear(TacSimLogLine.OfServer("error", why, why));
            Wait(TacSimWorksState.BookingWait);
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.Works.Follow();
            Assert.AreEqual(TacSimKitState.Rest, Fund(stage).State);
            StringAssert.Contains(why, Words(stage));
            PickFor(stage, "you");
            StringAssert.DoesNotContain(why, Words(stage));
        }, TacSimWorksSection.LightYard);

        /// <summary>A refusal is about what was asked for. Under another number of runs, or for somebody else, it would be said of an order that nobody refused.</summary>
        [Test]
        public void ARefusedBooking_IsNotSaidOfAnotherOne()
        {
            const string why = "Your account cannot cover the booking fee.";
            void Refused(ScreenStage stage, string recipe, Action turns, TacSimWorksState state)
            {
                Ask(stage, recipe);
                if (recipe == Dray) PickFor(stage, "30");
                void Books()
                {
                    Press(stage, Book(stage));
                    Press(stage, Book(stage));
                }
                Books();
                stage.Hud.Works.Hear(TacSimLogLine.OfServer("error", why, why));
                stage.Pass(ScreenStage.SettleMs);
                StringAssert.Contains(why, Words(stage));
                turns();
                stage.Hud.Works.Draw();
                StringAssert.DoesNotContain(why, Words(stage));
                stage.Pass(ScreenStage.SettleMs);
                Wait(1f);
                stage.Hud.Works.Follow();
                stage.Pass(ScreenStage.SettleMs);
                // The player turns while the answer is out: the booking is over with it, and the words are in the log alone.
                Books();
                if (recipe == Dray) PickFor(stage, "30");
                else state.TypeRuns(1);
                stage.Hud.Works.Hear(TacSimLogLine.OfServer("error", why, why));
                StringAssert.DoesNotContain(why, Words(stage));
                Assert.IsFalse(state.IsBooking(TacSimWorksState.BookId));
            }
            With(stage =>
            {
                ScreenPictures.WorksAtCeres(stage);
                ScreenPictures.QuoteOf(stage, Alloys, 1, 39_700);
            }, stage => Refused(stage, Alloys, () => stage.Hud.Works.State.TypeRuns(2), stage.Hud.Works.State));
            With(stage =>
            {
                ScreenPictures.WorksAtCeres(stage);
                ScreenPictures.QuoteOf(stage, Alloys, 1, 39_700);
            }, stage => Refused(stage, Alloys, () => stage.Hud.Works.State.Ask(Alloys, 3), stage.Hud.Works.State));
            With(Organizations, stage => Refused(stage, Dray, () => PickFor(stage, "you"), stage.Hud.Works.State), TacSimWorksSection.LightYard);
        }

        /// <summary>The reason is that of the picked one, and not that of the player. One that the treasury list does not name has no such button.</summary>
        [Test]
        public void AnOrganizationThatMayNotOrder_TurnsTheButtonOffWithItsWords() => With(Organizations, stage =>
        {
            Ask(stage, Dray);
            PickFor(stage, "31");
            Assert.AreEqual((TacSimKitState.Off, "Larkline has 16 open orders, which is as many as it may have."), (Book(stage).State, Book(stage).Line));
            Assert.IsNull(Fund(stage, 31));
            StringAssert.Contains("Booking fee unknown", Words(stage), "what it would hold nobody has said");
            PickFor(stage, "you");
            Assert.AreEqual(TacSimKitState.Rest, Book(stage).State);
        }, TacSimWorksSection.LightYard);

        [Test]
        public void AHouseAtItsOwnYard_HoldsNoBookingFee() => With(stage =>
        {
            Organizations(stage);
            stage.Server.Frames["port.industry"]["facilities"]["yard"]["organizations"]["rows"][0]["booking_fee_minor"] = JsonNode.FromLong(0);
            stage.Server.Frames["port.trade"]["balance_minor"] = JsonNode.FromLong(100);
        }, stage =>
        {
            Ask(stage, Dray);
            PickFor(stage, "30");
            StringAssert.Contains($"Booking fee {TacSimWorksWords.NoBookingFee}", Words(stage));
            Press(stage, Book(stage));
            StringAssert.Contains("books one Dray hull: no booking fee, and a fee of 24,459 cr when the work starts.", Words(stage));
            StringAssert.DoesNotContain("1,631", Words(stage));
            // Nothing is held, so nothing can be kept.
            StringAssert.Contains("The account must cover the fee too when the work starts. Else the yard cancels the order.", Words(stage));
            StringAssert.DoesNotContain("keeps the booking fee", Words(stage));
        }, TacSimWorksSection.LightYard);

        /// <summary>Who may not order himself can do it for an organization, and the other way round.</summary>
        [Test]
        public void TheReasonOfThePlayer_StandsOnce() => With(stage =>
        {
            Organizations(stage);
            var yard = stage.Server.Frames["port.industry"]["facilities"]["yard"];
            (yard["may_order"], yard["order_blocked_text"]) = (JsonNode.FromBool(false), JsonNode.FromString("The yard is mothballed."));
        }, stage =>
        {
            int Count() => stage.Hud.WorksCatalog.Words.Split(new[] { "The yard is mothballed." }, StringSplitOptions.None).Length - 1;
            Assert.AreEqual(1, Count(), "before a quote is open");
            Ask(stage, Dray);
            Assert.AreEqual((1, TacSimKitState.Off), (Count(), Book(stage).State));
            PickFor(stage, "30");
            Assert.AreEqual((0, TacSimKitState.Rest), (Count(), Book(stage).State));
        }, TacSimWorksSection.LightYard);

        [Test]
        public void WithoutAnOrganization_ThereIsNoLineForOne() => With(stage => ScreenPictures.WorksAtStickney(stage), stage =>
        {
            Ask(stage, Dray);
            Assert.IsFalse(Card(stage).For.Root.gameObject.activeInHierarchy);
        }, TacSimWorksSection.LightYard);

        // ---- The quest --------------------------------------------------------------------------------------------------

        /// <summary>The order that the quest wants next has the button of the quest, and only that one.</summary>
        [Test]
        public void TheBookingThatTheQuestWants_IsTheOneOfTheQuest()
        {
            void Case(string port, int runs, bool isOfQuest, string recipe = Metals) => With(stage =>
            {
                ScreenPictures.WorksAtCeres(stage);
                ScreenPictures.WorksQuest(stage, port, "order", 0);
                ScreenPictures.QuoteOf(stage, recipe, 5, 44_100);
            }, stage =>
            {
                Ask(stage, recipe);
                var state = stage.Hud.Works.State;
                if (recipe == Metals && port == "ceres") Assert.AreEqual(5, state.Runs, "it begins with what the quest still wants");
                state.Ask(recipe, runs);
                stage.Hud.Works.Draw();
                stage.Pass(ScreenStage.SettleMs);
                Assert.AreEqual((isOfQuest, isOfQuest ? TacSimKitKind.Quest : TacSimKitKind.Normal), (state.IsQuoteOfTheQuest, Book(stage).Kind), $"{port} {runs} {recipe}");
            });
            Case("ceres", 5, true);
            Case("ceres", 7, true);
            Case("ceres", 4, false);
            Case("stickney", 5, false);
            Case("ceres", 5, false, Alloys);
        }

        /// <summary>A quote stands only in its own section, and is there again when the player comes back.</summary>
        [Test]
        public void InAnotherSection_NothingIsPicked() => With(stage =>
        {
            ScreenPictures.WorksAtStickney(stage);
            ScreenPictures.QuoteOf(stage, Alloys, 1, 39_700);
        }, stage =>
        {
            Ask(stage, Alloys);
            stage.Hud.OpenWorks(TacSimWorksSection.Parts);
            Assert.AreEqual(TacSimWorksQuoteStage.Nothing, Card(stage).Quote.Stage);
            stage.Hud.OpenWorks(TacSimWorksSection.Refining);
            Assert.AreEqual(TacSimWorksQuoteStage.Here, Card(stage).Quote.Stage);
        });
    }
}
