using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The core shop of the tab Works &amp; yard: what its rows say, which flag each act follows, and what a press sends.</summary>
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

        private static List<TacSimKitTableRow> Rows(JsonNode shop, JsonNode register = null, double passed = 0d) =>
            TacSimCoreTable.Of(shop, register ?? EndUser(), null, new TacSimCoreAsks { NowIc = 173_244, Passed = passed });
        private static List<string> Lines(JsonNode shop, JsonNode register = null) => TacSimBayTableTests.Lines(Rows(shop, register));
        private static TacSimAct Act(JsonNode shop, string id) => Rows(shop).SelectMany(row => row.Acts ?? Array.Empty<TacSimAct>()).First(act => act.Id == id);

        [Test]
        public void TheRecordedShop_HasAllOfIt()
        {
            CollectionAssert.AreEqual(new[]
            {
                "== The shop", "Basin fitting shop | The core shop is in the Visiting Berth Gallery, Ceres Freeport.",
                "== Cores to order", "Class I | Ready in 1 h 00 min (1.0 game days) | [Order 3,000 cr]", "Class II | Ready in 2 h 00 min (2.0 game days) | [Order 8,000 cr]",
                "Class III | Ready in 4 h 00 min (4.0 game days) | [Order 25,000 cr off: A Class III core is built only for a registered end user; +enduser/apply registers you.]",
                "== Your registration", "Class III end user | You are not registered. The fee is paid once. | [Register 2,500 cr]",
                "== Cores in your hands", "Reserved Mind core, Class II | Offered to Core Buyer for 90 cr. | [Sell off: The fitting shop cannot pay for that core just now.]",
                "Fit it to the Salt Moth | Ready in 5 min (2.0 game hours) | [Fit 100 cr]",
                "== Private offers", "You offer: Reserved Mind core, Class II, to Core Buyer for 90 cr The venue takes 2.70 cr and the levy is 0.90 cr, so you get 86.40 cr. | 1 d 4 h left (28.0 game days) | [Withdraw]",
            }, Lines(Shop()));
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
            shop["fit"]["can_fit"] = JsonNode.FromBool(false);
            shop["fit"]["fit_blocked_text"] = JsonNode.FromString("Fittings are signed at the Basin fitting shop.");
            CollectionAssert.Contains(Lines(shop), "Fit it to a ship | 100 cr, 5 min (2.0 game hours) | ! Fittings are signed at the Basin fitting shop.");
            foreach (string id in new[] { "core:buy:I", TacSimCoreTable.RegisterId, "core:withdraw:#902" }) Assert.IsTrue(Act(shop, id).IsOn, id);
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
            var lines = Lines(shop);
            Assert.AreEqual($"It works for you | Making you a Class I core: paid; the shop is at work | ! {Busy}", lines[2]);
            Assert.AreEqual(1, lines.Count(line => line.Contains(Busy)));
            CollectionAssert.Contains(lines, "Class I | Ready in 1 h 00 min (1.0 game days) | [Order 3,000 cr off]");
            CollectionAssert.Contains(lines, "Fit it to the Salt Moth | Ready in 5 min (2.0 game hours) | [Fit 100 cr off]");
            // One class with a reason of its own: then each row has its own.
            shop["classes"][2]["buy_blocked_text"] = JsonNode.FromString("Not for you.");
            Assert.AreEqual(3, Lines(shop).Count(line => line.Contains(Busy)));
        }

        [TestCase("registered", "You are registered as a Class III end user.")]
        [TestCase("suspended", "The Registry has suspended your registration.")]
        [TestCase("on_the_moon", "Your standing with the Registry is unknown.")]
        public void TheRegistration_HasItsState_AndNoButton(string status, string says)
        {
            var lines = Lines(Shop(), EndUser(status));
            Assert.AreEqual(says, lines[lines.IndexOf("== Your registration") + 1]);
            Assert.IsFalse(Rows(Shop(), EndUser(status)).Any(row => row.Acts?[0].Id == TacSimCoreTable.RegisterId));
        }

        [Test]
        public void TheRegister_ThatHasNotCome_SaysSo()
        {
            string At(string notice) => TacSimBayTableTests.Lines(TacSimCoreTable.Of(Shop(), null, notice, new TacSimCoreAsks())).SkipWhile(line => line != "== Your registration").ElementAt(1);
            Assert.AreEqual("Loading...", At("Loading..."));
            // And an offer without the hour of its answer has no time that is made up.
            StringAssert.Contains("| unknown | [Withdraw]", string.Join("\n", TacSimBayTableTests.Lines(TacSimCoreTable.Of(Shop(), null, null, new TacSimCoreAsks()))));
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
            StringAssert.Contains("5 h 00 min left", TacSimBayTableTests.Lines(Rows(shop, passed: 432_000d)).Last());
            StringAssert.Contains("| over |", TacSimBayTableTests.Lines(Rows(shop, passed: 900_000d)).Last());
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
            foreach (string says in new[] { "A shop | Nobody can go there.", "What the counter does for you now is unknown.", "What the shop makes is unknown.", "Which cores you hold is unknown.", "Which offers stand is unknown." }) CollectionAssert.Contains(lines, says);
            CollectionAssert.AreEqual(new[] { "== The shop", "The shop's records cannot be read." }, Lines(JsonNode.Parse(@"{""record_unreadable"":true}")));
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
            StringAssert.Contains("Press again to send: orders a Class I core for 3,000 cr", view.List.Shown);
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
            StringAssert.Contains("You are registered as a Class III end user.", view.List.Shown);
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

        [Test]
        public void WithNothingToOffer_ThereIsNoForm() => With((stage, view) => Assert.IsFalse(view.HasForm), stage =>
        {
            stage.Server.Frames["port.industry"]["core_shop"]["cores"] = JsonNode.NewArray();
            stage.Server.Frames["port.fleet"]["hulls"] = Fleet(("#4", "Passenger Moth", "charter"));
        });

        [Test]
        public void TheWayToTheShop_StandsBesideItsPlace() => With((stage, view) =>
        {
            StringAssert.Contains("Walk to the Visiting Berth Gallery", view.List.Shown);
            stage.StandIn("neighborhood.stickney_yards", "room.p02_pressure");
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.Works.Draw();
            StringAssert.DoesNotContain("Walk to", view.List.Shown);
            StringAssert.Contains("The core shop is in the Visiting Berth Gallery, Ceres Freeport.", view.List.Shown);
        });
    }
}
