using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using Time = TacSim.Time;

namespace TacSim.Tests
{
    /// <summary>What the parts of the works read: the port, its recipes, the orders, the quote, and what is in the hold. The frames are those of the server.</summary>
    [TestFixture]
    internal sealed class TacSimWorksStateTests
    {
        private RecordedPortServer _server;
        private TacSimTradeAndShipState _trade;
        private TacSimWorksState _works;
        private MushQuestCheckpoint _step;
        private readonly HashSet<string> _out = new HashSet<string>();
        private int _changes;

        [SetUp]
        public void SetUp()
        {
            _server = new RecordedPortServer();
            _trade = new TacSimTradeAndShipState();
            _step = null;
            _out.Clear();
            _changes = 0;
            _works = new TacSimWorksState(() => _trade, () => _step, _out.Contains, () => _changes++);
            At("stickney", "Stickney Yards");
        }

        [TearDown]
        public void TearDown() => _server.Dispose();

        /// <summary>The player stands at this port, by the trade feed and by that of the works. Empty for no port.</summary>
        private void At(string venue, string name = null, string aboard = null, string ship = null, string items = "")
        {
            var frame = _server.Frames["port.industry"];
            frame["venue"] = venue.Length == 0 ? JsonNode.Null : JsonNode.FromString(venue);
            frame["port_name"] = name == null ? JsonNode.Null : JsonNode.FromString(name);
            frame["aboard_docked_port_name"] = aboard == null ? JsonNode.Null : JsonNode.FromString(aboard);
            _trade.ApplyPortTradeFeed(JsonNode.Parse($@"{{""enabled"":true,""venue"":""{venue}"",""port_name"":""{name}"",""aboard_docked_port"":""{(aboard == null ? string.Empty : "ceres")}"",
                ""ship"":{(ship == null ? "null" : $@"{{""hull_id"":""#200"",""hull_name"":""Salt Moth"",""docked"":true,""berth_state"":""docked"",""port"":""{ship}_port"",""stowage"":{{""cargo_kg"":35000,""cargo_limit_kg"":100000,""cargo_l"":17000,""cargo_limit_l"":120000,""items"":[{items}]}}}}")}}}"));
        }

        private void Follow(double ms = 2_000)
        {
            for (int turn = 0; turn < 2; turn++)
            {
                _works.Follow(true, _server.Client.PortFeeds);
                _server.Pass(ms / 2);
                Time.unscaledTime += (float)(ms / 2_000);
                _works.Read();
            }
        }

        private JsonNode Frame => _server.Frames["port.industry"];
        private JsonNode Order => Frame["orders"]["rows"][0];
        private static readonly TacSimWorksSection[] OfRecipes =
        {
            TacSimWorksSection.Refining, TacSimWorksSection.Munitions, TacSimWorksSection.Parts, TacSimWorksSection.Modules, TacSimWorksSection.LightYard, TacSimWorksSection.HeavyYard,
        };
        private int?[] Counts => OfRecipes.Select(_works.CountOf).ToArray();
        private static string Item(string good, int qty, int movable, int handingOver = 0) => $@"{{""good"":""tacsim:{good}"",""label"":""{good}"",""qty"":{qty},""movable_qty"":{movable},""handing_over_qty"":{handingOver}}}";

        // ---- The recipes of the port ------------------------------------------------------------------------------------

