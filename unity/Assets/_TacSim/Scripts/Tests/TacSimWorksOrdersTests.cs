using System;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using static TacSim.Tests.WorksFrames;

namespace TacSim.Tests
{
    /// <summary>The list of the orders at the works: what each one says, and what can be done with it. The orders are made of the one that the server was recorded with.</summary>
    [TestFixture]
    internal sealed class TacSimWorksOrdersTests
    {
        private const string Mined = "No port on the lane sells metal ore, run-of-mine.", Done = "That order is already finished.";

        private static void With(Action<WorksOrdersStage> check, params JsonNode[] orders)
        {
            using var stage = new WorksOrdersStage(server => WorksHas(server, orders));
            check(stage.Open());
        }

        private static string[] ActsOf(WorksOrdersStage stage, int order) => stage.KitButtons.Where(button => button.Id.StartsWith($"order:{order}:")).Select(button => $"{button.Id.Substring($"order:{order}:".Length)}{(button.State == TacSimKitState.Off ? " off" : string.Empty)}").ToArray();

        // ---- What an order is doing -------------------------------------------------------------------------------------

        [Test]
        public void EachState_HasItsWord_TheWordsOfTheServer_AndItsActs() => With(stage =>
        {
            Assert.AreEqual("Alloy refining | order 176 · 4 runs · Ceres Freeport fee 1,588 cr | waits | supplied, waiting for a slot | Cancel", stage.Row(176));
            Assert.AreEqual("Fittings batch | order 175 · 2 runs · Ceres Freeport fee 530 cr | runs | running, 2 of 12 work units | about some min left | Cancel", At(stage.Row(175)));
            Assert.AreEqual($"Fittings batch | order 174 · 1 run · Ceres Freeport fee 265 cr | runs | running, 9 of 12 work units | about some min left | Cancel | {TooFar}", At(stage.Row(174)));
            Assert.AreEqual("Metal ore milling | order 166 · 5 runs · Ceres Freeport fee 445 cr | ready | delivered, ready to collect | storage free for 1 d 3 h (27.0 game days) | Collect", At(stage.Row(166)));
            Assert.AreEqual("Carbon feedstock pressing | order 161 · 12 runs · Ceres Freeport fee 2,124 cr | ready | delivered, ready to collect | " +
                "Storage costs 847 cr an hour now (one game day). When the account is empty, the works keeps the goods. | Collect", stage.Row(161));
            Assert.AreEqual("Dray hull | order 160 · Ceres Freeport fee 24,459 cr | ready | delivered, ready to collect | storage free for 1 d 3 h (27.0 game days) | Commission", At(stage.Row(160)));
            Assert.AreEqual("Fittings batch | order 159 · 1 run · Ceres Freeport fee 265 cr | canceled | canceled | Ready to collect: the materials that are left. | Collect", stage.Row(159));
            Assert.AreEqual("Fittings batch | order 158 · 1 run · Ceres Freeport fee 265 cr | starts | starting | Cancel", stage.Row(158));
            Assert.AreEqual($"Fittings batch | order 157 · 1 run · Ceres Freeport fee 265 cr | done | done, delivering | Cancel | {Done}", stage.Row(157));
            WorksOrdersStage.KeepsTheRules(stage.List.Words, TooFar, Done);
        }, Order(176, "structural_alloys", 4, fee: 158_800), Running(Order(175, "fittings", 2, fee: 53_000), 2, 12), Running(Order(174), 9, 12), Ready(Order(166, "metals", 5, fee: 44_500), 27), Ready(Order(161, "carbon_feedstock", 12, fee: 212_400), 0),
            Ready(Order(160, "dray", front: "yard", fee: 2_445_900), 27), Put(Order(159, phase: "canceled", says: "canceled"), ("can_collect", JsonNode.FromBool(true)), ("can_cancel", JsonNode.FromBool(false))), Order(158, phase: "starting", says: "starting"),
            Put(Order(157, phase: "awaiting_delivery", says: "done, delivering"), ("can_cancel", JsonNode.FromBool(false)), ("cancel_blocked_text", Text(Done))));

        /// <summary>The clock goes on a little between the answer and the draw, and how it counts is held elsewhere.</summary>
        private static string At(string row) => Regex.Replace(row, @"about \d+ min left \([0-9.]+ game hours\)", "about some min left");

