using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using static TacSim.Tests.TacSimSpreadsTests;

namespace TacSim.Tests
{
    /// <summary>What sells for more at home than it costs at the port where the plan ends, with the orders that bring it.</summary>
    [TestFixture]
    internal sealed class TacSimWayBackTests
    {
        private GameObject _root;
        private TacSimHudController _hud;
        private TacSimTradeAndShipState _trade;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("WayBack");
            _hud = _root.AddComponent<TacSimHudController>();
            _hud.BuildHud();
            _trade = new TacSimTradeAndShipState();
            _hud.BindTradeState(_trade);
            Lies(Frame(Ship()));
            _hud.ReadHulls(HullsFeed.With());
        }

        [TearDown]
        public void TearDown() => UnityEngine.Object.DestroyImmediate(_root);

        private void Lies(JsonNode frame)
        {
            _trade.ApplyPortTradeFeed(frame);
            _trade.ObserveSkyChart(ChartOfCeres());
        }

        private List<TacSimWayBackRow> Rows => TacSimWayBack.Of(_hud);

        [Test]
        public void WithoutAPickAndWithoutADepartureThereIsNoWayBack()
        {
            CollectionAssert.IsEmpty(Rows);
            Assert.IsNull(TacSimWayBack.HeadOf(_hud));
        }

        [Test]
        public void FromThePickedPlaceEachGoodThatGainsStandsByName_WithTheWayOutBeforeIt()
        {
            _trade.PickTrip("stickney");
            _trade.Passages.Arrive = "+8h";
            Assert.AreEqual("From Stickney Yards to Ceres Freeport, by name", TacSimWayBack.HeadOf(_hud));
            CollectionAssert.AreEqual(new[] { "structural alloy stock: 450 cr there, 520 cr at home, +70 cr a tonne", "yard fittings, crated: 520 cr there, 600 cr at home, +80 cr a tonne" }, Rows.Select(row => $"{row.Name}: {row.Prices}, {row.Gain}"),
                "the one that gains less stands first, by its name");
            // 25,000 cr buy 55 t at 450 cr.
            CollectionAssert.AreEqual(new[] { "+ship/order depart stickney arrive=+8h", "+ship/order buy structural_alloys 55 max=473 short=hold", "+ship/order depart ceres", "+ship/order sell structural_alloys 55 min=468 short=partial" }, Rows[0].Orders);
            Assert.AreEqual("structural alloy stock → Ceres Freeport", Rows[0].Label);
            Assert.IsTrue(_hud.AddToPlan(Rows[0].Label, Rows[0].Orders));
            Assert.AreEqual(4, _hud.PlanDraft.Orders.Count);
            // The plan ends at home now, and the pick is still there: one more way out and back.
            Assert.AreEqual("+ship/order depart stickney arrive=+8h", Rows[0].Orders[0]);
        }

        [Test]
        public void BehindADepartureItStartsWhereThatEnds_WhateverIsPicked()
        {
            _trade.PickTrip("luna");
            _hud.ReadHulls(HullsFeed.With(HullsFeed.Plan("running", 0, HullsFeed.Step(1, "", HullsFeed.Depart("stickney"), "ceres"))));
            Assert.AreEqual(3, Rows[0].Orders.Count, "to buy, to sail home and to sell");
            StringAssert.StartsWith("+ship/order buy structural_alloys ", Rows[0].Orders[0]);
            _hud.PlanDraft.Add("on", new[] { "+ship/order depart luna" });
            CollectionAssert.IsEmpty(Rows, "the reference has no route home from there");
            PassageFeed.Lists(("luna", "ceres"));
            Assert.AreEqual("From Aitken Highport to Ceres Freeport, by name", TacSimWayBack.HeadOf(_hud));
            CollectionAssert.AreEqual(new[] { "structural_alloys" }, Rows.Select(row => row.Good), "one good alone gains there");
        }

        [Test]
        public void TheLoadIsForWhatIsFreeThen_AndForTheMoneyThatIsLeftThen()
        {
            int Load(string good) => int.Parse(Rows.Single(row => row.Good == good).Orders.First(order => order.Contains(" buy ")).Split(' ')[3]);
            // The plan carries 100 t of metals out. They are sold there, so the hold is free again, and the money is there: 25,000 cr less 100 at 210 cr, and 100 at 252 cr.
            _hud.PlanDraft.Add("run", new[] { "+ship/order buy metals 100 max=210", "+ship/order depart stickney", "+ship/order sell metals 100 min=252" });
            Assert.AreEqual((25_000 - 21_000 + 25_200) / 450, Load("structural_alloys"));
            // What is not sold keeps its room, and its price is gone.
            _hud.PlanDraft.Remove(2);
            CollectionAssert.IsEmpty(Rows, "the hold is full then");
            _hud.PlanDraft.Close();
            _hud.PlanDraft.Add("run", new[] { "+ship/order buy metals 60 max=210", "+ship/order depart stickney" });
            Assert.AreEqual((25_000 - 12_600) / 450, Load("structural_alloys"));
        }

        /// <summary>47 t at 40 cr, of which 1 t stays aboard, and 4 crew-days at 10 cr are bought before the way out: 1,920 cr of the 24,400 cr. Without that tonne the rest would buy 50 t.</summary>
        [Test]
        public void TheWayOutKeepsTheMoneyForItsFuel_WithTheTonneThatStaysAboard()
        {
            string low = EmptyHold.Replace(@"""tank_kg"":60000", @"""tank_kg"":10000").Replace(@"""stores_days"":40", @"""stores_days"":2");
            Lies(Frame(Ship(hold: low), credits: 2_440_000));
            Assert.AreEqual(192_000L, TacSimSpreads.LacksFor(_trade, "ceres", "stickney"));
            _trade.PickTrip("stickney");
            StringAssert.StartsWith("+ship/order buy structural_alloys 49 ", Rows[0].Orders[1]);
        }

        [Test]
        public void GoodsAboardThatThePlanSellsMakeRoom()
        {
            string hold = EmptyHold.Replace(@"""cargo_kg"":0", @"""cargo_kg"":100000").Replace(@"""items"":[]", @"""items"":[{""good"":""metals"",""label"":""metal concentrate"",""unit"":""t"",""qty"":100,""movable_qty"":100}]");
            Lies(Frame(Ship(hold: hold)));
            _trade.PickTrip("stickney");
            CollectionAssert.IsEmpty(Rows);
            _hud.PlanDraft.Add("out", new[] { "+ship/order depart stickney", "+ship/order sell metals all" });
            // 100 t at 280 cr come to the 25,000 cr.
            Assert.IsTrue(Rows.Count == 2 && Rows[0].Orders[0].StartsWith("+ship/order buy structural_alloys 100 "), string.Join("|", Rows.SelectMany(row => row.Orders)));
        }

        [Test]
        public void NothingGainsNoBulletinNoMoneyKnownAndUnderWay_NoRows()
        {
            _trade.PickTrip("stickney");
            Lies(Frame(Ship(), change: JsonNode.Parse(@"{""structural_alloys"":{""ceres"":{}},""industrial_parts"":{""ceres"":{}}}")));
            CollectionAssert.IsEmpty(Rows);
            Lies(Frame(Ship()));
            Assert.AreEqual(2, Rows.Count);
            Lies(Frame(Ship(hold: "{}")));
            CollectionAssert.IsEmpty(Rows);
            Lies(Frame(Ship(null), venue: null));
            CollectionAssert.IsEmpty(Rows);
        }
    }
}