        [Test]
        public void TheRecipesOfTheFeed_StandInTheirSections_InTheOrderOfTheWorks()
        {
            Assert.AreEqual(TacSimWorksWhere.Loading, _works.Place.Where);
            Assert.IsTrue(OfRecipes.Append(TacSimWorksSection.Orders).All(section => _works.CountOf(section) == null), "nobody has said anything, and that is never 0");
            Follow();
            Assert.AreEqual((TacSimWorksWhere.Here, "stickney", "Stickney Yards"), (_works.Place.Where, _works.Place.Port, _works.Place.Name));
            CollectionAssert.AreEqual(new int?[] { 5, 8, 13, 3, 6, 11 }, Counts);
            Assert.AreEqual(1, _works.CountOf(TacSimWorksSection.Orders));
            foreach (var section in new[] { TacSimWorksSection.CoopYard, TacSimWorksSection.ShipBay, TacSimWorksSection.Operations }) Assert.IsNull(_works.CountOf(section), $"{section} has nothing to count");
            string[] Ids(string front) => Frame["recipes"][front]["rows"].AsArray().Select(row => row.Str("recipe")).ToArray();
            CollectionAssert.AreEquivalent(Ids("works").Concat(Ids("yard")), OfRecipes.SelectMany(_works.RecipesOf).Select(recipe => recipe.Id));
            foreach (var section in OfRecipes)
                CollectionAssert.AreEqual(Ids(TacSimWorksWords.FrontOf(section)).Where(id => _works.SectionOf(id) == section), _works.RecipesOf(section).Select(recipe => recipe.Id), $"{section}");
            CollectionAssert.AreEqual(new[] { "Carbon feedstock pressing", "Fittings batch", "Metal ore milling", "Alloy refining", "Ice ore milling" }, _works.RecipesOf(TacSimWorksSection.Refining).Select(recipe => recipe.Name));
            var dray = _works.RecipeOf("dray");
            Assert.AreEqual((TacSimWorksSection.LightYard, 1, 2_445_900L, 288), (dray.Section, dray.MostRuns, dray.FeeMinor, dray.WorkUnits));
            Assert.AreEqual(Frame["recipes"]["yard"]["rows"][2]["inputs"].Count, dray.Inputs.Count, "the parts of a hull are on its bill too");
        }

        /// <summary>A recipe that the reference does not know is there all the same, by its word.</summary>
        [Test]
        public void ARecipeThatTheReferenceDoesNotKnow_IsNotLeftOut()
        {
            var row = Frame["recipes"]["works"]["rows"][2];
            row["recipe"] = JsonNode.FromString("moon_glass");
            row["outputs"][0]["good"] = JsonNode.FromString("moon_glass");
            Follow();
            Assert.AreEqual((TacSimWorksSection.Refining, "Moon glass"), (_works.RecipeOf("moon_glass").Section, _works.RecipeOf("moon_glass").Name));
        }

        [Test]
        public void OpeningTheTab_TakesTwoRequests()
        {
            _server.Asked.Clear();
            Follow();
            CollectionAssert.AreEquivalent(new[] { @"port.industry {""sections"":[""facilities"",""recipes""]}", @"port.industry {""include_closed"":true,""sections"":[""orders""]}" }, _server.Asked);
            _server.Asked.Clear();
            Follow();
            CollectionAssert.IsEmpty(_server.Asked, "nothing asks by itself");
        }

        /// <summary>The recipes of one port are never shown at the next one, neither before its answer comes nor after.</summary>
        [Test]
        public void AtAnotherPort_NothingOfTheFirstOneIsLeft()
        {
            Follow();
            _works.Ask("dray");
            Follow();
            Frame["facilities"]["yard"]["is_heavy_yard"] = JsonNode.FromBool(false);
            Frame["recipes"]["yard"]["rows"].AsArray().RemoveAll(row => row.Bool("requires_heavy_yard"));
            _server.Silent = true;
            At("ceres", "Ceres Freeport");
            _works.Follow(true, _server.Client.PortFeeds);
            _works.Read();
            Assert.AreEqual(TacSimWorksWhere.Loading, _works.Place.Where);
            CollectionAssert.AreEqual(new int?[6], Counts);
            Assert.IsNull(_works.Front("yard"));
            Assert.IsFalse(_works.IsKnown("yard"));
            Assert.IsNull(_works.RecipeOf("dray"));
            Assert.IsNull(_works.Asked, "the quote was one of the yard there");
            Assert.IsNull(_works.LastQuote);
            Assert.AreEqual(0, _works.Open.Count);
            _server.Silent = false;
            Follow(12_000);
            Assert.AreEqual((TacSimWorksWhere.Here, "ceres"), (_works.Place.Where, _works.Place.Port));
            CollectionAssert.AreEqual(new int?[] { 5, 8, 13, 3, 6, null }, Counts, "a yard that is no heavy one has no such section");
            Assert.IsFalse(_works.Has(TacSimWorksSection.HeavyYard));
        }

