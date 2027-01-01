using System;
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
    /// <summary>The goods that an order can name, as the form of an order lists them.</summary>
    [TestFixture]
    internal sealed class TacSimOrderGoodsTests
    {
        private GameObject _root;
        private TacSimHudController _hud;
        private TacSimTradeAndShipState _trade;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("OrderGoods");
            _hud = _root.AddComponent<TacSimHudController>();
            _hud.BuildHud();
            _trade = new TacSimTradeAndShipState();
            _hud.BindTradeState(_trade);
        }

        [TearDown]
        public void TearDown() => UnityEngine.Object.DestroyImmediate(_root);

        private static string Class(string hull, string port = "ceres_port", string hold = EmptyHold) => Ship(port, hold).Replace(@"""class"":""Dray""", $@"""class"":""{hull}""");
        private List<TacSimKitPickGroup> Of(bool isBuy, string port) => TacSimOrderGoods.Of(_hud, isBuy, port);
        private TacSimKitPick Row(bool isBuy, string port, string good) => Of(isBuy, port).SelectMany(group => group.Rows).Single(row => row.Id == good);

        [Test]
        public void AllGoodsOfTheReferenceThatAnOrderTakesStandInTheirGroupsByName()
        {
            _trade.ApplyPortTradeFeed(Frame(Class("Dray")));
            var groups = Of(true, "ceres");
            CollectionAssert.AreEqual(new[] { "Ice and fuel 2", "Metals and ore 7", "Yard goods 2", "Ship's stores 1", "Arms and parts 9", "Minerals and finds 22" }, groups.Select(group => $"{group.Head} {group.Rows.Count}"));
            var rows = groups.SelectMany(group => group.Rows).ToList();
            Assert.AreEqual((43, 43), (rows.Count, rows.Select(row => row.Id).Distinct().Count()));
            CollectionAssert.AreEquivalent(TacSimReference.At("goods").AsObject().Keys.Where(TacSimEconomyParsers.IsStandingOrderEligibleGood), rows.Select(row => row.Id), "as the server sorts them out");
            foreach (var group in groups) CollectionAssert.AreEqual(group.Rows.Select(row => row.Words).OrderBy(name => name, StringComparer.OrdinalIgnoreCase), group.Rows.Select(row => row.Words));
            // No code of a good is on the screen: each has the name that the reference gives it.
            Assert.IsFalse(rows.Any(row => row.Words.Contains("_")));
            CollectionAssert.AreEqual(rows.Select(row => TacSimReference.Text("goods", row.Id, "label")), rows.Select(row => row.Words));
            Assert.IsFalse(rows.Any(row => row.Words.ToLowerInvariant().Contains("weapon")) || groups.Any(group => group.Head.ToLowerInvariant().Contains("weapon")));
        }

        [TestCase("Dray", 16)]
        [TestCase("Dray-P", 42)]
        [TestCase("", 43)]
        public void AGoodThatTheHullHasNoPlaceForIsOffWithItsReason(string hull, int on)
        {
            _trade.ApplyPortTradeFeed(Frame(Class(hull)));
            var rows = Of(true, "ceres").SelectMany(group => group.Rows).ToList();
            Assert.AreEqual(on, rows.Count(row => row.WhyOff == null));
            Assert.AreEqual(hull.Length == 0 ? null : TacSimSpreads.NoPlace, rows.Single(row => row.Id == "relay_blank").WhyOff);
            Assert.AreEqual(hull == "Dray" ? TacSimSpreads.NoOre : null, rows.Single(row => row.Id == "strategic_ore").WhyOff);
        }

        [Test]
        public void ThePriceIsThatOfThePortWhereTheOrderRuns()
        {
            var frame = Frame(Ship());
            frame["listings"] = JsonNode.Parse(@"[{""id"":65,""side"":""ask"",""good"":""metals"",""available_qty"":40,""unit_price_minor"":21000,""funded"":true},{""id"":66,""side"":""ask"",""good"":""metals"",""available_qty"":40,""unit_price_minor"":20500,""funded"":true},
                {""id"":67,""side"":""bid"",""good"":""structural_alloys"",""available_qty"":40,""unit_price_minor"":51000,""funded"":true}]");
            _trade.ApplyPortTradeFeed(frame);
            // The player stands here, so the board counts, and it has been read to its end.
            Assert.AreEqual("205 cr a tonne", Row(true, "ceres", "metals").Figure);
            Assert.AreEqual("not sold here", Row(true, "ceres", "volatiles").Word);
            Assert.AreEqual(("510 cr a tonne", "not bought here"), (Row(false, "ceres", "structural_alloys").Figure, Row(false, "ceres", "metals").Word));
            // Elsewhere the free bulletin has it.
            Assert.AreEqual(("450 cr a tonne", "not sold there"), (Row(true, "stickney", "structural_alloys").Figure, Row(true, "stickney", "metals").Word));
            Assert.AreEqual("280 cr a tonne", Row(false, "stickney", "metals").Figure);
            // Nobody can name the port.
            Assert.IsTrue(Of(true, null).SelectMany(group => group.Rows).All(row => row.Figure == null && row.Word == null));
        }

        [Test]
        public void ABoardThatWasNotReadToItsEndRefusesNothing_AndWithoutABulletinNobodyKnows()
        {
            var frame = Frame(Ship());
            frame["next_after"] = JsonNode.FromLong(70);
            _trade.ApplyPortTradeFeed(frame);
            Assert.AreEqual("100 cr a tonne", Row(true, "ceres", "volatiles").Figure);
            frame = Frame(Ship());
            frame.AsObject().Remove("market_bulletins");
            _trade = new TacSimTradeAndShipState();
            _hud.BindTradeState(_trade);
            _trade.ApplyPortTradeFeed(frame);
            Assert.AreEqual(TacSimOrderGoods.NoPrice, Row(true, "stickney", "metals").Word);
        }

        [Test]
        public void ForASaleTheGoodsAboardStandFirst_EachOnce()
        {
            string hold = EmptyHold.Replace(@"""cargo_kg"":0", @"""cargo_kg"":30000").Replace(@"""items"":[]", @"""items"":[{""good"":""metals"",""label"":""metal concentrate"",""unit"":""t"",""qty"":20,""movable_qty"":20},{""good"":""volatiles"",""label"":""water ice"",""unit"":""t"",""qty"":10,""movable_qty"":10}]");
            _trade.ApplyPortTradeFeed(Frame(Ship(hold: hold)));
            var groups = Of(false, "ceres");
            Assert.AreEqual(TacSimOrderGoods.Aboard, groups[0].Head);
            CollectionAssert.AreEqual(new[] { "metal concentrate 20 t aboard", "water ice 10 t aboard" }, groups[0].Rows.Select(row => $"{row.Words} {row.Aside}"));
            Assert.AreEqual(43, groups.SelectMany(group => group.Rows).Select(row => row.Id).Distinct().Count());
            Assert.AreEqual(43, groups.Sum(group => group.Rows.Count));
            Assert.AreEqual("Ice and fuel", Of(true, "ceres")[0].Head, "a buy has no such group");
            Assert.AreEqual("20 t aboard", Row(true, "ceres", "metals").Aside);
        }
    }
}
