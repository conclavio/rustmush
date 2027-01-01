using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;
using static TacSim.Tests.TacSimOnPage;

namespace TacSim.Tests
{
    /// <summary>The core shop of the tab Works &amp; yard: what its two cards, the offers and the form say, which flag each act follows, and what a press sends.</summary>
    [TestFixture]
    internal sealed class TacSimCoreTableTests
    {
        private const string Busy = "The counter is already working for you; +core reads where it stands.";
        private static JsonNode Shop() => RecordedPortServer.Sample("port_industry_core_shop.json")["core_shop"];
        private static JsonNode EndUser(string status = "unlisted")
        {
            var row = RecordedPortServer.Sample("port_operations_end_user.json")["end_user"];
            row["status"] = JsonNode.FromString(status);
            return row;
        }

        /// <summary>Each row as it reads: its cells, its act with its price and why it is off, and what stands under it.</summary>
        private static List<string> Read(IEnumerable<TacSimKitTableRow> rows) => rows.Select(row =>
        {
            if (row.Says != null) return row.Says;
            var words = row.Cells.Select(cell => string.Join(" ", new[] { cell.Parts == null ? cell.Words : string.Concat(cell.Parts.Select(part => part.Words)), cell.Second }.Where(says => !string.IsNullOrEmpty(says)))).ToList();
            foreach (var act in row.Acts ?? Array.Empty<TacSimAct>()) words.Add($"[{act.Label}{(act.Price == null ? string.Empty : $" {act.Price}")}{(act.IsOn ? string.Empty : " off")}{(act.Reason == null ? string.Empty : $": {act.Reason}")}]");
            if (row.Under != null) words.Add($"! {row.Under}");
            return string.Join(" | ", words);
        }).ToList();

        private static TacSimCoreSheet Of(JsonNode shop, JsonNode register = null, double passed = 0d) =>
            TacSimCoreTable.Of(shop, register ?? EndUser(), null, new TacSimCoreAsks { NowIc = 173_244, Passed = passed });
        private static List<string> Order(JsonNode shop, JsonNode register = null) => Read(Of(shop, register).Order);
        private static List<string> Hand(JsonNode shop) => Read(Of(shop).Hand);
        private static List<string> Offers(JsonNode shop, double passed = 0d) => Read(Of(shop, passed: passed).Offers);
        private static List<string> Lines(JsonNode shop) => Order(shop).Concat(Hand(shop)).Concat(Offers(shop)).ToList();
        private static IEnumerable<TacSimAct> Acts(TacSimCoreSheet sheet) => sheet.Order.Concat(sheet.Hand).Concat(sheet.Offers).SelectMany(row => row.Acts ?? Array.Empty<TacSimAct>());
        private static TacSimAct Act(JsonNode shop, string id) => Acts(Of(shop)).First(act => act.Id == id);
        private static void Shut(JsonNode of, string act, string why) => (of[$"can_{act}"], of[$"{act}_blocked_text"]) = (JsonNode.FromBool(false), JsonNode.FromString(why));

        /// <summary>Made: a second core beside the recorded one, and a second hull at the shop.</summary>
        private static JsonNode TwoCoresAndTwoHulls() => ScreenPictures.TwoCores(Shop());

        [Test]
        public void TheRecordedShop_HasAllOfIt_EachInItsPlace()
        {
            var sheet = Of(Shop());
            Assert.AreEqual(("A core in hand", "1 from you"), (sheet.HandLabel, sheet.OffersAside));
            CollectionAssert.AreEqual(new[]
            {
                "Class I | 1 h 00 min (1.0 game days) | [Order 3,000 cr]", "Class II | 2 h 00 min (2.0 game days) | [Order 8,000 cr]",
                "Class III | 4 h 00 min (4.0 game days) | [Order 25,000 cr off: A Class III core is built only for a registered end user; +enduser/apply registers you.]",
                "Class III end user Not registered. The fee is paid once. | [Register 2,500 cr]",
            }, Order(Shop()));
            CollectionAssert.AreEqual(new[]
            {
                "Reserved Mind core, Class II Offered to Core Buyer for 90 cr.", "Fit it to the Salt Moth 5 min (2.0 game hours) | [Fit 100 cr]",
                "Sell it to the shop | [Sell off: The fitting shop cannot pay for that core just now.]", "Offer it to a player | [Offer]",
            }, Hand(Shop()));
            CollectionAssert.AreEqual(new[] { "You offer: Reserved Mind core, Class II, to Core Buyer for 90 cr The venue takes 2.70 cr and the levy is 0.90 cr, so you get 86.40 cr. | 1 d 4 h left (28.0 game days) | [Withdraw]" }, Offers(Shop()));
        }

        /// <summary>Beside the title stands where the shop is. That the player stands there goes by the entry of the room, which the caller compares, and never by its name.</summary>
        [Test]
        public void TheLineBesideTheTitle_SaysWhereTheShopIs()
        {
            Assert.AreEqual("Basin fitting shop, in the Visiting Berth Gallery, Ceres Freeport", TacSimCoreTable.LineOf(Shop(), false));
            Assert.AreEqual("Basin fitting shop, in the Visiting Berth Gallery, Ceres Freeport · you stand there", TacSimCoreTable.LineOf(Shop(), true));
            Assert.AreEqual("A shop. Nobody can go there.", TacSimCoreTable.LineOf(JsonNode.Parse(@"{""shop_name"":""A shop"",""place_name"":null}"), false));
            Assert.AreEqual("A shop. Where it stands is unknown.", TacSimCoreTable.LineOf(JsonNode.Parse(@"{""shop_name"":""A shop""}"), false));
        }