        [Test]
        public void AboardAndNowhere_AreNoPort()
        {
            Frame["facilities"] = JsonNode.Parse(@"{""works"":null,""yard"":null}");
            Frame["recipes"] = JsonNode.Parse(@"{""works"":null,""yard"":null}");
            At(string.Empty, aboard: "Ceres Freeport");
            Follow();
            Assert.AreEqual((TacSimWorksWhere.Aboard, string.Empty, "Ceres Freeport"), (_works.Place.Where, _works.Place.Port, _works.Place.Name));
            Assert.IsTrue(_works.IsKnown("works"));
            Assert.IsNull(_works.Front("works"));
            CollectionAssert.AreEqual(new int?[6], Counts);
            At(string.Empty);
            _works.AskAgain();
            Follow();
            Assert.AreEqual(TacSimWorksWhere.Nowhere, _works.Place.Where);
        }

        [Test]
        public void NoAnswer_AndARefusal_SayWhatTheyAre()
        {
            _server.Silent = true;
            Follow(24_000);
            Assert.AreEqual((TacSimWorksWhere.NoAnswer, "No answer from the game."), (_works.Place.Where, _works.Place.Words));
            CollectionAssert.AreEqual(new int?[6], Counts);
            _server.Silent = false;
            _server.Refusal = "Too many requests. Wait a moment.";
            _works.AskAgain();
            Follow();
            Assert.AreEqual((TacSimWorksWhere.Refused, "Too many requests. Wait a moment."), (_works.Place.Where, _works.Place.Words));
        }

        // ---- The orders and the quest -----------------------------------------------------------------------------------

        private static MushQuestCheckpoint Step(string recipe, string port, int need, int pending = 0, string stage = "order") => new MushQuestCheckpoint
        {
            Objective = new MushQuestObjective { Kind = TacSimQuestProgress.WorksStep, Recipe = recipe, Market = port, Runs = need }, Progress = new MushQuestProgress { Need = need, Pending = pending, Stage = stage },
        };

        private string OrderOfTheQuest => _step == null ? null : TacSimQuestProgress.OrdersFor(_step, _works.Orders)?.FirstOrDefault()?.Long("id").ToString();

        [Test]
        public void TheOrderOfTheQuest_IsTheOneOfItsRecipeAtItsPort()
        {
            _step = Step("fittings", "stickney", 1, pending: 1, stage: "supply");
            Follow();
            Assert.AreEqual("170", OrderOfTheQuest);
            _step = Step("fittings", "ceres", 1, pending: 1, stage: "supply");
            Assert.IsNull(OrderOfTheQuest, "an order of the same recipe at another port");
            _step = Step("metals", "stickney", 1, pending: 1, stage: "supply");
            Assert.IsNull(OrderOfTheQuest);
        }

        /// <summary>From another port the order says itself where it is, so how many runs it has does not matter.</summary>
        [Test]
        public void FromAnotherPort_TheOrderSaysWhereItIs()
        {
            Order["at_current_port"] = JsonNode.FromBool(false);
            At("ceres", "Ceres Freeport");
            _step = Step("fittings", "stickney", 5, pending: 5, stage: "supply");
            Follow();
            Assert.AreEqual("170", OrderOfTheQuest);
            Order["venue"] = JsonNode.FromString("ceres");
            _works.AskAgain();
            Follow();
            Assert.IsNull(OrderOfTheQuest, "it is at a third place");
            // A server that does not say it leaves only the number of runs to go by.
            Order.RemoveKey("venue");
            _works.AskAgain();
            Follow();
            Assert.IsNull(OrderOfTheQuest);
            _step = Step("fittings", "stickney", 1, pending: 1, stage: "supply");
            Assert.AreEqual("170", OrderOfTheQuest);
        }

        private const string GivenUp = "Order 170: the goods could not be moved; nothing moved.";
        private void Says(string topic, string words) => _works.Hear(TacSimLogLine.OfServer(topic, words, words));

        /// <summary>The real line, with the topic that the server gives it: long after the press, and after the orders were read again.</summary>
        [Test]
        public void AMoveThatTheWorksGaveUp_StandsAtItsOrder_UntilTheNextPressOnIt()
        {
            Follow();
            _works.Pressed("order:170:deliver", "+works/deliver 170=all");
            _works.AskAgain();
            Follow();
            Says("system", GivenUp);
            Assert.AreEqual((GivenUp, (string)null, 1), (_works.LateRefusal("170"), _works.LateRefusal("171"), _changes));
            _works.Pressed("order:171:deliver", "+works/deliver 171=all");
            _works.AskAgain();
            Follow();
            Assert.AreEqual(GivenUp, _works.LateRefusal("170"), "its order is as it was");
            _works.Pressed("order:170:deliver", "+works/deliver 170=all");
            Assert.IsNull(_works.LateRefusal("170"));
        }