        /// <summary>A record that cannot be read, a word that the client does not know, and no word at all are three things, and none of them invents an act or a figure.</summary>
        [Test]
        public void WhatNobodyCanRead_IsUnknown_AndHasNoAct() => With(stage =>
        {
            Assert.AreEqual($"Fittings batch | order 180 · 1 run · Ceres Freeport fee 265 cr | unknown | running, 2 of 12 work units | {TacSimWorksWords.CannotBeRead}", stage.Row(180), "whatever its phase says");
            Assert.AreEqual($"Fittings batch | order 181 · 1 run · Ceres Freeport fee unknown | unknown | {TacSimWorksWords.CannotBeRead}", stage.Row(181), "no word of the server, and nothing in its place");
            Assert.AreEqual("Fittings batch | order 182 · 1 run · Ceres Freeport fee 265 cr | unknown | polishing | Cancel", stage.Row(182), "nothing is said of its record");
            CollectionAssert.IsEmpty(ActsOf(stage, 180).Concat(ActsOf(stage, 181)));
        }, Put(Running(Order(180), 2, 12), ("record_unreadable", JsonNode.FromBool(true)), ("can_collect", JsonNode.FromBool(true))), Put(Order(181, phase: null, says: null), ("pinned_fee_minor", JsonNode.Null)), Order(182, phase: "polishing", says: "polishing"));

        /// <summary>A higher fee is no state: it stands under the state of an order that waits, and never beside goods to collect.</summary>
        [Test]
        public void AFeeThatHasRisen_IsALineUnderTheState() => With(stage =>
        {
            StringAssert.Contains("| waits | supplied, waiting for a slot | The fee is 300 cr now. For that the order will be canceled, and the booking fee and the materials come back. | Cancel", stage.Row(170));
            StringAssert.Contains("| needs goods | booked, short 32 of metal ore, run-of-mine | The fee is 300 cr now. For that the order will be canceled once it has its materials, and the booking fee and the materials come back. | Deliver | Cancel",
                stage.Row(169));
            // A house at its own works paid no booking fee.
            StringAssert.Contains("For that the order will be canceled, and the materials come back. |", stage.Row(167));
            StringAssert.DoesNotContain("The fee is", stage.Row(168));
            CollectionAssert.AreEqual(new[] { "collect" }, ActsOf(stage, 168));
        }, Risen(Order(170)), Risen(Short(Order(169, "metals", 5), Lack(Ore, OreLabel, 18, 50, why: Mined, brings: 32))), Risen(Ready(Order(168), 27)), Put(Risen(Order(167)), ("booking_minor", JsonNode.FromLong(0))));

        private static JsonNode Risen(JsonNode order) => Put(order, ("fee_risen", JsonNode.FromBool(true)), ("live_fee_minor", JsonNode.FromLong(30_000)));

        /// <summary>While the counter settles, the line says so and the buttons are off with the words of the server. What is left of the time does not change for it.</summary>
        [Test]
        public void WhileTheCounterSettles_ItSaysSo_AndTheButtonIsOff() => With(stage =>
        {
            StringAssert.Contains($"| ready | delivered, ready to collect | storage free for 1 d 3 h (27.0 game days) {TacSimWorksOrders.Settling} | Collect | That order is still settling.", At(stage.Row(176)));
            CollectionAssert.AreEqual(new[] { "collect off" }, ActsOf(stage, 176));
        }, Put(Ready(Order(176), 27, "That order is still settling."), ("settling", JsonNode.FromBool(true))));

        /// <summary>The server counts whole units of work. An answer in the middle of one begins it not anew, and one that is far behind counts again.</summary>
        [Test]
        public void TheTimeThatIsLeft_DoesNotJumpBackAtAnAnswer() => With(stage =>
        {
            var orders = new TacSimWorksOrders(stage.Works.State, () => null, () => false);
            string Left(float passes, int done)
            {
                WorksOrdersStage.Wait(passes);
                stage.Now(Running(Order(175), done, 12));
                return orders.Open[0].State.Line.Split(' ')[1];
            }
            // A unit is two and a half minutes of the player.
            Assert.AreEqual("25", Left(0f, 2));
            Assert.AreEqual("23", Left(120f, 2), "the same unit");
            Assert.AreEqual("22", Left(45f, 3));
            Assert.AreEqual("23", Left(400f, 3), "its place stood still");
        }, Running(Order(175), 2, 12));

        // ---- Whose it is ------------------------------------------------------------------------------------------------

