using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The page Departure with the recorded passage to Stickney: 03:29 in the morning, seven hours behind UTC, with 5 t in the tank.</summary>
    internal sealed class DepartureRig : IDisposable
    {
        /// <summary>2026-06-03, 10:29 UTC.</summary>
        internal const long Now = 1_780_482_540L;
        internal readonly TradeCallStage Stage = new TradeCallStage { Tank = 5, Stores = 60 };
        /// <summary>What the server answers, before the question is put into it. The test changes it, and calls <see cref="Answer"/>.</summary>
        internal readonly JsonNode Frame = RecordedPortServer.Sample("port_passage_coast.json");
        /// <summary>For a picked arrival, in place of the passage of <see cref="Frame"/>.</summary>
        internal readonly Dictionary<string, JsonNode> Picked = new Dictionary<string, JsonNode>();
        internal bool IsSilent;

        internal TacSimHudController Hud => Stage.Hud;
        internal TacSimTradeAndShipState Trade => Stage.Trade;
        internal TacSimDepartureView Page => Hud.Departure;
        internal JsonNode Passage => Frame["passage"];
        internal List<string> Sent => Stage.Sent;

        internal DepartureRig(bool isAboard = true)
        {
            TacSimOwnTime.ZoneMinutesForTests = -420;
            TacSimOwnTime.NowForTests = Now;
            Frame["now_utc"] = JsonNode.FromLong(Now);
            // The recorded passage is that of +8h. Without a pick it is the soonest.
            Picked["+8h"] = Passage.Clone();
            TakeRow(Passage, 0);
            TacSimPassages.AnswersForTests = (_, query) =>
            {
                if (IsSilent && query.ContainsKey("to")) return null;
                var answer = Frame.Clone();
                answer["params"] = query;
                string arrive = query.Str("arrive");
                if (!query.ContainsKey("to")) answer["passage"] = JsonNode.Null;
                else if (arrive != null && Picked.TryGetValue(arrive, out var passage)) answer["passage"] = passage.Clone();
                return answer;
            };
            if (isAboard) (Stage.Venue, Stage.Aboard) = (null, "ceres");
            Stage.Feed();
            if (isAboard) Trade.StandAboard("#200", docked: true, settledPad: false, port: "ceres");
            Hud.ReadHulls(HullsFeed.With());
        }

        /// <summary>Puts the figures of a row of the arrivals into a passage.</summary>
        internal static void TakeRow(JsonNode passage, int at)
        {
            var row = passage["arrivals"][at];
            foreach (string figure in new[] { "burn_t", "crew_days", "total_ic_secs", "coast_ic_secs", "tank_short_t", "stores_short_crew_days" }) passage[figure] = row[figure].Clone();
            (passage["tank_needed_t"], passage["stores_needed_crew_days"]) = (JsonNode.FromLong(row.Long("burn_t") + passage.Long("maneuver_t")), row["crew_days"].Clone());
        }

        internal void Ready()
        {
            foreach (var passage in Picked.Values.Append(Passage))
            {
                (passage["can_depart"], passage["depart_blocked_text"], passage["tank_t"], passage["tank_short_t"]) = (JsonNode.FromBool(true), JsonNode.Null, JsonNode.FromLong(80), JsonNode.FromLong(0));
                foreach (var row in passage["arrivals"].AsArray()) row["tank_short_t"] = JsonNode.FromLong(0);
            }
        }

        internal void Open(string venue = "stickney")
        {
            Hud.OpenSailing(TacSimSailingPage.Departure, venue);
            Moment();
        }

        internal static void Moment() => Time.unscaledTime += TacSimKitDesk.HoldSeconds + 0.1f;
        internal void Draw()
        {
            Hud.Sailing.Draw();
            Moment();
        }

        internal IReadOnlyList<string> Rows => Page.Arrivals.Table.Shown;
        internal string Left => Page.Words;
        internal TacSimKitButton Act(string id) => Page.Card.Card.ButtonOf(id);
        internal void Press(string id)
        {
            Moment();
            Assert.IsTrue(Act(id) is { } button && button.Button.interactable, $"{id} is off in\n{Page.Card.Shown}");
            Act(id).Button.onClick.Invoke();
        }

        internal void PickRow(string key)
        {
            Moment();
            Page.Arrivals.Table.OpenOf(key).onClick.Invoke();
        }

        internal Transform Named(string name) => Hud.GetComponentsInChildren<Transform>(true).First(one => one.name == name);

        /// <summary>No words of the client here take the ship for a person, and none says what is best.</summary>
        internal void KeepsTheRules(params string[] ofTheServer)
        {
            string says = ofTheServer.Aggregate(Hud.Sailing.Words, (words, line) => words.Replace(line, string.Empty));
            // The one line of the reference that every client prints whole.
            says = says.Replace("takes her out now, and nobody can call her back", string.Empty);
            var found = Regex.Match(says, @"\b(he|she|her|hers|his|him|best|weapon|spent)\b|\[|<", RegexOptions.IgnoreCase);
            Assert.IsFalse(found.Success, $"\"{found.Value}\" in\n{says}");
        }

        public void Dispose() => Stage.Dispose();
    }

    [TestFixture]
    internal sealed class TacSimDepartureTests
    {
        private static void With(Action<DepartureRig> check, bool isAboard = true)
        {
            using var rig = new DepartureRig(isAboard);
            check(rig);
        }

        // ---- The place ----------------------------------------------------------------------------------------------

        [Test]
        public void OfSeveralPlacesNoneIsPickedForThePlayer() => With(rig =>
        {
            rig.Open(null);
            Assert.IsNull(rig.Trade.PickedTrip);
            Assert.AreEqual(TacSimDepartureView.PickOne, rig.Page.Box.Shown);
            Assert.AreEqual(TacSimDepartureView.PickOneToSee, rig.Page.Card.Shown);
            Assert.AreEqual((false, 0f), (rig.Page.Arrivals.IsShown, rig.Page.Left.High));
            rig.KeepsTheRules();
        });

        [Test]
        public void WhileNobodyHasSaidWhereTheShipCanGo_TheBoxIsOff_AndAListThatWasAskedForOpensThen() => With(rig =>
        {
            var answers = TacSimPassages.AnswersForTests;
            TacSimPassages.AnswersForTests = (_, _) => null;
            rig.Hud.OpenSailing(TacSimSailingPage.Departure, opensPlaces: true);
            Assert.IsFalse(rig.Page.Box.Button.interactable);
            StringAssert.Contains(TacSimChartActs.Asked, rig.Left);
            Assert.IsFalse(rig.Page.Places.IsOpen);
            TacSimPassages.AnswersForTests = answers;
            rig.Draw();
            Assert.IsTrue(rig.Page.Places.IsOpen);
            rig.Frame["destinations"] = JsonNode.NewArray();
            rig.Draw();
            Assert.AreEqual((false, false), (rig.Page.Places.IsOpen, rig.Page.Box.Button.interactable));
            StringAssert.Contains(TacSimDepartureView.NoPlace, rig.Left);
        });

        [Test]
        public void TheListHasEveryPlace_AndItsOrderStaysWhenThePassageComes() => With(rig =>
        {
            rig.IsSilent = true;
            rig.Open();
            rig.Page.OpenPlaces();
            string[] Order() => rig.Page.Places.Shown.Split('\n').Select(line => line.Replace("✓ ", string.Empty).Split('|')[0].Trim()).ToArray();
            var before = Order();
            CollectionAssert.Contains(before, "Landing sites on Ceres · by name");
            Assert.AreEqual((9, "Ports, by name"), (before.Count(line => !line.Contains(", by name") && !line.Contains(" · ")), before[0]), "without a chart nobody knows the flight times");
            StringAssert.Contains("✓ Stickney Yards", rig.Page.Places.Shown);
            rig.IsSilent = false;
            rig.Draw();
            Assert.IsTrue(rig.Page.Places.IsOpen);
            CollectionAssert.AreEqual(before, Order());
            Assert.AreEqual(new Vector2(24f, -40f), rig.Page.Places.Root.anchoredPosition, "4 under the box, as wide as it");
            Assert.AreEqual(440f, rig.Page.Places.Root.sizeDelta.x);

            // Esc closes the list first.
            Assert.IsTrue(rig.Page.Leaves());
            Assert.IsFalse(rig.Page.Leaves());
            rig.Page.OpenPlaces();
            rig.Named($"{TacSimDepartureView.PlacesName}_luna").GetComponent<Button>().onClick.Invoke();
            Assert.AreEqual(("luna", false), (rig.Trade.PickedTrip, rig.Page.Places.IsOpen), "the trip of all windows");
        });

        [Test]
        public void OnePlaceAlone_HasNoList() => With(rig =>
        {
            rig.Frame["destinations"] = JsonNode.Parse(@"[{""venue"":""ceres"",""port_name"":""Ceres Freeport"",""is_site"":false,""about"":{""kind"":""Belt trading port, Ceres"",""about"":""A."",""why"":""B.""},""via_options"":[]}]");
            rig.Open(null);
            StringAssert.StartsWith("To Ceres Freeport Belt trading port, Ceres\n", rig.Left);
            Assert.IsFalse(rig.Page.Box.Root.gameObject.activeSelf);
            Assert.IsNotNull(rig.Act(TacSimDepartureActs.UndockId), "there is nothing to pick, so it is picked");
        });

        // ---- The arrivals -------------------------------------------------------------------------------------------

        /// <summary>The recorded rows, as the table has them (read-boards 9).</summary>
        [Test]
        public void EachArrivalSaysItsHourAndWhatItTakes() => With(rig =>
        {
            rig.Open();
            CollectionAssert.AreEqual(new[]
            {
                "Soonest | 06:45 (13:45 UTC) | 36 t | 4 | 32 t | 13%", "4 h | 07:29 (14:29 UTC) | 21 t | 4 | 17 t | 61%", "6 h | 09:29 (16:29 UTC) | 12 t | 6 | 8 t | 85%",
                "8 h | 11:29 (18:29 UTC) | 9 t | 8 | 5 t | 92%", "10 h | 13:29 (20:29 UTC) | 7 t | 10 | 3 t | 95%", "On the fuel aboard | 19:35 (02:35 UTC) | 4 t | 17 | nothing | 98%",
                $"At an hour | {TacSimArrivalsTable.HourHint}",
            }, rig.Rows);
            Assert.IsNull(rig.Trade.Passages.Arrive, "the server takes the soonest without a pick");
            StringAssert.Contains("\nAbout three hours more saves 24 t of fuel.\n", rig.Left);
            foreach (var (arrive, saves) in new[] { ("+4h", "Two hours more saves 9 t of fuel."), ("+6h", "Two hours more saves 3 t of fuel."), ("+8h", "Two hours more saves 2 t of fuel."), ("+10h", null), ("+966m", null) })
            {
                rig.PickRow(arrive);
                Assert.AreEqual(arrive, rig.Trade.Passages.Arrive);
                Assert.AreEqual(saves != null, rig.Left.Contains(" more saves "), arrive);
                if (saves != null) StringAssert.Contains(saves, rig.Left);
            }
            rig.KeepsTheRules(rig.Passage.Str("depart_blocked_text").Split('\n'));
        });

        [Test]
        public void TheCardGoes_WhenTheNextDrawHasNone() => With(rig =>
        {
            rig.Open(null);
            Assert.IsTrue(rig.Page.Card.IsNote, rig.Page.Words);
            rig.Frame["destinations"] = JsonNode.NewArray();
            rig.Draw();
            Assert.AreEqual((false, string.Empty), (rig.Page.Card.IsNote, rig.Page.Card.Shown));
            StringAssert.Contains(TacSimDepartureView.NoPlace, rig.Page.Words);
        });

        /// <summary>The ring is 14 wide at 8, and the names begin behind it, also where the other columns need more than there is.</summary>
        [Test]
        public void NoNameStandsOnItsRing_AndTheHeadStandsOverItsColumns() => With(rig =>
        {
            foreach (var row in rig.Passage["arrivals"].AsArray()) row["stores_short_crew_days"] = JsonNode.FromLong(16);
            rig.Open();
            RectTransform Part(string name) => rig.Hud.GetComponentsInChildren<RectTransform>(true).First(part => part.name == name);
            var rows = Part("ArrivalsRows");
            foreach (string name in new[] { "Soonest", "8 h", "On the fuel aboard", "At an hour" })
                Assert.AreEqual(34f, rows.GetComponentsInChildren<Text>().First(text => text.text == name).rectTransform.offsetMin.x, name);
            var head = Part("ArrivalsHead");
            Assert.AreEqual(rows.anchoredPosition + new Vector2(0f, TacSimKitTable.HeadHeight), head.anchoredPosition);
            Assert.AreEqual(34f, head.GetComponentsInChildren<Text>().First(text => text.text == "ARRIVAL, BY HOUR").rectTransform.offsetMin.x);
        });

        [Test]
        public void AnotherDayIsSaid_AndProvisionsThatLackHaveALineOfTheirOwn() => With(rig =>
        {
            foreach (var row in rig.Passage["arrivals"].AsArray()) row["stores_short_crew_days"] = JsonNode.FromLong(6);
            TacSimOwnTime.NowForTests = DepartureRig.Now + 16L * 3_600L;
            rig.Open();
            Assert.AreEqual("8 h | 03:29 (10:29 UTC) tomorrow | 9 t | 8 | 5 t | 6 crew-days | 92%", rig.Rows[3]);
            StringAssert.EndsWith("| 6 crew-days | 98%", rig.Rows[5], "provisions alone");
            rig.Passage["arrivals"][0].AsObject().Remove("coast_ic_secs");
            rig.Draw();
            StringAssert.EndsWith("| unknown", rig.Rows[0]);
        });

        /// <summary>A double click lands on the same button, and no false figure stands in between.</summary>
        [Test]
        public void AnotherRoute_KeepsTheRowsAndEmptiesTheirFigures_UntilItsAnswerCame() => With(rig =>
        {
            rig.Open();
            rig.PickRow("+8h");
            var places = rig.Page.Arrivals.Table.Standing.ToList();
            rig.IsSilent = true;
            rig.Named($"{TacSimDepartureView.RouteName}_kirkwood_depot").GetComponent<Button>().onClick.Invoke();
            Assert.AreEqual(("kirkwood_depot", "+8h"), (rig.Trade.PreferredVia, rig.Trade.Passages.Arrive));
            CollectionAssert.AreEqual(new[] { "Soonest", "4 h", "6 h", "8 h", "10 h", "On the fuel aboard", $"At an hour | {TacSimArrivalsTable.HourHint}" }, rig.Rows);
            CollectionAssert.AreEqual(places, rig.Page.Arrivals.Table.Standing);
            // The place of the sentence under the rows is there also without one.
            float at = ((RectTransform)rig.Named(TacSimDepartureView.RouteName)).anchoredPosition.y;
            Assert.AreEqual(-(rig.Page.Arrivals.Table.HeadHigh + places.Last().Top + places.Last().Height + 28f + 14f), at);
            StringAssert.DoesNotContain(" t of ", rig.Left);
            StringAssert.Contains(TacSimChartActs.Asked, rig.Page.Card.Shown);
            Assert.IsFalse(rig.Hud.IsSailingUndockInteractable);
            rig.IsSilent = false;
            rig.Draw();
            StringAssert.EndsWith("| 9 t | 8 | 5 t | 92%", rig.Rows[3]);

            // Another arrival of the same voyage: the figures of the rows are still true.
            rig.IsSilent = true;
            rig.PickRow("+4h");
            StringAssert.EndsWith("| 9 t | 8 | 5 t | 92%", rig.Rows[3]);
            // Another place has nothing of this one.
            rig.Hud.PickTripTo("luna");
            Assert.IsFalse(rig.Page.Arrivals.IsShown);
            StringAssert.Contains("Aitken Highport", rig.Page.Card.Shown);
        });

        // ---- An hour ------------------------------------------------------------------------------------------------

        private static void Hour(DepartureRig rig, string arrive, long icSecs, bool? isMet = true)
        {
            var passage = rig.Passage.Clone();
            passage["asked"] = JsonNode.Parse($@"{{""arrive_ic"":1,""fuel_t"":null,""is_met"":{(isMet == true ? "true" : "false")}}}");
            passage["total_ic_secs"] = JsonNode.FromLong(icSecs);
            rig.Picked[arrive] = passage;
        }

        [Test]
        public void AnHourIsTypedInTheOwnTime_AndNothingUnderItJumps() => With(rig =>
        {
            rig.Ready();
            rig.Open();
            float High() => rig.Page.Arrivals.Table.PlaceOf(TacSimArrivalsTable.HourKey).Value.Height;
            Assert.AreEqual(TacSimKitTable.Tall, High());
            rig.PickRow(TacSimArrivalsTable.HourKey);
            Assert.AreEqual((string.Empty, TacSimKitTable.Tall), (rig.Trade.Passages.Arrive, High()));
            StringAssert.Contains(TacSimArrivalsTable.TypeIt, rig.Left);
            Assert.AreEqual("+ship/undock stickney", rig.Trade.Passages.Command("+ship/undock", "stickney"), "the soonest until then");
            float Wide() => rig.Page.Arrivals.Table.PartOf(TacSimArrivalsTable.HourKey).Root.sizeDelta.x;
            Assert.AreEqual(150f, Wide());

            Hour(rig, "18:30", 691_200 + 1_440);
            rig.Page.Arrivals.Type("11:30");
            Assert.AreEqual(("18:30", TacSimKitTable.Tall, 74f), (rig.Trade.Passages.Arrive, High(), Wide()));
            StringAssert.StartsWith("At an hour | (18:30 UTC) | 36 t | 4 | nothing", rig.Rows[6]);
            Assert.AreEqual("+ship/undock stickney arrive=18:30 go", rig.Trade.Passages.Command("+ship/undock", "stickney"));

            rig.Page.Arrivals.Type("11:3");
            Assert.AreEqual(string.Empty, rig.Trade.Passages.Arrive);
            StringAssert.Contains(TacSimArrivalsTable.NoHour, rig.Left);
            // Another arrival and back: what was typed is there still.
            rig.Page.Arrivals.Type("11:30");
            rig.PickRow("+8h");
            Assert.AreEqual("+8h", rig.Trade.Passages.Arrive);
            rig.PickRow(TacSimArrivalsTable.HourKey);
            Assert.AreEqual("18:30", rig.Trade.Passages.Arrive);
            // Another place begins anew.
            rig.Hud.PickTripTo("luna");
            Assert.AreEqual(string.Empty, rig.Page.Arrivals.Typed);
        });

        [Test]
        public void TheHourOfTomorrowHasItsDayUnderIt() => With(rig =>
        {
            Hour(rig, "09:00", 24L * (22L * 3_600L + 31L * 60L));
            rig.Open();
            rig.PickRow(TacSimArrivalsTable.HourKey);
            rig.Page.Arrivals.Type("02:00");
            StringAssert.StartsWith("At an hour | (09:00 UTC) | tomorrow | ", rig.Rows[6]);
        });

        [Test]
        public void AnHourThatIsTooSoonIsSaidAtItsField_Once() => With(rig =>
        {
            const string Soon = "The Salt Moth cannot be at Stickney Yards by 12:00 UTC today. The soonest is 13:45 UTC today, on 42 t.";
            Hour(rig, "12:00", 0, isMet: false);
            var passage = rig.Picked["12:00"];
            foreach (string figure in new[] { "burn_t", "crew_days", "total_ic_secs", "coast_ic_secs", "tank_needed_t", "tank_short_t", "stores_needed_crew_days", "stores_short_crew_days", "can_depart" }) passage[figure] = JsonNode.Null;
            passage["plan_blocked_text"] = JsonNode.FromString(Soon);
            rig.Open();
            rig.PickRow(TacSimArrivalsTable.HourKey);
            rig.Page.Arrivals.Type("05:00");
            Assert.AreEqual("At an hour | (12:00 UTC)", rig.Rows[6], "no figure of another hour");
            Color Line() => rig.Named($"{TacSimArrivalsTable.HourName}_Box").GetComponent<TacSimChrome>().SkinFor(default, 74f, 32f).Ring;
            Assert.AreEqual(TacSimPalette.Red, Line());
            StringAssert.Contains("The Salt Moth cannot be at Stickney Yards by 05:00 (12:00 UTC) today. The soonest is 06:45 (13:45 UTC) today, on 42 t.", rig.Left);
            StringAssert.DoesNotContain("cannot be at", rig.Page.Card.Shown);
            StringAssert.Contains(TacSimDepartureActs.TypeAnother, rig.Page.Card.Shown);
            Assert.AreEqual((false, false), (rig.Hud.IsSailingUndockInteractable, rig.Page.Bars[0].Root.gameObject.activeSelf));
            StringAssert.EndsWith("| 36 t | 4 | 32 t | 13%", rig.Rows[0], "the others stay");
        });

        // ---- What it takes ------------------------------------------------------------------------------------------

        /// <summary>The server counts more than the flight burns: the weight of the fuel, and later what it sets aside.</summary>
        [Test]
        public void TheNeedIsThatOfTheServer_AndNoSumOfTheClient() => With(rig =>
        {
            (rig.Passage["tank_needed_t"], rig.Passage["tank_short_t"]) = (JsonNode.FromLong(38), JsonNode.FromLong(33));
            (rig.Passage["stores_crew_days"], rig.Passage["stores_needed_crew_days"], rig.Passage["stores_short_crew_days"]) = (JsonNode.FromLong(4), JsonNode.FromLong(10), JsonNode.FromLong(6));
            rig.Open();
            StringAssert.Contains("\nFuel 5 of 38 t · 33 t short\ntakes 37 | kept for maneuvers 1 | aboard 5\nProvisions 4 of 10 crew-days · 6 short\ntakes 10 | aboard 4", rig.Left);
            // Each bar is as long as the larger of the two: 5 of 38, of which the flight takes 37, and 4 of 10.
            float Part(int bar) => rig.Page.Bars[bar].Root.GetComponentsInChildren<Image>(true).First(image => image.name == "Part_0").rectTransform.sizeDelta.x;
            Assert.AreEqual((290f, 298f), (Part(0), Part(1)));
            (rig.Passage["stores_crew_days"], rig.Passage["stores_short_crew_days"]) = (JsonNode.FromLong(20), JsonNode.FromLong(0));
            rig.Draw();
            Assert.AreEqual((290f, 149f), (Part(0), Part(1)));
            rig.Passage["tank_t"] = JsonNode.Null;
            rig.Draw();
            StringAssert.Contains("\nFuel ? of 38 t · 33 t short\ntakes 37 | kept for maneuvers 1\nProvisions ", rig.Left);
        });

        /// <summary>From a pad the ship leaves with the fuel of the trip alone, and no part of a bar names more.</summary>
        [Test]
        public void WhereNoFuelIsSold_NothingIsKeptForManeuvers() => With(rig =>
        {
            rig.Passage["maneuver_t"] = JsonNode.FromLong(0);
            Site(rig, needs: 2);
            rig.Open("ahuna");
            StringAssert.Contains("\nFuel 5 of 2 t\nout 1 t | held back for home 1 t | in the tank 5 t\n", rig.Left);
            (rig.Passage["home_leg"], rig.Passage["tank_needed_t"]) = (JsonNode.Null, JsonNode.FromLong(1));
            rig.Draw();
            StringAssert.Contains("\nFuel 5 of 1 t\ntakes 1 | aboard 5\n", rig.Left);
        });

        [Test]
        public void ThreeFiguresOnBothSidesHaveALineOfTheirOwn() => With(rig =>
        {
            rig.Open();
            float low = rig.Page.Bars[1].Root.anchoredPosition.y;
            (rig.Passage["stores_needed_crew_days"], rig.Passage["stores_short_crew_days"]) = (JsonNode.FromLong(120), JsonNode.FromLong(60));
            rig.Draw();
            Assert.AreEqual(low - 18f, rig.Page.Bars[1].Root.anchoredPosition.y);
            Assert.AreEqual(rig.Page.Bars[0].Root.anchoredPosition.y, rig.Page.Bars[1].Root.anchoredPosition.y);
        });

        [Test]
        public void ADutyIsSaid_BesideTheRouteOrAlone() => With(rig =>
        {
            rig.Passage["duty_estimate_text"] = JsonNode.FromString("120.00cr");
            rig.Open();
            StringAssert.Contains("Duty about 120.00cr", rig.Left);
            rig.Hud.PickTripTo("luna");
            Assert.IsFalse(rig.Hud.IsSailingViaToggleVisible, "no choice of a route");
            StringAssert.Contains("Duty about 120.00cr", rig.Left);
        });

        // ---- A landing site -----------------------------------------------------------------------------------------

        private static void Site(DepartureRig rig, int burn = 1, int home = 1, int needs = 3, string laden = @"{""burn_t"":1,""cargo_t"":86,""crew_days"":1,""throttle_permille"":521}")
        {
            var passage = rig.Passage;
            passage["to"] = JsonNode.Parse(@"{""venue"":""ahuna"",""port"":""ahuna_port"",""port_name"":""Ahuna Flank""}");
            passage["arrivals"] = JsonNode.Parse(@"[{""arrive"":null,""burn_t"":1,""coast_ic_secs"":0,""crew_days"":1,""fits"":false,""stores_short_crew_days"":0,""tank_short_t"":0,""total_ic_secs"":5760}]");
            TakeRowOf(passage, burn, needs);
            passage["home_leg"] = JsonNode.Parse($@"{{""burn_t"":{home},""crew_days"":1,""throttle_permille"":384,""laden"":{laden}}}");
        }

        private static void TakeRowOf(JsonNode passage, int burn, int needs)
        {
            DepartureRig.TakeRow(passage, 0);
            (passage["burn_t"], passage["tank_needed_t"], passage["tank_short_t"]) = (JsonNode.FromLong(burn), JsonNode.FromLong(needs), JsonNode.FromLong(Math.Max(0, needs - 5)));
            (passage["stores_needed_crew_days"], passage["stores_short_crew_days"]) = (JsonNode.FromLong(2), JsonNode.FromLong(0));
        }

        [Test]
        public void ASiteOnTheSameBodyHasOneTime_AndItsFuelHasTheWayHome() => With(rig =>
        {
            Site(rig);
            rig.Open("ahuna");
            StringAssert.Contains($"\nOne flight time: 4 min.\nThere about 03:33 (10:33 UTC). {TacSimDepartureView.OneTime}\n", rig.Left);
            Assert.IsFalse(rig.Page.Arrivals.IsShown);
            StringAssert.Contains("\nFuel 5 of 3 t\nout 1 t | held back for home 1 t | kept for maneuvers 1 t | in the tank 5 t\n60 of 2 crew-days\n· 1 of them held back for the way home\n", rig.Left);
            StringAssert.Contains("Held back is the way home with an empty hold. With 86 t of ore it burns 1 t.\n", rig.Left);
            Site(rig, burn: 2, home: 1, needs: 5, laden: @"{""burn_t"":4,""cargo_t"":86,""crew_days"":1,""throttle_permille"":521}");
            rig.Draw();
            StringAssert.Contains("out 2 t | held back for home 1 t | kept for maneuvers 1 t | also counted 1 t | in the tank 5 t", rig.Left);
            StringAssert.Contains("With 86 t of ore it burns 4 t. That is 3 t more.", rig.Left);
            Site(rig, laden: @"{""burn_t"":null,""cargo_t"":86,""crew_days"":null,""throttle_permille"":null}");
            rig.Draw();
            StringAssert.Contains(TacSimDepartureView.CannotLift, rig.Left);
            Site(rig, laden: "null");
            rig.Draw();
            StringAssert.DoesNotContain("Held back", rig.Left);
            rig.KeepsTheRules(rig.Passage.Str("depart_blocked_text").Split('\n'));
        });

        /// <summary>A pick from the voyage before would ask for an arrival that nobody can choose. It goes when the answer is here, and not while the page draws.</summary>
        [Test]
        public void APickedArrivalGoes_WhereThereIsOneTime() => With(rig =>
        {
            Site(rig);
            rig.Open("ahuna");
            rig.Trade.Passages.Arrive = "+4h";
            rig.Draw();
            Assert.AreEqual("+4h", rig.Trade.Passages.Arrive);
            rig.Hud.Sailing.Follow();
            Assert.IsNull(rig.Trade.Passages.Arrive);
        });

        [Test]
        public void WhereLessThrustFits_ItIsOffered_AndFullThrustAgain() => With(rig =>
        {
            Site(rig);
            rig.Passage["throttle_that_fits"] = JsonNode.Parse(@"{""throttle_permille"":520,""burn_t"":3,""crew_days"":1,""total_ic_secs"":9000}");
            rig.Open("ahuna");
            StringAssert.Contains("At throttle 520 what is aboard is enough: 3 t of fuel and 1 crew-day of provisions.", rig.Left);
            StringAssert.DoesNotContain("At throttle 520", rig.Page.Card.Shown, "once is enough");
            float wide = rig.Page.ThrottleButton.Root.sizeDelta.x;
            rig.Page.ThrottleButton.Button.onClick.Invoke();
            Assert.AreEqual((520, "+ship/undock ahuna throttle=520"), (rig.Trade.Passages.Throttle, rig.Trade.Passages.Command("+ship/undock", "ahuna")));
            DepartureRig.Moment();
            Assert.AreEqual((TacSimDepartureView.FullThrust, wide), (rig.Page.ThrottleButton.Says, rig.Page.ThrottleButton.Root.sizeDelta.x));
            rig.Page.ThrottleButton.Button.onClick.Invoke();
            Assert.AreEqual(1000, rig.Trade.Passages.Throttle);
        });

        /// <summary>A far site that is short of fuel has the most parts of all, and the band of the quest takes 54 of the room.</summary>
        [Test]
        public void TheLeftSideScrolls_WhenItsPartsNeedMore() => With(rig =>
        {
            rig.Open();
            Assert.LessOrEqual(rig.Page.Left.High, rig.Page.Left.Room);
            Site(rig, burn: 68, home: 40, needs: 109);
            rig.Passage["arrivals"] = rig.Picked["+8h"]["arrivals"].Clone();
            foreach (var row in rig.Passage["arrivals"].AsArray()) row["stores_short_crew_days"] = JsonNode.FromLong(6);
            rig.Passage["throttle_that_fits"] = JsonNode.Parse(@"{""throttle_permille"":520,""burn_t"":3,""crew_days"":1,""total_ic_secs"":9000}");
            rig.Hud.PickTripTo("ahuna");
            Assert.Greater(rig.Page.Left.High, rig.Page.Left.Room);
            var content = (RectTransform)rig.Named("DepartureContent");
            content.anchoredPosition = new Vector2(0f, 30f);
            rig.Draw();
            Assert.AreEqual(30f, content.anchoredPosition.y, "it stays where the player reads");
            rig.Hud.PickTripTo("commons");
            Assert.Greater(rig.Page.Left.High, rig.Page.Left.Room);
            Assert.AreEqual(0f, content.anchoredPosition.y, "another place is read from its top");
        });

        // ---- Without a departure ------------------------------------------------------------------------------------

        [Test]
        public void WithoutAShip_ThereIsOnlyTheWayToOne()
        {
            using var stage = new TradeCallStage { HasShip = false };
            TacSimPassages.AnswersForTests = (_, _) => null;
            stage.Feed();
            stage.Hud.OpenSailing(TacSimSailingPage.Departure);
            Assert.AreEqual($"{TacSimTreasury.NoCharter}\n{TacSimDepartureView.OpenDesk}", stage.Hud.Departure.Words);
            DepartureRig.Moment();
            stage.Hud.Departure.Card.NoteAct.Button.onClick.Invoke();
            Assert.AreEqual((false, true), (stage.Hud.IsTradePanelOpen, stage.Hud.CoopPanel.IsOpen));
        }

        /// <summary>The answer of the market is still out: that is no player without a ship.</summary>
        [Test]
        public void BeforeTheFirstAnswer_NobodySaysThatThereIsNoShip()
        {
            using var stage = new TradeCallStage();
            TacSimPassages.AnswersForTests = (_, _) => null;
            stage.Hud.OpenSailing(TacSimSailingPage.Departure);
            Assert.AreEqual(TacSimChartActs.Asked, stage.Hud.Departure.Words);
        }

        [Test]
        public void InFreeFlight_NothingDepartsFromHere() => With(rig =>
        {
            (rig.Stage.State, rig.Stage.ShipPort, rig.Stage.Aboard) = ("free_flight", null, string.Empty);
            rig.Stage.Feed();
            rig.Trade.StandAboard("#200", docked: false, settledPad: false, port: null);
            rig.Open(null);
            Assert.AreEqual($"{TacSimDepartureView.FreeFlight}\n{TacSimDepartureView.NoDeparture}", rig.Page.Words);
        });
    }
}