        [Test]
        public void TwoCores_HaveRowsOfTheirOwn_WithARowForEachHull()
        {
            var sheet = Of(TwoCoresAndTwoHulls());
            Assert.AreEqual("Cores in your hands", sheet.HandLabel);
            var lines = Read(sheet.Hand);
            Assert.AreEqual(10, lines.Count);
            CollectionAssert.AreEqual(new[] { "Line Mind core, Class I", "Fit it to the Salt Moth 3 min (1.0 game hours) | [Fit 100 cr]", "Fit it to the Dunnage 3 min (1.0 game hours) | [Fit 100 cr off: That hull is in the Co-op yard.]", "Sell it to the shop | [Sell 1,500 cr]", "Offer it to a player | [Offer]" }, lines.Skip(5));
            Assert.AreEqual(sheet.Hand.Count, sheet.Hand.Select(row => row.Key).Distinct().Count(), "each row keeps its own place");
            Assert.AreEqual("1 from you · 1 to you", sheet.OffersAside);
        }

        [Test]
        public void TheOffers_AreCountedOnlyWhenTheListIsWhole()
        {
            string Aside(Action<JsonNode> change)
            {
                var shop = Shop();
                change(shop["offers"]);
                return Of(shop).OffersAside;
            }
            Assert.AreEqual("1 from you", Aside(_ => { }));
            Assert.IsNull(Aside(list => list["truncated"] = JsonNode.FromBool(true)));
            Assert.IsNull(Aside(list => list["record_unreadable"] = JsonNode.FromBool(true)));
            Assert.IsNull(Aside(list => list["rows"] = JsonNode.NewArray()), "the list says that there is none");
            Assert.IsNull(Aside(list => list["rows"] = JsonNode.Null));
        }

        /// <summary>The act beside a core fills the form and sends nothing. It is off for the reason of the server, before anything is typed.</summary>
        [Test]
        public void OfferBesideACore_IsOfTheWindowAlone_AndFollowsItsFlag()
        {
            var picked = new List<string>();
            var shop = Shop();
            TacSimAct Offer() => TacSimCoreTable.Of(shop, null, null, new TacSimCoreAsks { Offer = picked.Add }).Hand.Last().Acts[0];
            Assert.AreEqual(("core:pick:#902", (string)null, (string)null, true), (Offer().Id, Offer().Command, Offer().Names, Offer().IsOn));
            Offer().Local();
            CollectionAssert.AreEqual(new[] { "#902" }, picked);
            Shut(shop["cores"][0], "offer", "That core is on loan.");
            Assert.AreEqual((false, "That core is on loan."), (Offer().IsOn, Offer().Reason));
            shop["cores"][0]["can_offer"] = JsonNode.Null;
            Assert.AreEqual("core:sell:#902", Offer().Id, "not for this player: no row");
        }

        [Test]
        public void EachActHasItsCommand_AndSaysWhatItDoes()
        {
            var shop = Shop();
            (string Command, string Names) Says(string id)
            {
                var act = Act(shop, id);
                return (act.Command, act.Names);
            }
            Assert.AreEqual(("+core/buy II go", "orders a Class II core for 8,000 cr, ready in 2 h 00 min (2.0 game days)."), Says("core:buy:II"));
            Assert.AreEqual(("+enduser/apply go", "registers you as a Class III end user for 2,500 cr, once."), Says(TacSimCoreTable.RegisterId));
            Assert.AreEqual(("+core/fit #902=#411 go", "fits the Reserved Mind core, Class II, to the Salt Moth for 100 cr, in 5 min (2.0 game hours). The Co-op yard refits no ship with a fitted core. Its offer to Core Buyer ends."), Says("core:fit:#902:#411"));
            Assert.AreEqual(("+core/offer #902=withdraw", "withdraws your offer of Reserved Mind core, Class II, to Core Buyer."), Says("core:withdraw:#902"));
            Assert.AreEqual(("Confirm withdraw", TacSimKitKind.Destructive), (Act(shop, "core:withdraw:#902").Asks, Act(shop, "core:withdraw:#902").Kind));
            var core = shop["cores"][0];
            (core["can_sell"], core["sell_blocked_text"], core["sale_credit_minor"]) = (JsonNode.FromBool(true), JsonNode.Null, JsonNode.FromLong(400_000));
            Assert.AreEqual(("+core/sell #902=go", "sells the Reserved Mind core, Class II, to the shop for 4,000 cr. Its offer to Core Buyer ends."), Says("core:sell:#902"));
            Assert.AreEqual(("4,000 cr", true), (Act(shop, "core:sell:#902").Price, Act(shop, "core:sell:#902").IsIncome));
            shop["offers"]["rows"] = JsonNode.NewArray();
            StringAssert.DoesNotContain("ends.", Act(shop, "core:sell:#902").Names);
        }

        /// <summary>Away from the shop the fitting and the sale are off, each in the words of the server, and the rest goes on.</summary>
        [Test]
        public void AwayFromTheShop_EachActFollowsItsOwnFlag()
        {
            var shop = Shop();
            shop["fit"]["hulls"] = JsonNode.NewArray();
            Shut(shop["fit"], "fit", "Fittings are signed at the Basin fitting shop.");
            CollectionAssert.Contains(Lines(shop), "Fit it to a ship 100 cr, 5 min (2.0 game hours) | ! Fittings are signed at the Basin fitting shop.");
            foreach (string id in new[] { "core:buy:I", TacSimCoreTable.RegisterId, "core:withdraw:#902", "core:pick:#902" }) Assert.IsTrue(Act(shop, id).IsOn, id);
            shop["fit"]["can_fit"] = JsonNode.FromBool(true);
            shop["fit"]["fit_blocked_text"] = JsonNode.Null;
            StringAssert.Contains($"! {TacSimCoreTable.NoHullHere}", string.Join("\n", Lines(shop)));
        }