        [Test]
        public void AnOrderOfAColleague_HasNoCancel_AndNobodyPaysForIt() => With(stage =>
        {
            string[] rows = stage.List.List.Table.Shown.ToArray();
            Assert.AreEqual(("Yours | 2 open", "Larkline | an organization you act for · 2 open, not counted in your 16"), (rows[0], rows[3]));
            StringAssert.Contains("| booked, short 5 of carbon ore, run-of-mine | Booked for Larkline. | Deliver", stage.Row(171), "it can be that of the yard agent, whom the player paid for it");
            CollectionAssert.AreEqual(new[] { "deliver" }, ActsOf(stage, 171));
            Assert.AreEqual("carbon ore, run-of-mine | 0 of 5 delivered | 5 t of it in your hold", stage.Row(171, Carbon));
            StringAssert.Contains(" Ann booked it for Larkline. |", stage.Row(169), "staff are told the name");
            CollectionAssert.AreEqual(new[] { "collect" }, ActsOf(stage, 169));
            // What the player booked for it is one of their own, and counts.
            StringAssert.Contains("| What it makes goes to Larkline. | Cancel", stage.Row(173));
            Assert.AreEqual("2 of 16 that may be open, over all ports and sections", stage.List.Line);
        }, Order(174), OfLarkline(Order(173), byThePlayer: true), OfLarkline(Short(Order(171, "carbon_feedstock"), Lack(Carbon, CarbonLabel, 0, 5, "open", brings: 5))), Put(OfLarkline(Ready(Order(169), 27)), ("requester", JsonNode.Parse(@"{""kind"":""object"",""id"":""#7"",""name"":""Ann""}"))));

        // ---- The goods that it lacks ------------------------------------------------------------------------------------

        [Test]
        public void EachMissingGood_HasItsOwnRow_ItsSellerAndItsButton() => With(stage =>
        {
            Assert.AreEqual("carbon ore, run-of-mine | 4 of 10 delivered | 5 t from Freeport Works at 6 cr each | Pay bill 30 cr", stage.Row(172, Carbon), "one purchase can be for less than what is missing");
            Assert.AreEqual($"metal ore, run-of-mine | 18 of 50 delivered | 32 t of it in your hold | Pay bill | {Mined}", stage.Row(172, Ore));
            Assert.AreEqual("water ice, processed | 0 of 2 delivered | 2 t from Freeport Works, 200 cr | List it", stage.Row(172, "volatiles"));
            CollectionAssert.AreEqual(new[] { "deliver", "cancel", $"buy:{Carbon}", $"buy:{Ore} off", "buy:volatiles" }, ActsOf(stage, 172));
        }, Short(Order(172, "metals", 5), Lack(Carbon, CarbonLabel, 4, 10, "open", units: 5), Lack(Ore, OreLabel, 18, 50, why: Mined, brings: 32), Lack("volatiles", "water ice, processed", 0, 2, "unlisted", 10_000)));

        /// <summary>The line is the same for both presses: a first press on `List it` is no press on `Pay bill`, and each takes two of its own.</summary>
        [Test]
        public void AGoodIsListedFirst_AndPaidWithTwoPressesOfItsOwn() => With(stage =>
        {
            string buy = $"order:172:buy:{Carbon}", line = $"+works/buy 172={Carbon}";
            JsonNode Lacks(string offer) => Short(Order(172), Lack(Carbon, CarbonLabel, 0, 10, offer));
            stage.Press(buy);
            StringAssert.Contains("Press again to send: has Freeport Works list 10 t of carbon ore for you at 6 cr each. The next press buys.", stage.Row(172, Carbon));
            stage.Now(Lacks("private"));
            Assert.AreEqual((TacSimKitState.Rest, "Pay bill 60 cr"), (stage.ButtonsOf(buy)[0].State, stage.ButtonsOf(buy)[0].Says), "what waited was another act");
            StringAssert.Contains("| 10 t from Freeport Works at 6 cr each | held for you, 9 min left |", stage.Row(172, Carbon));
            stage.Press(buy);
            CollectionAssert.IsEmpty(stage.Sent);
            StringAssert.Contains("Press again to send: buys 10 t of carbon ore from Freeport Works for 60 cr.", stage.Row(172, Carbon));
            stage.Press(buy);
            stage.Press(buy);
            CollectionAssert.AreEqual(new[] { line }, stage.Sent, "it goes out once");
            stage.Now(Lacks("unlisted"));
            stage.Press(buy);
            stage.Press(buy);
            CollectionAssert.AreEqual(new[] { line, line }, stage.Sent);
        }, Short(Order(172), Lack(Carbon, CarbonLabel, 0, 10, "unlisted")));