        [Test]
        public void AMoveThatTheWorksGaveUp_IsOver_WhenTheOrderGoesOn()
        {
            Says("system", GivenUp);
            Follow();
            Assert.AreEqual(GivenUp, _works.LateRefusal("170"), "it was heard before the order was read");
            Order["phase"] = JsonNode.FromString("running");
            _works.AskAgain();
            Follow();
            Assert.IsNull(_works.LateRefusal("170"));
            Says("system", GivenUp);
            _works.Forget();
            Assert.IsNull(_works.LateRefusal("170"), "another character plays");
        }

        [Test]
        public void TheSentenceOfAGivenUpMove_IsThatOfTheServer()
        {
            string works = ShippedLane.Rust("tacsim/src/port/works.rs");
            StringAssert.Contains($@"""Order {{}}{TacSimWorksWords.MoveGivenUp}""", works);
            StringAssert.Contains($"ctx.out.info(", works.Substring(works.IndexOf("if owed.tries >= MAX_TRIES", System.StringComparison.Ordinal), 200));
            Assert.AreEqual("170", TacSimWorksWords.OrderOfLine(GivenUp));
            foreach (string other in new[] { "Order 170 is booked.", "Ann says, \"Order 170: the goods could not be moved; nothing moved.\"", GivenUp + " ", string.Empty, null }) Assert.IsNull(TacSimWorksWords.OrderOfLine(other), other);
        }

        // ---- The quote --------------------------------------------------------------------------------------------------

        [Test]
        public void NoQuoteIsOpen_UntilThePlayerAsks()
        {
            Follow();
            Assert.AreEqual(((string)null, 1, (string)null), (_works.Asked, _works.Runs, _works.BookedOrder));
            Assert.IsNull(_works.LastQuote);
            Assert.IsFalse(_server.Asked.Any(ask => ask.Contains("quantity")));
        }

        [Test]
        public void TheRuns_BeginAtWhatTheQuestWants_AndStayAsFarAsARecipeAllows()
        {
            _step = Step("metals", "stickney", 5);
            Follow();
            _works.Ask("fittings");
            Assert.AreEqual(1, _works.Runs);
            _works.Ask("metals");
            Assert.AreEqual(5, _works.Runs);
            _works.Ask("metals", 250);
            Assert.AreEqual(100, _works.Runs, "the most of the recipe");
            _works.Ask("plant_light");
            Assert.AreEqual(6, _works.Runs);
            _works.Ask("dray");
            Assert.AreEqual(1, _works.Runs, "a yard builds one hull to an order");
        }