        [Test]
        public void WhileTheCounterWorks_TheReasonStandsOnce_AndThePricesStay()
        {
            var shop = Shop();
            shop["work_under_way"] = JsonNode.Parse(@"{""kind"":""buy"",""class"":""I"",""core_id"":null,""hull_id"":null,""work_text"":""making you a Class I core"",""stage_text"":""paid; the shop is at work""}");
            foreach (var row in shop["classes"].AsArray()) (row["can_buy"], row["buy_blocked_text"]) = (JsonNode.FromBool(false), JsonNode.FromString(Busy));
            var hull = shop["fit"]["hulls"][0];
            (hull["can_fit"], hull["fit_blocked_text"]) = (JsonNode.FromBool(false), JsonNode.FromString(Busy));
            Shut(shop["cores"][0], "sell", Busy);
            Assert.AreEqual($"Making you a Class I core: paid; the shop is at work | ! {Busy}", Order(shop)[0]);
            Assert.AreEqual(1, Lines(shop).Count(line => line.Contains(Busy)));
            CollectionAssert.Contains(Order(shop), "Class I | 1 h 00 min (1.0 game days) | [Order 3,000 cr off]");
            CollectionAssert.Contains(Hand(shop), "Fit it to the Salt Moth 5 min (2.0 game hours) | [Fit 100 cr off]");
            CollectionAssert.Contains(Hand(shop), "Sell it to the shop | [Sell off]");
            // One class with a reason of its own: then each row has its own.
            shop["classes"][2]["buy_blocked_text"] = JsonNode.FromString("Not for you.");
            Assert.AreEqual(4, Lines(shop).Count(line => line.Contains(Busy)));
        }

        [TestCase("registered", "You are registered as a Class III end user.")]
        [TestCase("suspended", "The Registry has suspended your registration.")]
        [TestCase("on_the_moon", "Your standing with the Registry is unknown.")]
        public void TheRegistration_HasItsState_AndNoButton(string status, string says)
        {
            Assert.AreEqual(says, Order(Shop(), EndUser(status)).Last());
            Assert.IsFalse(Acts(Of(Shop(), EndUser(status))).Any(act => act.Id == TacSimCoreTable.RegisterId));
        }

        [Test]
        public void TheRegister_ThatHasNotCome_SaysSo()
        {
            Assert.AreEqual("Class III end user Loading...", Read(TacSimCoreTable.Of(Shop(), null, "Loading...", new TacSimCoreAsks()).Order).Last());
            // And an offer without the hour of its answer has no time that is made up.
            StringAssert.Contains("| unknown | [Withdraw]", Read(TacSimCoreTable.Of(Shop(), null, null, new TacSimCoreAsks()).Offers).Last());
        }

        [Test]
        public void AnOfferToThePlayer_HasItsTime_NoNumber_AndTheCommandOfTheServer()
        {
            const string command = "+core/accept #41 price=9000 made=1";
            var shop = Shop();
            shop["offers"]["rows"].Add(JsonNode.Parse($@"{{""object_id"":""#41"",""core_id"":""#90"",""hull_id"":""#41"",""hull_name"":""Salt Moth"",""role"":""buyer"",""counterparty"":{{""id"":""#9"",""kind"":""object"",""name"":""Vex""}},
                ""lapses_ic"":1037244,""price_minor"":9000,""can_accept"":true,""accept_blocked_text"":null,""accept_command"":""{command}"",""can_withdraw"":null,""withdraw_blocked_text"":null}}"));
            Assert.AreEqual("Vex offers you the ship Salt Moth with a core fitted, for 90 cr | 10 h 00 min left (10.0 game days) | [Accept 90 cr]", Lines(shop).Last());
            var accept = Act(shop, "core:accept:#41");
            Assert.AreEqual((command, "buys the ship Salt Moth with a core fitted from Vex for 90 cr."), (accept.Command, accept.Names));
            StringAssert.Contains("5 h 00 min left", Offers(shop, 432_000d).Last());
            StringAssert.Contains("| over |", Offers(shop, 900_000d).Last());
            // Without the terms or without a price nobody can take it.
            shop["offers"]["rows"][1]["accept_command"] = JsonNode.Null;
            Assert.IsFalse(Act(shop, "core:accept:#41").IsOn);
            (shop["offers"]["rows"][1]["accept_command"], shop["offers"]["rows"][1]["price_minor"]) = (JsonNode.FromString(command), JsonNode.Null);
            Assert.AreEqual((false, "The server did not say how much it is."), (Act(shop, "core:accept:#41").IsOn, Act(shop, "core:accept:#41").Reason));
        }