        [Test]
        public void AnOfferThatLapses_TakesItsButtonOff_AndTheWorksIsAskedAgain() => With(stage =>
        {
            string buy = $"order:172:buy:{Carbon}";
            StringAssert.Contains("held for you, 1 min left", stage.Row(172, Carbon));
            WorksOrdersStage.Wait(60f);
            stage.Works.Draw();
            StringAssert.Contains("held for you, under 1 min left", stage.Row(172, Carbon));
            WorksOrdersStage.Wait(40f);
            stage.Server.Asked.Clear();
            stage.Works.Follow();
            StringAssert.Contains(TacSimWorksOrders.OfferOver, stage.Row(172, Carbon));
            Assert.AreEqual(TacSimKitState.Off, stage.ButtonsOf(buy)[0].State, "a press would list it once more in place of paying");
            stage.Settle();
            Assert.AreEqual(1, stage.Server.Asked.Count(ask => ask.Contains("orders")));
            stage.Works.Follow();
            stage.Settle();
            Assert.AreEqual(1, stage.Server.Asked.Count(ask => ask.Contains("orders")), "not in every second");
        }, Short(Order(172), Lack(Carbon, CarbonLabel, 0, 10, "private", minutes: 1)));

        [Test]
        public void APriceThatWasNotSent_IsNotPaid() => With(stage =>
        {
            CollectionAssert.AreEqual(new[] { "deliver off", "cancel off", $"buy:{Carbon} off" }, ActsOf(stage, 172));
            StringAssert.Contains(TacSimBayDesk.NotSaidHowMuch, stage.Row(172));
            StringAssert.Contains(TacSimBayDesk.NotSaidHowMuch, stage.Row(172, Carbon));
        }, Put(WithoutPrice(Short(Order(172), Lack(Carbon, CarbonLabel, 0, 10, "open"))), ("booking_minor", JsonNode.Null)));

        private static JsonNode WithoutPrice(JsonNode order)
        {
            order["bill"][0]["next_purchase"]["total_minor"] = JsonNode.Null;
            return order;
        }

        /// <summary>What was delivered whole has no row, and a good of which nobody says how much is missing has one.</summary>
        [Test]
        public void AGoodThatIsThere_HasNoRow() => With(stage =>
        {
            Assert.IsNull(stage.Row(172, Alloy));
            StringAssert.Contains("| unknown of 10 delivered", stage.Row(172, Carbon));
        }, Unsaid(Short(Order(172), Lack(Alloy, AlloyLabel, 5, 5, why: "It is covered."), Lack(Carbon, CarbonLabel, 0, 10, "open"))));

        private static JsonNode Unsaid(JsonNode order)
        {
            (order["bill"][1]["delivered"], order["bill"][1]["shortfall"]) = (JsonNode.Null, JsonNode.Null);
            return order;
        }

        /// <summary>The pill has a column of its own, and stands at its left end under the head.</summary>
        [Test]
        public void APillOfItsOwnColumn_StandsWhereItsWordsWould() => With(stage =>
        {
            var all = stage.Hud.Terminal.Root.GetComponentsInChildren<UnityEngine.RectTransform>().Where(one => one.name == "Tag").Select(one => one.offsetMin.x).Distinct().ToList();
            CollectionAssert.AreEqual(new[] { 246f }, all, "pills of different widths begin at one line");
        }, Order(176), Short(Order(175), Lack(Carbon, CarbonLabel, 0, 10, "open")), Ready(Order(174), 27));

        // ---- Cancel -----------------------------------------------------------------------------------------------------

        [TestCase(84_700, 0, "cancels order 175. The booking fee of 847 cr is lost.")]
        [TestCase(84_700, 12_000, "cancels order 175. The booking fee of 847 cr and 120 cr for the work done are lost.")]
        [TestCase(0, 0, "cancels order 175.")]
        [TestCase(0, 12_000, "cancels order 175. 120 cr for the work done are lost.")]
        public void ACancellation_SaysWhatIsLost(int booking, int forfeit, string says) => With(stage =>
        {
            stage.Press("order:175:cancel");
            StringAssert.EndsWith($"| Confirm cancel | Press again to send: {says}", stage.Row(175));
            CollectionAssert.IsEmpty(stage.Sent);
            stage.Press("order:175:cancel");
            CollectionAssert.AreEqual(new[] { "+works/cancel 175" }, stage.Sent);
        }, Put(Running(Order(175), 2, 12, forfeit), ("booking_minor", JsonNode.FromLong(booking))));

