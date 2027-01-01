using System;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The form at the right of the orders: it picks nothing, says what is missing, and writes the line of each order exactly.</summary>
    internal sealed class TacSimPlanFormTests
    {
        private const long Now = 1_800_000_000L;

        private static void With(Action<TradeCallStage> check, string may = "true")
        {
            using var stage = new TradeCallStage();
            Time.unscaledTime = 100f;
            TacSimOwnTime.NowForTests = Now;
            // The sample server knows spans of whole hours.
            var answers = TacSimPassages.AnswersForTests;
            TacSimPassages.AnswersForTests = (trade, query) =>
            {
                if (!(query.Str("arrive") is { } span) || !span.EndsWith("m")) return answers(trade, query);
                var whole = query.Clone();
                whole["arrive"] = JsonNode.FromString($"+{int.Parse(span.Trim('+', 'm')) / 60}h");
                return answers(trade, whole);
            };
            try
            {
                stage.Feed();
                Read(stage, null, may);
                stage.Hud.OpenSailing(TacSimSailingPage.Plan);
                Time.unscaledTime += 1f;
                check(stage);
            }
            finally { Time.unscaledTime = 0f; }
        }

        private static void Read(TradeCallStage stage, JsonNode plan, string may = "true")
        {
            var view = HullsFeed.With(plan);
            view.Data["rows"].AsArray()[0]["may_trade_hold"] = JsonNode.Parse(may);
            stage.Hud.ReadHulls(view);
            stage.Hud.RefreshTradeTerminal();
        }

        private static JsonNode Behind(params string[] what) => HullsFeed.Plan("running", 0, what.Select((one, at) => HullsFeed.Step(at + 1, "", one, "ceres")).ToArray());

        private static void Depart(TradeCallStage stage, Action<TacSimDepartFields> set)
        {
            stage.Hud.Show(TacSimOrderForm.Depart);
            stage.Hud.PickInForm(form => set(form.Departure));
        }

        private static DateTime OwnDay(int day) => TacSimOwnTime.DateOf(TacSimOwnTime.Now).AddDays(day);

        // ---- A purchase and a sale -----------------------------------------------------------------------------------

        [Test]
        public void ItOpensEmpty_AndSaysOneThingAfterTheOther() => With(stage =>
        {
            var hud = stage.Hud;
            void Wants(string why)
            {
                Assert.AreEqual(why, hud.InForm().Why);
                Assert.AreEqual(why == null, hud.IsOn("plan:add"));
                if (why != null) StringAssert.Contains(why, hud.PlanPage.Words);
            }
            Assert.AreEqual(TacSimOrderForm.Buy, hud.PlanPage.Form.Kind);
            Wants("Pick a good.");
            hud.PickInForm(form => form.PickGood("metals"));
            Wants("Type an amount.");
            foreach (string wrong in new[] { "0", "010", "ten", "100001", "1.5", "-4" })
            {
                hud.TypeInto("amount", wrong);
                Wants("An amount is a whole number from 1 to 100,000.");
            }
            hud.TypeInto("amount", "100000");
            Wants(null);
            hud.TypeInto("limit", "2.5");
            Wants("A price limit is a whole number of credits, or nothing.");
            hud.TypeInto("limit", "1000001");
            Wants("A price limit is at most 1,000,000 credits.");
            hud.TypeInto("limit", "1000000");
            Wants(null);
            Read(stage, HullsFeed.Plan("running", 0, Enumerable.Range(1, 16).Select(id => HullsFeed.Step(id, "stop", HullsFeed.Stop)).ToArray()));
            Wants("The sailing plan has room for 0 more, and this needs 1.");
        });

        [Test]
        public void WhoMayNotTradeFromTheHoldCanStillWaitAndDepart() => With(stage =>
        {
            stage.Hud.Trade(isBuy: true, "metals", "5");
            Assert.AreEqual("You may fly this ship, but not trade from its hold.", stage.Hud.InForm().Why);
            stage.Hud.Show(TacSimOrderForm.Rigs);
            Assert.IsNull(stage.Hud.InForm().Why);
        }, may: "false");

        [Test]
        public void EachPurchaseAndEachSaleWritesItsLine() => With(stage =>
        {
            var hud = stage.Hud;
            void Short(string id) => hud.PlanPage.Root.GetComponentsInChildren<UnityEngine.UI.Button>().Single(button => button.name == $"Plan_short_{id}").onClick.Invoke();
            hud.Trade(isBuy: true, "metals", "20", "210");
            Assert.AreEqual("+ship/order buy metals 20 short=partial max=210", hud.InForm().Line);
            Short("hold");
            Assert.AreEqual("+ship/order buy metals 20 short=hold max=210", hud.InForm().Line);
            Assert.IsFalse(hud.IsOn("plan:fill"), "the server fills up the tank and the locker alone");
            hud.PickInForm(form => form.PickGood("provisions"));
            hud.PressPlan("plan:fill");
            Assert.AreEqual("+ship/order buy provisions fill short=hold max=210", hud.InForm().Line);
            hud.PickInForm(form => form.PickGood("metals"));
            Assert.AreEqual("Type an amount.", hud.InForm().Why, "no other good can be filled up");

            hud.Show(TacSimOrderForm.Sell);
            hud.PickInForm(form => form.PickGood("volatiles"));
            hud.TypeInto("limit", "150");
            Short("skip");
            Assert.AreEqual("+ship/order sell volatiles all short=skip min=150", hud.InForm().Line);
            hud.TypeInto("amount", "12");
            Assert.AreEqual("+ship/order sell volatiles 12 short=skip min=150", hud.InForm().Line, "what is typed is an amount");
            hud.PlanPage.Root.GetComponentsInChildren<UnityEngine.UI.Button>().Single(button => button.name == "Plan_all_all").onClick.Invoke();
            Assert.AreEqual("+ship/order sell volatiles all short=skip min=150", hud.InForm().Line);
        });

        [Test]
        public void ADoubleClickAddsOnce_AndTheFormIsEmptyAfterIt() => With(stage =>
        {
            var hud = stage.Hud;
            foreach (var kind in new[] { TacSimOrderForm.Buy, TacSimOrderForm.Rigs })
            {
                if (kind == TacSimOrderForm.Buy) hud.Trade(isBuy: true, "metals", "20", "210");
                else hud.Show(kind);
                hud.PressPlan("plan:add");
                hud.Act("plan:add").Button.onClick.Invoke();
                Assert.AreEqual(1, hud.PlanDraft.Orders.Count, kind.ToString());
                hud.PlanDraft.Close();
            }
            hud.Show(TacSimOrderForm.Buy);
            Assert.AreEqual(("Pick a good.", string.Empty, string.Empty), (hud.InForm().Why, hud.PlanPage.Form.Trade.Amount, hud.PlanPage.Form.Trade.Limit));
            CollectionAssert.IsEmpty(stage.Sent);
        });

        [Test]
        public void TheFiguresAreOfThisGoodAndThisAmount() => With(stage =>
        {
            stage.Cargo = 76;
            stage.Items = TradeCallStage.Lot("volatiles", "water ice", 12);
            stage.Listings = $"{TradeCallStage.Ask(1, "metals", 200)},{TradeCallStage.Bid(2, "volatiles", 90, 8, party: "house")},{TradeCallStage.Ask(3, "propellant", 40)}";
            stage.Credits = 100_000;
            stage.Feed();
            var hud = stage.Hud;
            string Says() => hud.PlanWords();
            hud.Trade(isBuy: true, "metals", "5");
            StringAssert.Contains("Hold +5 t / 2.0 m³ (max 10 t) · about 1,000 cr", Says());
            hud.TypeInto("amount", "12");
            StringAssert.Contains("Over hold (12 t / 4.8 m³; max 10 t) · about 2,400 cr (short 1,400 cr)", Says());
            Assert.AreEqual("Cut to 5 t", hud.Act("plan:cut").Says, "what the money is good for");
            hud.Trade(isBuy: true, "propellant", "fill");
            StringAssert.Contains("Tank +40 t (max 40 t) · about 1,600 cr (short 600 cr)", Says());
            hud.Trade(isBuy: true, "metals", "5", "150");
            StringAssert.Contains("The board asks 200 cr a tonne, which is over the limit", Says());
            hud.Show(TacSimOrderForm.Sell);
            hud.PickInForm(form => form.PickGood("volatiles"));
            StringAssert.Contains("8 t for about 720 cr.", Says());
            StringAssert.Contains("pays 90 cr a tonne for up to 8 t.", Says());
            hud.PickInForm(form => form.PickGood("metals"));
            StringAssert.Contains("None of it is aboard now. Nobody here buys it now.", Says());
        });

        // ---- The rigs ------------------------------------------------------------------------------------------------

        [Test]
        public void TheWaitForTheRigsSaysItsHoursInBothTimes() => With(stage =>
        {
            var hud = stage.Hud;
            hud.Show(TacSimOrderForm.Rigs);
            foreach (var (words, hours) in new[] { ("30 min", 12), ("1 h", 24), ("2 h", 48), ("3 h", 72), ("12 h", 288) })
            {
                var button = hud.PlanPage.Root.GetComponentsInChildren<UnityEngine.UI.Button>().Single(one => one.name == $"Plan_hours_{hours}");
                Assert.AreEqual(words, button.GetComponentInChildren<UnityEngine.UI.Text>().text);
                button.onClick.Invoke();
                Assert.AreEqual($"+ship/order await tv all until={hours}h", hud.InForm().Line);
                Assert.AreEqual(hours / 24.0, words.EndsWith("min") ? 0.5 : double.Parse(words.Split(' ')[0]), "24 hours of the game are one of the player");
            }
        });

        // ---- A departure ---------------------------------------------------------------------------------------------

        [Test]
        public void ADepartureWritesEveryPart() => With(stage =>
        {
            var hud = stage.Hud;
            hud.Show(TacSimOrderForm.Depart);
            Assert.AreEqual("Pick a place.", hud.InForm().Why, "nothing is picked for the player");
            Depart(stage, it => it.To = "stickney");
            Assert.AreEqual("+ship/order depart stickney", hud.InForm().Line);
            Depart(stage, it => (it.Leaves, it.Arrives, it.Fuel, it.Via, it.IsMoreOpen) = ("+1h", "+8h", "30", "kirkwood_depot", true));
            Assert.AreEqual("+ship/order depart stickney at=+1h via=kirkwood_depot arrive=+8h fuel=30", hud.InForm().Line);
            hud.TypeInto("fuel", "thirty");
            Assert.AreEqual("Fuel is a whole number of tonnes, or nothing.", hud.InForm().Why);
            hud.TypeInto("fuel", string.Empty);
            Depart(stage, it => (it.Leaves, it.LeaveHour, it.Late) = (TacSimDepartFields.Daily, "19:30", "+4h"));
            Assert.AreEqual("+ship/order depart stickney at=daily 19:30 until=+4h via=kirkwood_depot arrive=+8h", hud.InForm().Line);
            Depart(stage, it => it.Leaves = string.Empty);
            Assert.AreEqual("+ship/order depart stickney via=kirkwood_depot arrive=+8h", hud.InForm().Line, "only one with an hour can be late");
        });

        /// <summary>It is 08:00 UTC on a Friday, 15 January 2027.</summary>
        [TestCase("09:10", 0, "at=09:10", null)]
        [TestCase("07:10", 0, null, "That hour has passed.")]
        [TestCase("08:01", 0, null, "That hour has passed.")]
        [TestCase("07:10", 1, "at=+1390m", null)]
        [TestCase("08:00", 7, "at=+10080m", null)]
        [TestCase("08:01", 7, null, "A week ahead at most.")]
        [TestCase("25:00", 1, null, "An hour reads like 07:10.")]
        [TestCase("", 1, null, "An hour reads like 07:10.")]
        public void AnHourIsOfTheDayThatIsPicked(string hour, int day, string at, string why) => With(stage =>
        {
            Depart(stage, it => (it.To, it.Leaves, it.Date) = ("stickney", TacSimDepartFields.AtHour, OwnDay(day)));
            stage.Hud.TypeInto("leaveHour", hour);
            Assert.AreEqual((at == null ? null : $"+ship/order depart stickney {at}", why), stage.Hud.InForm());
        });

        [Test]
        public void AnHourAfterTheClockHasChangedIsThatOfItsOwnDay() => With(stage =>
        {
            // From Sunday 2027-01-17 on, this zone is an hour ahead.
            var rule = TimeZoneInfo.AdjustmentRule.CreateAdjustmentRule(new DateTime(2027, 1, 1), new DateTime(2027, 12, 31), TimeSpan.FromHours(1),
                TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 1, 17), TimeZoneInfo.TransitionTime.CreateFixedDateRule(new DateTime(1, 1, 1, 2, 0, 0), 12, 1));
            (TacSimOwnTime.ZoneMinutesForTests, TacSimOwnTime.ZoneForTests) = (null, TimeZoneInfo.CreateCustomTimeZone("sample", TimeSpan.Zero, "sample", "sample", "sample", new[] { rule }));
            Depart(stage, it => (it.To, it.Leaves, it.Date, it.LeaveHour, it.Arrives) = ("stickney", TacSimDepartFields.AtHour, OwnDay(1), "12:00", TacSimDepartFields.AtHour));
            stage.Hud.TypeInto("arriveHour", "04:00");
            var order = stage.Hud.PlanPage.Form.Made().Order;
            Assert.AreEqual((Now + 28L * 3_600L, Now + 43L * 3_600L), (order.LeavesUtc, order.ArrivesUtc), "04:00 comes an hour sooner on that day");
        });

        [Test]
        public void AnHourOfArrivalIsOfferedOnlyWhereItsDayIsCertain() => With(stage =>
        {
            var hud = stage.Hud;
            string Choices()
            {
                Time.unscaledTime += 1f;
                hud.PlanPage.Form.Part<TacSimKitBox>("arrives").Button.onClick.Invoke();
                string shown = hud.PlanPage.Form.Menu.Shown;
                hud.PlanPage.Leaves();
                return shown;
            }
            Depart(stage, it => it.To = "stickney");
            Assert.AreEqual("✓ Soonest\n4 h after leaving\n6 h after leaving\n8 h after leaving\n10 h after leaving\nAt an hour", Choices());
            Depart(stage, it => it.Leaves = TacSimDepartFields.Daily);
            StringAssert.DoesNotContain("At an hour", Choices());
            Read(stage, Behind(HullsFeed.Depart("luna")));
            Depart(stage, it => it.Leaves = string.Empty);
            StringAssert.DoesNotContain("At an hour", Choices(), "nobody knows when a later one leaves");
            Depart(stage, it => it.Leaves = TacSimDepartFields.AtHour);
            StringAssert.Contains("At an hour", Choices());
            Depart(stage, it => it.Arrives = TacSimDepartFields.AtHour);
            Depart(stage, it => it.Leaves = string.Empty);
            Assert.AreEqual(string.Empty, hud.PlanPage.Form.Departure.Arrives, "what does not go with the rest is taken back");
        });

        [Test]
        public void TheDaysAreThoseOfTheOwnCalendar() => With(stage =>
        {
            Depart(stage, it => it.Leaves = TacSimDepartFields.AtHour);
            Time.unscaledTime += 1f;
            stage.Hud.PlanPage.Form.Part<TacSimKitBox>("day").Button.onClick.Invoke();
            Assert.AreEqual("✓ today\ntomorrow\nSun 17 Jan\nMon 18 Jan\nTue 19 Jan\nWed 20 Jan\nThu 21 Jan\nFri 22 Jan", stage.Hud.PlanPage.Form.Menu.Shown);
            stage.Hud.PlanPage.Root.GetComponentsInChildren<UnityEngine.UI.Button>().Single(button => button.name == "PlanMenu_day3").onClick.Invoke();
            Assert.AreEqual((3, false, "Mon 18"), (stage.Hud.PlanPage.Form.Departure.DayAt(Now), stage.Hud.PlanPage.Form.Menu.IsOpen, stage.Hud.PlanPage.Form.Part<TacSimKitBox>("day").Shown.Substring(0, 6)));
        });

        [Test]
        public void TheRareFieldsSayHowManyTheyAre_AndTheFormScrollsWithAllOfThem() => With(stage =>
        {
            var hud = stage.Hud;
            Depart(stage, it => it.To = "luna");
            StringAssert.Contains("1 rare field", hud.PlanPage.Words);
            Depart(stage, it => (it.To, it.Leaves, it.LeaveHour, it.Arrives, it.ArriveHour, it.IsMoreOpen) = ("stickney", TacSimDepartFields.AtHour, "09:10", TacSimDepartFields.AtHour, "15:10", true));
            StringAssert.Contains("3 rare fields", hud.PlanPage.Words);
            StringAssert.Contains("If the ship leaves too late for 15:10, it sails as soon as it can and may burn all the fuel that it can spare. A limit prevents that.", hud.PlanWords());
            StringAssert.Contains("No limit", hud.PlanPage.Words);
            hud.TypeInto("fuel", "30");
            StringAssert.DoesNotContain("A limit prevents that.", hud.PlanWords());
            hud.PlanPage.Draw(new Vector2(1066f, 563f));
            var (_, high, room) = hud.PlanPage.Form.Scrolled;
            Assert.Greater(high, room);
            Assert.Greater(room, 250f);
            Depart(stage, it => (it.Leaves, it.Arrives) = (TacSimDepartFields.Daily, string.Empty));
            StringAssert.Contains("Not late", hud.PlanPage.Words);
        });

        [Test]
        public void FiguresAreThereOnlyForTheNextDeparture_AndAnHourThatCannotBeKeptIsSaid() => With(stage =>
        {
            var hud = stage.Hud;
            PassageFeed.Need("stickney", 20, 10, 864_000);
            Depart(stage, it => it.To = "stickney");
            StringAssert.Contains("At the load now: 10 h 00 min (10.0 game days). Takes 20 of 40 t of fuel and 10 of 60 crew-days of provisions.", hud.PlanWords());
            Read(stage, Behind(HullsFeed.Depart("luna") + $@", ""when"": ""at"", ""not_before_utc"": {Now + 9_000L}"));
            Depart(stage, it => (it.To, it.Leaves, it.LeaveHour) = ("stickney", TacSimDepartFields.AtHour, "09:10"));
            StringAssert.Contains("Order 1 leaves only at 10:30 UTC today, so the ship cannot be at Aitken Highport by then.", hud.PlanWords());
            Assert.IsTrue(hud.IsOn("plan:add"), "the server decides");
            hud.TypeInto("leaveHour", "11:00");
            StringAssert.Contains(TacSimPlanFigures.LaterDeparture, hud.PlanWords());
        });

        [Test]
        public void APickedPlaceStaysWhileNobodySaysWhereTheShipCanGo() => With(stage =>
        {
            Depart(stage, it => it.To = "stickney");
            TacSimPassages.AnswersForTests = null;
            stage.Hud.Sailing.Draw();
            Assert.AreEqual(("+ship/order depart stickney", "Stickney Yards"), (stage.Hud.InForm().Line, stage.Hud.PlanPage.Form.Part<TacSimKitBox>("to").Shown.Split('|')[0].Trim()));
        });

        [Test]
        public void BehindADepartureEveryPlaceCanBeNamed() => With(stage =>
        {
            var hud = stage.Hud;
            PassageFeed.ClearsOnlyFor("stickney");
            int Places()
            {
                hud.Show(TacSimOrderForm.Depart);
                hud.Sailing.Draw();
                Time.unscaledTime += 1f;
                hud.PlanPage.Form.Part<TacSimKitBox>("to").Button.onClick.Invoke();
                int count = hud.PlanPage.Form.Places.Shown.Split('\n').Count(line => !line.StartsWith("Ports,") && !line.StartsWith("Landing sites"));
                hud.PlanPage.Leaves();
                return count;
            }
            Assert.AreEqual(1, Places());
            hud.PlanDraft.Add("Out", new[] { "+ship/order depart stickney" });
            Assert.AreEqual(TacSimReference.PortIds.Count, Places());
        });

        /// <summary>The server counts the arrival of its question from now, and the ship leaves only in four hours.</summary>
        [Test]
        public void ADepartureAfterASpanIsAskedForWithTheTimeThatItsFlightHas() => With(stage =>
        {
            var asked = new System.Collections.Generic.List<string>();
            var answers = TacSimPassages.AnswersForTests;
            TacSimPassages.AnswersForTests = (trade, query) =>
            {
                if (query.ContainsKey("arrive")) asked.Add(query.Str("arrive"));
                var spans = query.Clone();
                if (query.Str("arrive")?.Contains(":") == true) spans["arrive"] = JsonNode.FromString("+10h");
                return answers(trade, spans);
            };
            PassageFeed.Need("stickney", 20, 10, 864_000);
            Depart(stage, it => (it.To, it.Leaves, it.Arrives) = ("stickney", "+4h", TacSimDepartFields.AtHour));
            stage.Hud.TypeInto("arriveHour", "18:00");
            Assert.AreEqual("+ship/order depart stickney at=+4h arrive=18:00", stage.Hud.InForm().Line);
            CollectionAssert.AreEqual(new[] { "+360m" }, asked.Distinct(), "from 12:00 to 18:00, and not from 08:00");
            Depart(stage, it => it.Leaves = string.Empty);
            Assert.AreEqual("18:00", asked.Last(), "one that leaves now");
        });

        [Test]
        public void TheDayThatIsPickedStaysThatDayAfterMidnight() => With(stage =>
        {
            TacSimOwnTime.NowForTests = Now + 16L * 3_600L - 60L;
            Depart(stage, it => (it.To, it.Leaves, it.Date, it.LeaveHour) = ("stickney", TacSimDepartFields.AtHour, OwnDay(2), "07:10"));
            // Without an engine the letters are wider, and the end of a date is cut.
            string Day() => stage.Hud.PlanPage.Form.Part<TacSimKitBox>("day").Shown.Substring(0, 5);
            long? leaves = stage.Hud.PlanPage.Form.Made().Order.LeavesUtc;
            Assert.AreEqual(("Sun 1", Now + 47L * 3_600L + 600L), (Day(), leaves));
            TacSimOwnTime.NowForTests += 120L;
            stage.Hud.Sailing.Draw();
            Assert.AreEqual(("tomor", leaves), (Day(), stage.Hud.PlanPage.Form.Made().Order.LeavesUtc));
            TacSimOwnTime.NowForTests = Now + 16L * 3_600L - 60L;
            Depart(stage, it => it.Date = null);
            Assert.AreEqual("today", Day());
            TacSimOwnTime.NowForTests += 120L;
            stage.Hud.Sailing.Draw();
            Assert.AreEqual(("Fri 1", "That hour has passed."), (Day(), stage.Hud.InForm().Why));
        });

        // ---- What stands where ---------------------------------------------------------------------------------------

        private static void Picture(string id, Action<ScreenStage> check)
        {
            var picture = ScreenPictures.All.Single(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            check(stage);
        }

        /// <summary>The player opens a list and makes the window larger, and smaller again.</summary>
        [TestCase("sailing-form-buy")]
        [TestCase("sailing-form-places")]
        [TestCase("sailing-way-back")]
        public void AnOpenListGoesWithItsBoxWhenTheWindowGetsAnotherSize(string id) => Picture(id, stage =>
        {
            var page = stage.Hud.PlanPage;
            var list = id == "sailing-way-back" ? page.WayBack.Root : id == "sailing-form-buy" ? page.Form.Goods.Root : page.Form.Places.Root;
            foreach (var size in new[] { new Vector2(1726f, 617f), new Vector2(1066f, 400f), new Vector2(1066f, 617f) })
            {
                page.Draw(size);
                Assert.IsTrue(list.gameObject.activeSelf);
                float x = list.anchoredPosition.x, top = -list.anchoredPosition.y, end = x + list.sizeDelta.x;
                Assert.AreEqual(id == "sailing-way-back" ? size.x - 330f - 24f - TacSimKitTable.Side : size.x - 330f - 12f, end, $"{id} at {size}");
                Assert.That(top, Is.InRange(0f, size.y - list.sizeDelta.y), $"{id} at {size}");
            }
        });

        [Test]
        public void TheMenuOfABoxGoesWithItToo() => With(stage =>
        {
            Depart(stage, it => it.To = "stickney");
            Time.unscaledTime += 1f;
            stage.Hud.PlanPage.Form.Part<TacSimKitBox>("leaves").Button.onClick.Invoke();
            var at = stage.Hud.PlanPage.Form.Menu.Root.anchoredPosition;
            var size = stage.Hud.Sailing.Size;
            stage.Hud.PlanPage.Draw(size + new Vector2(660f, 0f));
            Assert.AreEqual(at + new Vector2(660f, 0f), stage.Hud.PlanPage.Form.Menu.Root.anchoredPosition);
        });

        [Test]
        public void AFigureAndItsUnitStandOnOneLine()
        {
            var root = new GameObject("words");
            try
            {
                var text = TacSimBarParts.Word(root.transform, null, string.Empty, 13, FontStyle.Normal, TextAnchor.UpperLeft, Color.white);
                const string Says = "Over hold (120 t / 48.0 m³; max 100 t) · about 24,000 cr (short 1,400 cr)";
                bool Breaks(string words) => Enumerable.Range(100, 400).Any(wide => TacSimKitWords.Broken(text, words, wide).Any(line => line.StartsWith("cr") || line.StartsWith("t ") || line.StartsWith("t)") || line.StartsWith("m³")));
                Assert.IsTrue(Breaks(Says));
                Assert.IsFalse(Breaks(TacSimKitWords.WithUnits(Says)));
                Assert.AreEqual("It takes 2 trips, 3 crates", TacSimKitWords.WithUnits("It takes 2 trips, 3 crates"));
            }
            finally { UnityEngine.Object.DestroyImmediate(root); }
        }

        [Test]
        public void TheLineWithTheSumHasItsUnitOnTheSameLine() => Picture("sailing-form-buy", stage =>
            Assert.IsTrue(stage.Hud.PlanPage.Form.Add.Root.parent.GetComponentsInChildren<UnityEngine.UI.Text>().Any(text => text.text.Contains("about 24,000\u00a0cr"))));

        [Test]
        public void TheScrollBarStandsApartFromTheFields() => With(stage =>
        {
            Depart(stage, it => it.To = "stickney");
            var track = stage.Hud.PlanPage.Root.GetComponentsInChildren<RectTransform>(true).First(one => one.name == "ScrollTrack" && one.parent.name == "PlanFields");
            Assert.GreaterOrEqual(((RectTransform)track.parent).sizeDelta.x + track.offsetMin.x, 330f + 4f);
        });
    }
}