        [Test]
        public void WhatTheServerLeftOut_IsUnknown_AndNothingIsNothing()
        {
            var lines = Lines(JsonNode.Parse(@"{""shop_name"":""A shop"",""place_name"":null}"));
            foreach (string says in new[] { "What the counter does for you now is unknown.", "What the shop makes is unknown.", "Which cores you hold is unknown.", "Which offers stand is unknown." }) CollectionAssert.Contains(lines, says);
            var shop = Shop();
            (shop["cores"], shop["offers"]["rows"]) = (JsonNode.NewArray(), JsonNode.NewArray());
            lines = Lines(shop);
            CollectionAssert.Contains(lines, "You hold no core.");
            CollectionAssert.Contains(lines, "No offer stands to you or from you.");
            shop["offers"]["record_unreadable"] = JsonNode.FromBool(true);
            CollectionAssert.DoesNotContain(Lines(shop), "No offer stands to you or from you.");
            CollectionAssert.Contains(Lines(shop), "A record cannot be read, so there can be more.");
        }

        // ---- The form ---------------------------------------------------------------------------------------------------

        private static JsonNode Fleet(params (string Id, string Name, string Standing)[] hulls) =>
            JsonNode.Parse($@"{{""rows"":[{string.Join(",", hulls.Select(one => $@"{{""hull_id"":""{one.Id}"",""hull_name"":""{one.Name}"",""standing"":""{one.Standing}""}}"))}]}}");

        [Test]
        public void TheChooser_HasTheCoresInHand_AndTheOwnShips()
        {
            var targets = TacSimCoreTable.Targets(Shop(), Fleet(("#5", "Wren", "title"), ("#4", "Passenger Moth", "charter"), ("#3", "Dunnage", "title")));
            CollectionAssert.AreEqual(new[] { ("#902", "Reserved Mind core, Class II", false), ("#3", "Dunnage, with its core", true), ("#5", "Wren, with its core", true) }, targets.Select(one => (one.Id, one.Name, one.IsShip)));
            Assert.AreEqual(1, TacSimCoreTable.Targets(Shop(), null).Count);
        }

        [Test]
        public void TheOffer_NamesItsPrice_AndTheOneThatItReplaces()
        {
            var core = TacSimCoreTable.Targets(Shop(), null)[0];
            foreach (var (who, price) in new[] { ("", "90"), ("Vex", ""), ("Vex", "0"), ("Vex", "1e3"), ("Vex", "-5"), ("Vex", "1.234") })
            {
                var off = TacSimCoreTable.OfferOf(Shop(), core, who, price);
                Assert.AreEqual((false, TacSimCoreTable.NameAll, (string)null), (off.IsOn, off.Reason, off.Price), $"{who} {price}");
            }
            Assert.AreEqual(TacSimCoreTable.NameAll, TacSimCoreTable.OfferOf(Shop(), null, "Vex", "90").Reason);
            var offer = TacSimCoreTable.OfferOf(Shop(), core, " Vex ", "95.5");
            Assert.AreEqual(("+core/offer #902=Vex price=9550", "95.50 cr", "offers Reserved Mind core, Class II, to Vex for 95.50 cr. It replaces the offer to Core Buyer for 90 cr."), (offer.Command, offer.Price, offer.Names));
            var ship = TacSimCoreTable.OfferOf(Shop(), new TacSimCoreTarget("#3", "Dunnage, with its core", true), "Vex", "4000");
            Assert.AreEqual(("+core/offer #3=Vex price=400000", "offers the Dunnage, with its core, to Vex for 4,000 cr."), (ship.Command, ship.Names));
            var shop = Shop();
            (shop["cores"][0]["can_offer"], shop["cores"][0]["offer_blocked_text"]) = (JsonNode.FromBool(false), JsonNode.FromString("That core is on loan."));
            Assert.AreEqual((false, "That core is on loan."), (TacSimCoreTable.OfferOf(shop, core, "Vex", "90").IsOn, TacSimCoreTable.OfferOf(shop, core, "Vex", "90").Reason));
            // The reason of the server stands before that of the client.
            Assert.AreEqual("That core is on loan.", TacSimCoreTable.OfferOf(shop, core, "Core Buyer", "90").Reason);
        }

        /// <summary>Names of players can have spaces, and `+core/offer` ends the buyer at the first one. So such a name is never sent, and the page says what goes.</summary>
        [Test]
        public void ABuyerWithASpaceInTheName_IsNamedByNumber()
        {
            var core = TacSimCoreTable.Targets(Shop(), null)[0];
            foreach (string price in new[] { "90", "" })
            {
                var off = TacSimCoreTable.OfferOf(Shop(), core, " Core Buyer ", price);
                Assert.AreEqual((TacSimCoreTable.OfferId, false, TacSimCoreTable.NoSpace), (off.Id, off.IsOn, off.Reason), price);
            }
            Assert.AreEqual("+core/offer #902=#12 price=9000", TacSimCoreTable.OfferOf(Shop(), core, " #12 ", "90").Command);
            string file = ShippedLane.Rust("tacsim/src/hardware/sale/resale.rs");
            StringAssert.Contains("let mut words = rest.split_whitespace();\n    let who = words", file.Replace("\r\n", "\n"), "when the server takes such a name, this reason goes");
        }

        // ---- On the screen ----------------------------------------------------------------------------------------------