        // ---- Collecting -------------------------------------------------------------------------------------------------

        /// <summary>The hold takes 100 t. Each of the three fits alone, and two of them together.</summary>
        [Test]
        public void CollectAll_TakesWhatFitsOneAfterAnother_AndSendsThemInTurn() => With(stage =>
        {
            Assert.AreEqual("Collect all 3", stage.List.CollectAll.Says, "the hull takes no room");
            stage.Press(TacSimWorksOrders.AllId);
            CollectionAssert.AreEqual(new[] { "+works/collect 176" }, stage.Sent);
            Assert.AreEqual("Collecting...", stage.List.CollectAll.Says);
            stage.Works.Draw();
            CollectionAssert.AreEqual(new[] { "collect off" }, ActsOf(stage, 174), "nothing goes out beside a run");
            // Its goods are on the way, and then they are in.
            stage.Now(Put(Ready(Order(176, "metals", 12), 27, "That order is still settling."), ("settling", JsonNode.FromBool(true))), Ready(Order(175, "metals", 12), 27), Ready(Order(174, "metals", 12), 27), Ready(Order(160, "dray", front: "yard"), 27));
            Assert.AreEqual(1, stage.Sent.Length);
            stage.Now(Ready(Order(175, "metals", 12), 27), Ready(Order(174, "metals", 12), 27), Ready(Order(160, "dray", front: "yard"), 27));
            CollectionAssert.AreEqual(new[] { "+works/collect 176", "+works/collect 175" }, stage.Sent);
            stage.Now(Ready(Order(174, "metals", 12), 27), Ready(Order(160, "dray", front: "yard"), 27));
            CollectionAssert.AreEqual(new[] { "+works/collect 176", "+works/collect 175", "+yard/collect 160" }, stage.Sent);
            stage.Now(Ready(Order(174, "metals", 12), 27));
            Assert.AreEqual(string.Empty, stage.List.CollectAll.Says, "one alone has its own button");
            CollectionAssert.AreEqual(new[] { "collect" }, ActsOf(stage, 174));
        }, Ready(Order(176, "metals", 12), 27), Ready(Order(175, "metals", 12), 27), Ready(Order(174, "metals", 12), 27), Ready(Order(160, "dray", front: "yard"), 27));

        [Test]
        public void ARunThatStops_SaysHowFarItCame() => With(stage =>
        {
            stage.Press(TacSimWorksOrders.AllId);
            stage.Hud.BatchQueue.Stop("The connection was lost.");
            stage.Settle();
            StringAssert.Contains("The connection was lost. 1 of 2 went out.", stage.List.Words);
            Assert.AreEqual("Collect all 2", stage.List.CollectAll.Says);
        }, Ready(Order(176), 27), Ready(Order(175), 27));

        /// <summary>A run of another window goes alone as well, and the list says once why its buttons are off.</summary>
        [Test]
        public void BesideARunOfAnotherWindow_NothingGoesOut() => With(stage =>
        {
            stage.Game().CoordinatorBatchQueueForTests.Enqueue(new[] { "+market/buy 1=1", "+market/buy 2=1" }, _ => { });
            stage.Works.Draw();
            Assert.AreEqual((TacSimKitState.Off, 1), (stage.ButtonsOf("order:176:collect")[0].State, stage.List.Words.Split('\n').Count(line => line == TacSimWorksOrdersView.RunIsOut)));
            Assert.AreEqual(TacSimKitState.Off, stage.List.CollectAll.State);
            stage.Game().CoordinatorBatchQueueForTests.Stop(null);
            stage.Works.Draw();
            Assert.AreEqual(TacSimKitState.Rest, stage.ButtonsOf("order:176:collect")[0].State);
            StringAssert.DoesNotContain(TacSimWorksOrdersView.RunIsOut, stage.List.Words);
        }, Ready(Order(176), 27), Ready(Order(175), 27));