        [Test]
        public void ATypedAmount_IsAskedForOnce_WhenNoMoreKeysCome()
        {
            _server.Frames["port.industry recipe"] = RecordedPortServer.Sample("port_industry_recipe.json");
            Follow();
            _works.Ask("metals");
            Follow();
            var first = _works.Quote;
            Assert.IsNotNull(first.Data);
            _server.Asked.Clear();
            foreach (int runs in new[] { 1, 12, 120 }) _works.TypeRuns(runs);
            _works.Follow(true, _server.Client.PortFeeds);
            _server.Pass(1_000);
            Assert.AreEqual((100, PortSectionState.Loading), (_works.Runs, _works.Quote.State), "the figures there are of another amount");
            Assert.AreSame(first.Data, _works.LastQuote.Data);
            CollectionAssert.IsEmpty(_server.Asked);
            Time.unscaledTime += TacSimWorksState.TypedWait + 0.01f;
            Follow();
            Assert.AreEqual(1, _server.Asked.Count(ask => ask.Contains(@"""quantity"":100")));
            Assert.AreEqual(1, _server.Asked.Count);
            Assert.IsNotNull(_works.Quote.Data);
        }

        [Test]
        public void TheOrderThatABookingMade_IsTheNewOneOfThePlayer_UntilTheNextQuote()
        {
            Follow();
            _works.Ask("fittings");
            _works.NoteBooking();
            Follow();
            Assert.IsNull(_works.BookedOrder, "order 170 was there before");
            JsonNode New(int id, bool isRequester)
            {
                var made = Order.Clone();
                made["id"] = JsonNode.FromLong(id);
                made["is_requester"] = JsonNode.FromBool(isRequester);
                return made;
            }
            var rows = Frame["orders"]["rows"].AsArray();
            rows.Insert(0, New(172, true));
            rows.Insert(0, New(173, false));
            _works.Went();
            Follow();
            Assert.AreEqual("172", _works.BookedOrder, "173 is that of a colleague");
            _works.Ask("fittings");
            Assert.IsNull(_works.BookedOrder);
        }

        /// <summary>The answer to an act can be older than what the act did, so the works is asked once more.</summary>
        [Test]
        public void AfterAnAct_TheWorksIsAskedTwice()
        {
            Follow();
            _server.Asked.Clear();
            _works.Went();
            Follow();
            int once = _server.Asked.Count;
            Assert.AreEqual(2, once);
            Time.unscaledTime += TacSimWorksState.AgainAfter;
            Follow();
            Assert.AreEqual(2 * once, _server.Asked.Count);
            Time.unscaledTime += 60f;
            Follow();
            Assert.AreEqual(2 * once, _server.Asked.Count);
        }

        // ---- Whom an order is for ---------------------------------------------------------------------------------------

        [Test]
        public void AnOrganization_HasTheAnswerOfTheServer_AndItsOwnFee()
        {
            Frame["facilities"] = RecordedPortServer.Sample("port_industry_organizations.json")["facilities"];
            var rows = Frame["facilities"]["works"]["organizations"]["rows"].AsArray();
            rows.Add(JsonNode.Parse(@"{""organization_id"":31,""organization_name"":""Stickney Yards"",""may_order"":true,""order_blocked_text"":null,""booking_fee_minor"":0}"));
            rows.Add(JsonNode.Parse(@"{""organization_id"":32,""organization_name"":""Larkline"",""may_order"":false,""order_blocked_text"":""Not now."",""booking_fee_minor"":null}"));
            rows.Add(JsonNode.Parse(@"{""organization_id"":33,""organization_name"":""Old one""}"));
            Follow();
            CollectionAssert.AreEqual(new[] { ("30", "Meridiani", null, 84_700L), ("31", "Stickney Yards", null, 0L), ("32", "Larkline", "Not now.", null), ("33", "Old one", TacSimWorksState.DidNotSayWhether, (long?)null) },
                _works.OrganizationsAt("works").Select(house => (house.Id, house.Name, house.Refused, house.HeldMinor)));
            _works.For = "31";
            Assert.AreEqual(("Stickney Yards", (string)null), (_works.HouseAt("works")?.Name, _works.HouseAt("yard")?.Name));
            _works.AskAgain();
            Follow();
            Assert.AreEqual("31", _works.For);
            rows.RemoveAt(1);
            _works.AskAgain();
            Follow();
            Assert.IsNull(_works.For, "a right that is gone takes the pick with it");
        }

        /// <summary>A server from before these lists says nothing of them, and then nobody can be picked.</summary>
        [Test]
        public void WithoutAList_NobodyIsOffered()
        {
            Frame["facilities"]["works"].RemoveKey("organizations");
            Follow();
            Assert.AreEqual(0, _works.OrganizationsAt("works").Count);
        }

        // ---- The hold ---------------------------------------------------------------------------------------------------

        [Test]
        public void TheHold_IsThatOfTheShipHere_WithoutWhatIsSold()
        {
            const string core = "tacsim.part.core.line";
            string items = string.Join(",", Item("metal_ore", 35, 30, 4), Item(core, 2, 0, 1), Item("metals", 3, 3));
            At("stickney", "Stickney Yards", ship: "stickney", items: items);
            Assert.AreEqual((26, 1, 3, 0), (_works.InHold("metal_ore"), _works.InHold(core), _works.InHold("metals"), _works.InHold("carbon_ore")), "a sealed lot, goods that are sold, and a part that nothing can move as goods");
            Assert.AreEqual((65_000L, 103_000L), _works.FreeHold);
            At("stickney", "Stickney Yards", ship: "ceres", items: items);
            Assert.IsNull(_works.InHold("metals"), "the ship is at another port");
            Assert.IsNull(_works.FreeHold);
            At("stickney", "Stickney Yards");
            Assert.IsNull(_works.InHold("metals"));
        }

        // ---- The words --------------------------------------------------------------------------------------------------

        private static string Covers(params (string Good, long Units, int? Held)[] goods) =>
            TacSimWorksWords.HoldCovers(goods.Select(one => new TacSimWorksGood(one.Good, one.Good, one.Units)).ToList(), good => goods.First(one => one.Good == good).Held);

        [Test]
        public void TheHoldLine_CountsRuns_AndElseSaysHowFarItReaches()
        {
            Assert.AreEqual("hold: 3 runs", Covers(("metal_ore", 10, 35)));
            Assert.AreEqual("hold: 1 run", Covers(("structural_alloys", 5, 20), ("carbon_ore", 1, 1)));
            Assert.AreEqual("hold: 3 of 5 t", Covers(("metals", 5, 3)));
            Assert.AreEqual("hold: 0 of 5 t", Covers(("metals", 5, 0)));
            Assert.AreEqual("hold: enough of 1 of 3 kinds", Covers(("metals", 5, 5), ("carbon_ore", 1, 0), ("volatiles", 1, 0)));
            Assert.IsNull(Covers(("metals", 5, null)), "no ship here");
            Assert.IsNull(TacSimWorksWords.HoldCovers(null, _ => 5));
        }

        [Test]
        public void AUnitOfWork_IsAnHourOfTheGame()
        {
            Assert.AreEqual("23 min (9.0 game hours)", TacSimWorksWords.Time(9));
            Assert.AreEqual("12 h 00 min (12.0 game days)", TacSimWorksWords.Time(288));
            Assert.AreEqual("unknown", TacSimWorksWords.Time(null));
        }

        [Test]
        public void TheMoneyHeld_IsNeverUnknownAsNothing()
        {
            Assert.AreEqual("847 cr held now, back when the order is done", TacSimWorksWords.HeldNow(84_700));
            Assert.AreEqual("No booking fee.", TacSimWorksWords.HeldNow(0));
            Assert.AreEqual("unknown", TacSimWorksWords.HeldNow(null));
        }

        /// <summary>The ten words of the server (`Phase::word`) each have a state, and only these have one.</summary>
        [Test]
        public void EachPhaseOfTheServer_HasAState()
        {
            string works = ShippedLane.Rust("tacsim/src/port/works.rs");
            int from = works.IndexOf("Self::Booked(_) => \"booked\"", System.StringComparison.Ordinal);
            var words = Regex.Matches(works.Substring(from, works.IndexOf("/// The phase in words", from, System.StringComparison.Ordinal) - from), @"=> ""(\w+)""").Cast<Match>().Select(found => found.Groups[1].Value).ToList();
            Assert.AreEqual(10, words.Count);
            string Of(string phase, string more = "") => TacSimWorksWords.StateOf(JsonNode.Parse($@"{{""phase"":""{phase}"",""front"":""works"",""closed"":null,""bill"":[]{more}}}"), 0) is var state ? $"{state.Word}|{state.Tone}|{state.Line}" : null;
            CollectionAssert.AreEqual(new[]
            {
                "waits|Plain|", "waits|Plain|", "starts|Live|", "runs|Live|", "done|Live|", "ready|Good|", "canceled|Plain|Ready to collect: the materials that are left.",
                "failed|Bad|Ready to collect: the materials that are left.", "collected|Plain|", "taken|Bad|Its storage was not paid, and the works kept the goods.",
            }, words.Select(word => Of(word)));
            Assert.AreEqual("needs goods|Plain|", Of("booked", @",""bill"":[{""shortfall"":3}]"));
            Assert.AreEqual("canceled|Plain|", Of("canceled", @",""closed"":""canceled"""));
            Assert.AreEqual("unknown|Open|", Of("polishing"), "a word that the client does not know is no broken record");
            Assert.AreEqual($"unknown|Open|{TacSimWorksWords.CannotBeRead}", Of("running", @",""record_unreadable"":true"));
            Assert.AreEqual($"unknown|Open|{TacSimWorksWords.CannotBeRead}", TacSimWorksWords.StateOf(JsonNode.Parse(@"{""phase"":null}"), 0) is var dark ? $"{dark.Word}|{dark.Tone}|{dark.Line}" : null);
        }

        [Test]
        public void ARunningOrder_CountsDown_AndTheStorageOfAReadyOneToo()
        {
            var running = JsonNode.Parse(@"{""phase"":""running"",""progress_units"":2,""total_units"":12}");
            string Left(double passed) => TacSimWorksWords.StateOf(running, passed).Line;
            Assert.AreEqual("about 25 min left (10.0 game hours)", Left(0));
            Assert.AreEqual("about 15 min left (6.0 game hours)", Left(4 * 3_600));
            Assert.AreEqual("finishing", Left(40_000));
            var ready = JsonNode.Parse(@"{""phase"":""delivered"",""front"":""yard"",""booking_minor"":84700,""storage_grace_remaining_ic_secs"":2332800}");
            Assert.AreEqual("storage free for 1 d 3 h (27.0 game days)", TacSimWorksWords.StateOf(ready, 0).Line);
            Assert.AreEqual("Storage costs 847 cr an hour now (one game day). When the account is empty, the yard keeps the goods.", TacSimWorksWords.StateOf(ready, 2_332_800).Line);
            Assert.AreEqual("Storage costs 847 cr every 2 h 00 min now (one game day). When the account is empty, the works keeps the goods.", AtRate(12, () => TacSimWorksWords.StorageCosts("847 cr", "works")));
        }

        private static string AtRate(int rate, System.Func<string> says)
        {
            TacSimIcRate.Read(JsonNode.FromLong(rate));
            try
            {
                return says();
            }
            finally
            {
                TacSimIcRate.Clear();
            }
        }

        [Test]
        public void AHullThatWasMade_HasItsMarkItsNameAndItsNumber()
        {
            string Of(string hull) => TacSimWorksWords.StateOf(JsonNode.Parse($@"{{""phase"":""collected"",""front"":""yard"",""closed"":""collected"",""commission"":{hull}}}"), 0).Line;
            Assert.AreEqual("It made FPC-D-0403: Salt Moth (#44).", Of(@"{""mark"":""FPC-D-0403"",""is_done"":true,""hull_id"":""#44"",""hull_name"":""Salt Moth""}"));
            Assert.AreEqual("The yard is laying up FPC-D-0403.", Of(@"{""mark"":""FPC-D-0403"",""is_done"":false,""hull_id"":null}"));
            Assert.IsNull(Of("null"));
        }

        /// <summary>Which ports have a works, a yard and the heavy one: the first two by the reference, the last by one constant that this holds to the lane.</summary>
        [Test]
        public void TheSections_SayWhereTheyAre()
        {
            var heavy = new List<string>();
            foreach (var entry in JsonNode.Parse(ShippedLane.Rust("tacsim/content/lane/ceres_phobos.json"))["entries"].AsObject())
                if (entry.Value.Str("kind") == "port" && entry.Value["def"].ToJson().Contains("tacsim.yard.heavy")) heavy.Add(entry.Value["def"].Str("venue"));
            CollectionAssert.AreEqual(new[] { TacSimWorksWords.HeavyYardPort }, heavy);
            Assert.AreEqual("The heavy yard is at Stickney Yards.", TacSimWorksWords.WhereIs(TacSimWorksSection.HeavyYard));
            Assert.AreEqual("The yard is at Ceres Freeport and Stickney Yards.", TacSimWorksWords.WhereIs(TacSimWorksSection.LightYard));
            Assert.AreEqual("The works are at Ceres Freeport and Stickney Yards.", TacSimWorksWords.WhereIs(TacSimWorksSection.Parts));
            Assert.IsNull(TacSimWorksWords.WhereIs(TacSimWorksSection.ShipBay));
        }

        /// <summary>The list for a port without the front has the same recipes as the server has where the front is, without any price.</summary>
        [Test]
        public void TheListOfTheReference_HasTheRecipesOfTheServer_AndNoPrice()
        {
            Follow();
            foreach (var section in OfRecipes)
            {
                var list = TacSimWorksWords.OfReference(section);
                CollectionAssert.AreEquivalent(_works.RecipesOf(section).Select(recipe => (recipe.Id, recipe.Name, recipe.WorkUnits)), list.Select(recipe => (recipe.Id, recipe.Name, recipe.WorkUnits)), $"{section}");
                Assert.IsTrue(list.All(recipe => recipe.FeeMinor == null && recipe.Row == null && recipe.Inputs.Count > 0), $"{section}");
            }
            Assert.AreEqual("10 metal ore, run-of-mine", TacSimWorksWords.Goods(TacSimWorksWords.OfReference(TacSimWorksSection.Refining).First(recipe => recipe.Id == "metals").Inputs));
        }
    }
}