        private static void With(Action<ScreenStage, TacSimCoreView> check, Action<ScreenStage> before = null)
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "core-table", Before = it =>
            {
                it.Take("port.industry", "port_industry_core_shop.json", "core_shop");
                it.Take("port.operations", "port_operations_end_user.json", "end_user");
                before?.Invoke(it);
            } });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            ((RectTransform)stage.Hud.Terminal.Root.transform.parent).sizeDelta = new Vector2(1600f, 900f);
            stage.Hud.Terminal.LayOut(new Vector2(1600f, 900f));
            stage.Hud.OpenWorks(TacSimWorksSection.CoreShop);
            stage.Pass(ScreenStage.SettleMs);
            stage.Server.Commands.Clear();
            check(stage, (TacSimCoreView)stage.Hud.Works.Host.PageOf("CoreShop"));
        }

        private static RectTransform PageOf(ScreenStage stage) => (RectTransform)stage.Hud.Works.Host.Into.Find(TacSimCoreView.PageName);

        private static Rect On(ScreenStage stage, Transform part) => TacSimOnPage.On(PageOf(stage), part);
        private static Rect On(ScreenStage stage, string name) => TacSimOnPage.On(PageOf(stage), name);
        /// <summary>The page with the band of the quest, as the player has it most of the time: 850 wide and 575 high.</summary>
        private static void PutBand(ScreenStage stage)
        {
            var host = stage.Hud.Works.Host;
            host.PutBand(new DeskStandIn.Band(host.BandInto) { High = _ => 44f });
            stage.Hud.Works.Draw();
            Assert.AreEqual(new Vector2(850f, 575f), host.Size);
        }

        private static void Ships(ScreenStage stage, params (string Id, string Name, string Standing)[] hulls) => stage.Server.Frames["port.fleet"]["hulls"] = Fleet(hulls);

        private static void Press(ScreenStage stage, string act)
        {
            ScreenStage.AMoment();
            stage.PressAct(act);
        }

        /// <summary>What went out. A line is on its way for a moment, so this waits for it.</summary>
        private static List<string> Sent(ScreenStage stage)
        {
            stage.Pass(1d);
            return stage.Server.Commands.Where(line => line.StartsWith("+core") || line.StartsWith("+enduser")).ToList();
        }

        [Test]
        public void ACoreIsOrderedOnTheSecondPress_AndTheShopIsReadAgain() => With((stage, view) =>
        {
            Press(stage, "core:buy:I");
            CollectionAssert.IsEmpty(Sent(stage));
            StringAssert.Contains("Press again to send: orders a Class I core for 3,000 cr", view.OrderList.Shown);
            stage.Server.Asked.Clear();
            Press(stage, "core:buy:I");
            CollectionAssert.AreEqual(new[] { "+core/buy I go" }, Sent(stage));
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.AreEquivalent(new[] { @"port.industry {""sections"":[""core_shop""]}", @"port.operations {""sections"":[""end_user""]}" }, stage.Server.Asked);
        });

        /// <summary>Nobody tells of a change in the register, so a registration asks for it, and for the classes that hang on it.</summary>
        [Test]
        public void AfterTheRegistration_TheRegisterIsReadAgain() => With((stage, view) =>
        {
            Press(stage, TacSimCoreTable.RegisterId);
            stage.Server.Asked.Clear();
            stage.Server.Frames["port.operations"]["end_user"]["status"] = JsonNode.FromString("registered");
            Press(stage, TacSimCoreTable.RegisterId);
            CollectionAssert.AreEqual(new[] { "+enduser/apply go" }, Sent(stage));
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(2, stage.Server.Asked.Count);
            StringAssert.Contains("You are registered as a Class III end user.", view.OrderList.Shown);
        });

        [Test]
        public void TheForm_PicksNothing_AndSendsTheOfferThatItShows() => With((stage, view) =>
        {
            StringAssert.Contains("Pick a core or a ship", view.Target.Shown);
            StringAssert.Contains(TacSimCoreTable.NameAll, view.Foot.Words);
            ScreenStage.AMoment();
            stage.PressNamed(TacSimCoreView.TargetName);
            Assert.IsTrue(view.Picker.IsOpen);
            // Esc closes the list and not the window.
            Assert.IsTrue(stage.Hud.Works.Leaves());
            Assert.IsFalse(view.Picker.IsOpen);
            view.Pick("#902");
            StringAssert.Contains(TacSimCoreTable.WhereTheBuyerIs, view.Words);
            view.Buyer.Input.text = "Vex";
            view.Price.Input.text = "95";
            Press(stage, TacSimCoreTable.OfferId);
            StringAssert.Contains("Press again to send: offers Reserved Mind core, Class II, to Vex for 95 cr. It replaces the offer to Core Buyer for 90 cr.", view.Foot.Words);
            // Another price is another offer.
            view.Price.Input.text = "96";
            Press(stage, TacSimCoreTable.OfferId);
            CollectionAssert.IsEmpty(Sent(stage));
            Press(stage, TacSimCoreTable.OfferId);
            CollectionAssert.AreEqual(new[] { "+core/offer #902=Vex price=9600" }, Sent(stage));
            // What the server has against it is not said of another price, another buyer or another core.
            const string why = "Vex is not here.";
            foreach (var turns in new Action[] { () => view.Price.Input.text = "97", () => view.Buyer.Input.text = "Ann", () => view.Pick(null) })
            {
                stage.Pass(ScreenStage.SettleMs);
                view.Pick("#902");
                (view.Buyer.Input.text, view.Price.Input.text) = ("Vex", "95");
                Press(stage, TacSimCoreTable.OfferId);
                Press(stage, TacSimCoreTable.OfferId);
                stage.Hud.Works.Hear(TacSimLogLine.OfServer("error", why, why));
                StringAssert.Contains(why, view.Foot.Words);
                turns();
                StringAssert.DoesNotContain(why, view.Foot.Words);
            }
            stage.Hud.Works.Reset();
            stage.Hud.OpenWorks(TacSimWorksSection.CoreShop);
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual((string.Empty, string.Empty), (view.Buyer.Input.text, view.Price.Input.text));
            StringAssert.Contains("Pick a core or a ship", view.Target.Shown);
        });

        /// <summary>With nothing that could be offered there is no form, and the offers have its room.</summary>
        [Test]
        public void WithNothingToOffer_ThereIsNoForm()
        {
            float Room(params (string, string, string)[] hulls)
            {
                float high = 0f;
                With((stage, view) =>
                {
                    Assert.AreEqual(hulls.Length > 0, view.HasForm);
                    StringAssert.Contains("You hold no core.", view.HandList.Shown);
                    var offers = On(stage, TacSimCoreView.OffersName);
                    high = offers.height;
                    Assert.AreEqual(view.HasForm ? On(stage, TacSimCoreView.FormName).y - 12f : stage.Hud.Works.Host.Size.y, offers.yMax);
                }, stage =>
                {
                    stage.Server.Frames["port.industry"]["core_shop"]["cores"] = JsonNode.NewArray();
                    Ships(stage, hulls.Append(("#4", "Passenger Moth", "charter")).ToArray());
                });
                return high;
            }
            Assert.Greater(Room(), Room(("#3", "Dunnage", "title")) + 100f);
        }

        [Test]
        public void TheWayToTheShop_StandsInTheCardOfTheCores_AndTheTitleSaysWhoIsThere() => With((stage, view) =>
        {
            const string way = "Walk to the Visiting Berth Gallery", where = "Basin fitting shop, in the Visiting Berth Gallery, Ceres Freeport";
            void Goes(string room)
            {
                stage.StandIn(room.Contains("p02") ? "neighborhood.stickney_yards" : "neighborhood.ceres_freeport", room);
                stage.Pass(ScreenStage.SettleMs);
                stage.Hud.Works.Draw();
            }
            Assert.AreEqual((1, where), (Count(view.Words, way), view.Line));
            Rect button = On(stage, PageOf(stage).GetComponentsInChildren<TacSimKitTouch>().First(touch => touch.On?.Id == "walk:room.c01_berth_gallery").On.Root), card = On(stage, TacSimCoreView.HandName);
            Assert.IsTrue(button.xMin >= card.xMin && button.xMax <= card.xMax && button.yMin >= card.yMin && button.yMax <= On(stage, TacSimCoreView.HandName + TacSimCoreView.ListName).y);
            Goes("room.p02_pressure");
            Assert.AreEqual((0, where), (Count(view.Words, "Walk to"), view.Line), "no way from another port");
            Goes("room.c01_berth_gallery");
            Assert.AreEqual((0, $"{where} · you stand there"), (Count(view.Words, "Walk to"), view.Line));
        });

        // ---- The places -------------------------------------------------------------------------------------------------

        [Test]
        public void TheParts_StandUnderEachOther_AndTheOffersKeepTheirRoom() => With((stage, view) =>
        {
            PutBand(stage);
            Rect order = On(stage, TacSimCoreView.OrderName), hand = On(stage, TacSimCoreView.HandName), offers = On(stage, TacSimCoreView.OffersName), form = On(stage, TacSimCoreView.FormName);
            Assert.AreEqual((0f, 415f, 435f, 415f), (order.x, order.width, hand.x, hand.width));
            Assert.AreEqual((0f, 0f, order.height), (order.y, hand.y, hand.height));
            // The label of the offers stands 16 under the cards, and is 22 high with its air.
            Assert.AreEqual(order.yMax + 38f, offers.y);
            Assert.GreaterOrEqual(offers.height + 22f, TacSimCoreView.LeastOffers);
            Assert.AreEqual(offers.yMax + 12f, form.y);
            Assert.AreEqual((575f, TacSimCoreView.LeastForm), (form.yMax, form.height));
            foreach (string list in new[] { TacSimCoreView.OrderName, TacSimCoreView.HandName })
            {
                Rect rows = On(stage, list + TacSimCoreView.ListName), card = On(stage, list);
                Assert.IsTrue(rows.xMin >= card.xMin && rows.xMax <= card.xMax && rows.yMax <= card.yMax - TacSimKitBlock.Pad + 0.01f);
            }
        }, stage => stage.Server.Frames["port.industry"]["core_shop"] = TwoCoresAndTwoHulls());

        private static float[] Heights(ScreenStage stage) => new[] { TacSimCoreView.OrderName, TacSimCoreView.HandName, TacSimCoreView.OffersName, TacSimCoreView.FormName }.Select(name => On(stage, name).height).ToArray();

        /// <summary>The sentence of the second press has its room from the start: neither the button nor a list moves, with the longest names too.</summary>
        [TestCase("Vex", false)]
        [TestCase("Bartholomea-Oduya-Brandt-of-the-Registry", true)]
        public void ThePressOnTheForm_MovesNothing(string buyer, bool isLong) => With((stage, view) =>
        {
            PutBand(stage);
            view.Pick("#902");
            (view.Buyer.Input.text, view.Price.Input.text) = (buyer, "123456789");
            float Button() => On(stage, view.Foot.ButtonOf(TacSimCoreTable.OfferId).Root).y;
            var (button, heights) = (Button(), Heights(stage));
            // A long sentence lets the form grow while the player types, and the offers still have their room.
            Assert.GreaterOrEqual(heights[3], TacSimCoreView.LeastForm);
            if (isLong) Assert.Greater(heights[3], TacSimCoreView.LeastForm + 30f);
            Assert.GreaterOrEqual(heights[2] + 22f, TacSimCoreView.LeastOffers);
            Press(stage, TacSimCoreTable.OfferId);
            StringAssert.Contains($"Press again to send: offers Reserved Mind core, Class II, to {buyer} for 123,456,789 cr.", view.Foot.Words);
            Assert.AreEqual(button, Button());
            CollectionAssert.AreEqual(heights, Heights(stage));
        });

        /// <summary>A card keeps its height while an act in it waits, and the sentence comes into view. The player can scroll away again.</summary>
        [Test]
        public void ThePressInACard_KeepsItsHeight_AndBringsItsSentence() => With((stage, view) =>
        {
            PutBand(stage);
            var heights = Heights(stage);
            foreach (var (act, list, name) in new[] { ("core:buy:II", view.OrderList, TacSimCoreView.OrderName), ("core:fit:#77:#411", view.HandList, TacSimCoreView.HandName), ("core:accept:#41", view.OffersList, null) })
            {
                Press(stage, act);
                CollectionAssert.AreEqual(heights, Heights(stage), act);
                StringAssert.Contains("Press again to send:", list.Shown);
                Assert.LessOrEqual(list.Deed.Value.Needs, On(stage, name == null ? TacSimCoreView.OffersName : name + TacSimCoreView.ListName).height, act);
                float down = list.Down;
                list.ToTop();
                stage.Hud.Works.Draw();
                Assert.AreEqual(0f, list.Down, act);
                if (act != "core:buy:II") Assert.Greater(down, 0f, act);
                ScreenStage.AMoment();
            }
            CollectionAssert.IsEmpty(Sent(stage));
        }, stage => stage.Server.Frames["port.industry"]["core_shop"] = TwoCoresAndTwoHulls());

        /// <summary>At 1600x900 a card can have more rows than it has room for. In a higher window it shows all of them.</summary>
        [Test]
        public void InAHighWindow_TheCardsShowAllTheirRows() => With((stage, view) =>
        {
            foreach (float high in new[] { 900f, 1440f })
            {
                ((RectTransform)stage.Hud.Terminal.Root.transform.parent).sizeDelta = new Vector2(high * 16f / 9f, high);
                stage.Hud.Terminal.LayOut(new Vector2(high * 16f / 9f, high));
                stage.Hud.Works.Draw();
            }
            foreach (var (list, name) in new[] { (view.OrderList, TacSimCoreView.OrderName), (view.HandList, TacSimCoreView.HandName) }) Assert.LessOrEqual(list.Needs, On(stage, name + TacSimCoreView.ListName).height);
            Assert.AreEqual(On(stage, TacSimCoreView.OrderName).height, On(stage, TacSimCoreView.HandName).height);
            // There is room for the sentence too, and the card still keeps its height: nothing under it gives way at the press.
            var heights = Heights(stage);
            foreach (string act in new[] { "core:fit:#902:#411", "core:fit:#77:#411" })
            {
                Press(stage, act);
                Assert.Greater(view.HandList.Needs, On(stage, TacSimCoreView.HandName + TacSimCoreView.ListName).height);
                CollectionAssert.AreEqual(heights, Heights(stage), act);
            }
        }, stage => stage.Server.Frames["port.industry"]["core_shop"] = TwoCoresAndTwoHulls());

        /// <summary>`Offer` beside a core puts it into the form, and sends nothing.</summary>
        [Test]
        public void OfferBesideACore_FillsTheForm() => With((stage, view) =>
        {
            Press(stage, "core:pick:#77");
            StringAssert.Contains("Line Mind core, Class I", view.Target.Shown);
            StringAssert.Contains(TacSimCoreTable.WhereTheBuyerIs, view.Words);
            CollectionAssert.IsEmpty(Sent(stage));
            (view.Buyer.Input.text, view.Price.Input.text) = ("Vex", "1500");
            Press(stage, TacSimCoreTable.OfferId);
            Press(stage, TacSimCoreTable.OfferId);
            CollectionAssert.AreEqual(new[] { "+core/offer #77=Vex price=150000" }, Sent(stage));
        }, stage => stage.Server.Frames["port.industry"]["core_shop"] = TwoCoresAndTwoHulls());

        // ---- Before, without and after an answer ------------------------------------------------------------------------

        /// <summary>One list over the whole page, with one way to ask again, and no card, no offers and no form beside it.</summary>
        [TestCase("loading", "Loading...", 0)]
        [TestCase("no answer", "No answer from the game.", 1)]
        [TestCase("refused", "You ask too fast.", 1)]
        [TestCase("not here", "There is nothing here for you.", 0)]
        [TestCase("unreadable", TacSimCoreTable.Unreadable, 0)]
        public void WithoutData_OneListStandsOverTheWholePage(string state, string words, int again)
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "core-answer", Before = it =>
            {
                it.Take("port.industry", "port_industry_core_shop.json", "core_shop");
                it.Take("port.operations", "port_operations_end_user.json", "end_user");
            } });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            if (state == "refused") stage.Server.Refusal = words;
            else if (state == "not here") stage.Server.Frames["port.industry"]["core_shop"] = JsonNode.Null;
            else if (state == "unreadable") stage.Server.Frames["port.industry"]["core_shop"]["record_unreadable"] = JsonNode.FromBool(true);
            else stage.Server.Silent = true;
            stage.Hud.OpenWorks(TacSimWorksSection.CoreShop);
            stage.Pass(state == "no answer" ? 12_000 : ScreenStage.SettleMs);
            var view = (TacSimCoreView)stage.Hud.Works.Host.PageOf("CoreShop");
            Assert.AreEqual(1, Count(view.Words, words), view.Words);
            Assert.AreEqual(again, Count(view.Words, TacSimKitList.TryAgain));
            Assert.AreEqual(stage.Hud.Works.Host.Size, On(stage, TacSimCoreView.AloneName).size);
            Assert.IsFalse(view.HasForm);
            Assert.IsNull(view.Line);
            foreach (string gone in new[] { TacSimCoreTable.OrderLabel, TacSimCoreTable.OffersLabel, "in hand", "Class", "Walk" }) StringAssert.DoesNotContain(gone.ToUpperInvariant(), view.Words.ToUpperInvariant());
            // And back: the page stands there, and the list is gone.
            (stage.Server.Refusal, stage.Server.Silent) = (null, false);
            stage.Take("port.industry", "port_industry_core_shop.json", "core_shop");
            view.Ask();
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.Works.Draw();
            StringAssert.Contains("Class II", view.Words);
            Assert.AreEqual(0, Count(view.Words, words), view.Words);
            // At a port without a shop nothing of it is left.
            stage.Server.Frames["port.industry"]["core_shop"] = JsonNode.Null;
            view.Ask();
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.Works.Draw();
            Assert.AreEqual("There is nothing here for you.", view.Words);
        }

        /// <summary>An answer that may be out of date is said once, and nobody spends on its figures. To pick a core and to write goes on.</summary>
        [Test]
        public void AnOldAnswer_IsSaidOnce_AndNoActGoesOut() => With((stage, view) =>
        {
            view.Pick("#902");
            (view.Buyer.Input.text, view.Price.Input.text) = ("Vex", "95");
            TacSimKitState State(string id) => PageOf(stage).GetComponentsInChildren<TacSimKitTouch>().First(touch => touch.On?.Id == id).On.State;
            string[] sends = { "core:buy:I", TacSimCoreTable.RegisterId, "core:fit:#902:#411", "core:withdraw:#902", TacSimCoreTable.OfferId };
            foreach (string id in sends) Assert.AreEqual(TacSimKitState.Rest, State(id), id);
            stage.Server.Refusal = "You ask too fast.";
            view.Ask();
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(1, Count(view.Words, "This may be out of date. You ask too fast."), view.Words);
            Assert.AreEqual(1, Count(view.Words, TacSimKitList.TryAgain));
            foreach (string id in sends) Assert.AreEqual(TacSimKitState.Off, State(id), id);
            Assert.AreEqual(TacSimKitState.Rest, State("core:pick:#902"));
            stage.Server.Refusal = null;
            view.Ask();
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.DoesNotContain("out of date", view.Words);
            foreach (string id in sends) Assert.AreEqual(TacSimKitState.Rest, State(id), id);
        });

        /// <summary>The register is a feed of its own. When that alone is old, its row says so, and the shop goes on.</summary>
        [Test]
        public void AnOldRegister_IsSaidInItsOwnRow() => With((stage, view) =>
        {
            stage.Server.Refusal = "You ask too fast.";
            stage.Server.Change("port.operations/end_user");
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.Works.Draw();
            Assert.AreEqual(1, Count(view.Words, "This may be out of date. You ask too fast."), view.Words);
            Assert.AreEqual(0, Count(view.Words, TacSimKitList.TryAgain));
            TacSimKitState State(string id) => PageOf(stage).GetComponentsInChildren<TacSimKitTouch>().First(touch => touch.On?.Id == id).On.State;
            Assert.AreEqual((TacSimKitState.Off, TacSimKitState.Rest), (State(TacSimCoreTable.RegisterId), State("core:buy:I")));
        });

        [Test]
        public void ALostConnection_IsSaidOnce() => With((stage, view) =>
        {
            view.Pick("#902");
            (view.Buyer.Input.text, view.Price.Input.text) = ("Vex", "95");
            stage.SetConnection(MushWsConnectionState.Reconnecting, 5.0);
            stage.Pass(100d);
            stage.Hud.Works.Draw();
            Assert.IsNotNull(stage.Hud.WhyNothingGoes);
            Assert.AreEqual(1, Count(view.Words, stage.Hud.WhyNothingGoes), view.Words);
        });

        /// <summary>A list that the server cut says so under its rows, and has no count.</summary>
        [Test]
        public void TheOffers_SayTheirCount_AndWhenTheyWereCut()
        {
            With((stage, view) => StringAssert.Contains("1 from you", view.Words));
            With((stage, view) =>
            {
                StringAssert.DoesNotContain("from you\n", view.Words);
                Assert.AreEqual(1, Count(view.Words, "2 more not shown."));
            }, stage =>
            {
                var offers = stage.Server.Frames["port.industry"]["core_shop"]["offers"];
                (offers["truncated"], offers["total"]) = (JsonNode.FromBool(true), JsonNode.FromLong(3));
            });
        }

        /// <summary>No word of the client takes a side: nothing is best, and nobody is he or she.</summary>
        [Test]
        public void NoWordOfTheClient_PicksForThePlayer() => With((stage, view) =>
        {
            view.Pick("#902");
            foreach (string word in new[] { "best", "recommended", "she", "her", "his", "he", "weapon", "IC" }) Assert.IsFalse(System.Text.RegularExpressions.Regex.IsMatch($"{view.Line}\n{view.Words}", $@"\b{word}\b"), word);
        }, stage => stage.Server.Frames["port.industry"]["core_shop"] = TwoCoresAndTwoHulls());
    }
}