        /// <summary>The server takes the order and gives the move up later, so the client says before the press that it does not fit.</summary>
        [Test]
        public void WhatDoesNotFit_IsOffWithTheRoomThatThereIs()
        {
            void Hold(int cargo, string metals, string canceled, string hull)
            {
                using var stage = new WorksOrdersStage(server =>
                {
                    server.Frames["port.trade"]["ship"]["stowage"]["cargo_kg"] = JsonNode.FromLong(cargo * 1_000L);
                    var left = Put(Order(159, phase: "canceled", says: "canceled"), ("can_collect", JsonNode.FromBool(true)));
                    left["bill"].Add(Lack(Alloy, AlloyLabel, 3, 5));
                    left["bill"].Add(Lack(Carbon, CarbonLabel, 3, 5));
                    WorksHas(server, Ready(Order(176, "metals", 5), 27), left, Ready(Order(160, "dray", front: "yard"), 27));
                });
                stage.Open();
                string Why(int order) => stage.ButtonsOf($"order:{order}:collect")[0] is { State: TacSimKitState.Off } button ? button.Line : string.Empty;
                Assert.AreEqual((metals, canceled, hull), (Why(176), Why(159), Why(160)), $"{cargo} t aboard");
            }
            // 20 t of metals, 6 t of materials.
            Hold(0, string.Empty, string.Empty, string.Empty);
            Hold(80, string.Empty, string.Empty, string.Empty);
            Hold(96, "Room for 4 t", "No room in the hold for all of it", string.Empty);
            Hold(100, TacSimWorksOrders.FullHold, "No room in the hold for all of it", string.Empty);
        }

        /// <summary>The hold can be full by its volume while it could carry more.</summary>
        [Test]
        public void ARoomByVolume_CountsAsTheRoomByMassDoes()
        {
            using var stage = new WorksOrdersStage(server =>
            {
                server.Frames["port.trade"]["ship"]["stowage"]["cargo_l"] = JsonNode.FromLong(119_000);
                WorksHas(server, Ready(Order(176, "metals", 5), 27));
            });
            // 400 l a tonne, and 1,000 l are free.
            Assert.AreEqual("Room for 2 t", stage.Open().ButtonsOf("order:176:collect")[0].Line);
        }

        /// <summary>The reason of the server stands whole, and where nobody knows the room the server has the word.</summary>
        [Test]
        public void WithoutAShipHere_TheServerSaysWhy_AndTheClientNothing()
        {
            const string why = "No hold of yours is docked here.";
            using var stage = new WorksOrdersStage(server =>
            {
                server.Frames["port.trade"]["ship"]["port"] = Text("stickney_port");
                WorksHas(server, Ready(Order(176, "metals", 5000), 27, why), Ready(Order(175, "metals", 5000), 27));
            });
            stage.Open();
            StringAssert.EndsWith($"Collect | {why}", stage.Row(176));
            CollectionAssert.AreEqual(new[] { "collect" }, ActsOf(stage, 175));
        }

        /// <summary>The run presses each of them, so what the works said late of one is over with it.</summary>
        [Test]
        public void ACollectAll_EndsWhatWasSaidLate() => With(stage =>
        {
            const string line = "Order 176: the goods could not be moved; nothing moved.";
            stage.Stage.Game.SimulateServerSystemLineForTests(line);
            stage.Settle();
            StringAssert.Contains(line, stage.Row(176));
            stage.Press(TacSimWorksOrders.AllId);
            StringAssert.DoesNotContain(line, stage.Row(176));
        }, Ready(Order(176), 27), Ready(Order(175), 27));

        // ---- What the server refuses ------------------------------------------------------------------------------------

        /// <summary>The works gives a move up long after the press, in a line of its own. It stands under its order alone.</summary>
        [Test]
        public void AMoveThatFailsLater_StandsUnderItsOrder_UntilTheNextPressOnIt() => With(stage =>
        {
            const string line = "Order 166: the goods could not be moved; nothing moved.";
            stage.Press("order:166:collect");
            stage.Settle(5_000);
            Assert.AreEqual(TacSimKitState.Rest, stage.ButtonsOf("order:166:collect")[0].State, "the orders were read again, and nothing was said");
            stage.Stage.Game.SimulateServerSystemLineForTests(line);
            stage.Settle();
            StringAssert.EndsWith($"| Collect | {line}", stage.Row(166));
            StringAssert.DoesNotContain(line, stage.Row(165));
            stage.Press("order:165:collect");
            stage.Settle();
            StringAssert.EndsWith(line, stage.Row(166), "a press on another order changes nothing");
            stage.Press("order:166:collect");
            StringAssert.DoesNotContain(line, stage.Row(166));
            CollectionAssert.AreEqual(new[] { "+works/collect 166", "+works/collect 165", "+works/collect 166" }, stage.Sent);
        }, Ready(Order(166), 27), Ready(Order(165), 27));

        [Test]
        public void ARefusalAtOnce_StandsUnderTheGoodThatItIsAbout() => With(stage =>
        {
            stage.Server.Silent = true;
            stage.Press($"order:172:buy:{Carbon}");
            stage.Press($"order:172:buy:{Carbon}");
            stage.Works.Hear(TacSimLogLine.OfServer("error", "Somebody bought it first.", "Somebody bought it first."));
            StringAssert.EndsWith("Somebody bought it first.", stage.Row(172, Carbon));
            StringAssert.DoesNotContain("Somebody", stage.Row(172));
        }, Short(Order(172), Lack(Carbon, CarbonLabel, 0, 10, "open")));

        // ---- Another port, and aboard -----------------------------------------------------------------------------------

        /// <summary>The state and the time that is left stand as for any other order, since goods lie there that will cost storage.</summary>
        [Test]
        public void AnOrderAtAnotherPort_SaysWhatItIsDoing_AndWhereItIs() => With(stage =>
        {
            Assert.AreEqual("Point-defense rounds, boxed | order 173 · 8 runs · Stickney Yards fee 265 cr | ready | delivered, ready to collect | storage free for 3 h 00 min (3.0 game days) It is at Stickney Yards, and what you do with it is done there.", stage.Row(173));
            StringAssert.Contains("It is at Yard Maintenance Spine, and", stage.Row(171), "without a port the name of its works");
            Assert.AreEqual("carbon ore, run-of-mine | 0 of 10 delivered", stage.Row(171, Carbon));
            CollectionAssert.IsEmpty(ActsOf(stage, 173).Concat(ActsOf(stage, 171)));
            Assert.AreEqual(string.Empty, stage.List.CollectAll.Says);
        }, AtStickney(Ready(Order(173, "pd_box", 8), 3)), AtStickney(Ready(Order(172), 3)), Put(AtStickney(Short(Order(171), Lack(Carbon, CarbonLabel, 0, 10, "open", brings: 3))), ("port_name", JsonNode.Null)));

        [Test]
        public void AboardAtThePortOfAnOrder_ItSaysThatThePortHasItsCounter()
        {
            using var stage = new WorksOrdersStage(server =>
            {
                WorksHas(server, Ready(Order(176), 27), AtStickney(Order(173)));
                Aboard(server);
            }, room: "bridge");
            stage.Open();
            StringAssert.Contains(TacSimWorksOrders.Aboard, stage.Row(176));
            StringAssert.Contains("It is at Stickney Yards, and", stage.Row(173));
            CollectionAssert.IsEmpty(ActsOf(stage, 176));
        }

        // ---- The finished ones, and an empty list -----------------------------------------------------------------------

        [Test]
        public void TheFinishedOrders_StandBehindAButton_TheNewestEight()
        {
            var closed = Enumerable.Range(0, 11).Select(i => Closed(Order(150 - i), i == 1 ? "seized" : i == 2 ? "canceled" : "collected")).ToArray();
            closed[0]["commission"] = JsonNode.Parse(@"{""mark"":""FPC-D-0403"",""is_ship"":true,""is_done"":true,""hull_id"":""#44"",""hull_name"":""Gray Heron""}");
            With(stage =>
            {
                Assert.IsNull(stage.Row(150));
                Assert.AreEqual("Show finished orders", stage.List.Finished.Says);
                float wide = stage.List.Finished.Root.sizeDelta.x;
                stage.Press(TacSimWorksOrdersView.FinishedId);
                Assert.AreEqual(("Hide finished orders", wide), (stage.List.Finished.Says, stage.List.Finished.Root.sizeDelta.x));
                StringAssert.EndsWith("| collected | collected | It made FPC-D-0403: Gray Heron (#44).", stage.Row(150));
                StringAssert.EndsWith("| taken | seized | Its storage was not paid, and the works kept the goods.", stage.Row(149));
                StringAssert.EndsWith("| canceled | canceled", stage.Row(148));
                StringAssert.EndsWith("| collected | collected", stage.Row(143));
                Assert.IsNull(stage.Row(142));
                Assert.AreEqual("3 more not shown.", stage.Shown("FinishedMore"));
                Assert.IsTrue(closed.All(order => ActsOf(stage, (int)order.Long("id")).Length == 0));
                stage.Press(TacSimWorksOrdersView.FinishedId);
                Assert.IsNull(stage.Row(150));
            }, new[] { Order(176) }.Concat(closed).ToArray());
        }

        /// <summary>The server has those of the player first, whatever their age. An order that somebody else booked says whose it was.</summary>
        [Test]
        public void TheFinishedOrders_OfAnOrganization_StandByTheirAge_AndSayWhoseTheyWere()
        {
            JsonNode Of(int id, long booked, JsonNode order) => Put(Closed(order, "collected"), ("booked_ic", JsonNode.FromLong(booked)));
            var own = Enumerable.Range(0, 8).Select(i => Of(150 - i, 5_000 - i, Order(150 - i)));
            var ofHouse = new[]
            {
                Of(160, 9_000, OfLarkline(Order(160))), Of(139, 8_000, Put(OfLarkline(Order(139)), ("requester", JsonNode.Parse(@"{""kind"":""object"",""id"":""#7"",""name"":""Ann""}")))), Of(138, 7_000, OfLarkline(Order(138), byThePlayer: true)),
                Of(137, 10, OfLarkline(Order(137))),
            };
            With(stage =>
            {
                stage.Press(TacSimWorksOrdersView.FinishedId);
                CollectionAssert.AreEqual(new[] { 160, 139, 138, 150, 149, 148, 147, 146 }.Select(id => TacSimWorksOrdersView.RowName + id),
                    stage.List.List.Table.Standing.Select(row => row.Key).Where(key => key.StartsWith(TacSimWorksOrdersView.RowName)));
                StringAssert.EndsWith("| collected | collected | Booked for Larkline.", stage.Row(160));
                StringAssert.EndsWith("| collected | collected | Ann booked it for Larkline.", stage.Row(139));
                StringAssert.EndsWith("| collected | collected | Booked for Larkline.", stage.Row(138));
                StringAssert.EndsWith("| collected | collected", stage.Row(150));
                Assert.AreEqual("4 more not shown.", stage.Shown("FinishedMore"));
            }, own.Concat(ofHouse).ToArray());
        }

        [Test]
        public void AnEmptyList_AndOneThatCannotBeReadWhole_SayWhichTheyAre()
        {
            const string none = "You have no open order.", dark = "A record cannot be read, so there can be more.";
            With(stage =>
            {
                StringAssert.Contains(none, stage.List.Words);
                Assert.AreEqual(string.Empty, stage.List.Finished.Says, "there is nothing behind it");
                stage.Server.Frames["port.industry"]["orders"]["record_unreadable"] = JsonNode.FromBool(true);
                stage.Server.Frames["port.industry"]["open_contract_count"] = JsonNode.Null;
                stage.Changed();
                StringAssert.Contains($"{dark}\n{none}", stage.List.Words);
                Assert.AreEqual("16 may be open, over all ports and sections. How many are is unknown.", stage.List.Line);
                stage.Server.Frames["port.industry"]["orders"]["record_unreadable"] = JsonNode.FromBool(false);
                (stage.Server.Frames["port.industry"]["orders"]["truncated"], stage.Server.Frames["port.industry"]["orders"]["rows"]) = (JsonNode.FromBool(true), BookFeed.List(Order(176))["rows"]);
                stage.Server.Frames["port.industry"]["orders"]["total"] = JsonNode.FromLong(70);
                stage.Changed();
                StringAssert.Contains("69 more not shown.", stage.List.Words);
            });
        }

        [Test]
        public void ARefusedQuestion_ShowsTheLineOfTheServer()
        {
            using var stage = new WorksOrdersStage();
            stage.Server.Refusal = "You ask too fast.";
            stage.Open();
            StringAssert.Contains("You ask too fast.", stage.List.Words);
            StringAssert.DoesNotContain("no open order", stage.List.Words);
            Assert.IsNull(stage.List.Line);
        }

        [Test]
        public void AnotherCharacter_FindsTheListClosed() => With(stage =>
        {
            stage.Press(TacSimWorksOrdersView.FinishedId);
            stage.Hud.ResetSessionState();
            stage.Settle();
            stage.Open();
            Assert.AreEqual("Show finished orders", stage.List.Finished.Says);
        }, Closed(Order(150), "collected"));
    }

    internal static class WorksOrdersStageExtensions
    {
        internal static Core.TacSimGameCoordinator Game(this WorksOrdersStage stage) => stage.Stage.Game;
    }
}
