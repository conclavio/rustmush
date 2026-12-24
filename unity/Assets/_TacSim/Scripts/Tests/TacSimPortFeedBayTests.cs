using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The bay desk of the Industry tab against the recorded server (doc 53 unit CL.35). What its lines say is in
    /// <see cref="TacSimBayDeskTests"/>. This holds what a press does. The twin of `TacsimBayDesk.test.ts`.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string BayAsk = @"port.industry {""sections"":[""bay""]}";
        private const string UnjamOrder = "+bay/order #77=unjam:turret.cannon";

        private void Bay(params JsonNode[] rows) => _server.Frames["port.industry"]["bay"] = BookFeed.List(rows);

        private void OpenBay(params JsonNode[] rows)
        {
            Bay(rows);
            OpenTrade(TradeTerminalTab.Industry);
            _sent.Clear();
        }

        private void PressBay(string command) => Desk.BayActForTests(command).onClick.Invoke();
        private string BayLabel(string command) => Label(Desk.BayActForTests(command));
        private static JsonNode Unjam(int credits = 15) => TacSimBayRows.Job("unjam:turret.cannon", credits);
        private static JsonNode Rearm => TacSimBayRows.Job("rearm:turret.cannon", 30);

        [Test]
        public void TheIndustryTab_AsksForTheBayOnce_AndSendsNoBayCommand()
        {
            Bay(TacSimBayRows.Row());
            OpenClient();
            Follow();
            _coord.Hud.OpenTradeAndSailingModal("EXCHANGE", openSailingTab: false);
            _sent.Clear();
            _server.Asked.Clear();
            _coord.Hud.SwitchTradeTerminalTab(TradeTerminalTab.Industry);
            Follow();
            Assert.AreEqual(1, _server.Asked.Count(asked => asked == BayAsk));
            CollectionAssert.IsEmpty(_sent.Where(command => command.StartsWith("+bay")));
            StringAssert.Contains("[SHIP BAY & ORDNANCE] Phoenix (#77)", Desk.BayDeskTextForTests);
        }

        // B-529: `damage_summary` told of the inner structure alone.
        [Test]
        public void AShipWithWholeStructure_NoArmorAndAJammedMount_ShowsAsDamaged()
        {
            OpenBay(TacSimBayRows.Row(@"""sections"":[{""section"":""hull"",""condition"":""intact"",""points"":40,""points_max"":100}],
                ""components"":[{""component"":""turret.cannon"",""section"":""hull"",""condition"":""jammed"",""rounds"":null,""rounds_max"":null,""part"":null,""can_strip"":true}]", Unjam()));
            StringAssert.Contains("Condition: operational, needs repair.", Desk.BayDeskTextForTests);
            StringAssert.Contains("hull: intact, 40/100 points", Desk.BayDeskTextForTests);
            StringAssert.Contains("turret.cannon on hull: jammed", Desk.BayDeskTextForTests);
        }

        [Test]
        public void OneOfTwoJobsOnOneMount_IsOrderedOnTheSecondPress_WhichNamesItsPrice_AndOnce()
        {
            OpenBay(TacSimBayRows.Row(string.Empty, Unjam(), Rearm));
            PressBay(UnjamOrder);
            CollectionAssert.IsEmpty(_sent);
            Assert.AreEqual("CONFIRM", BayLabel(UnjamOrder));
            StringAssert.Contains("Confirm: Order unjam turret.cannon for 15.00cr, in 0h30 IC time", Desk.BayDeskTextForTests);
            PressBay(UnjamOrder);
            CollectionAssert.AreEqual(new[] { UnjamOrder }, _sent);
            // Nothing more goes out until the bay was read again, whatever is pressed.
            const string rearm = "+bay/order #77=rearm:turret.cannon";
            Assert.AreEqual(("SENT", "SENT", false), (BayLabel(UnjamOrder), BayLabel(rearm), Desk.BayActForTests(rearm).interactable));
            for (int press = 0; press < 3; press++) PressBay(rearm);
            Assert.AreEqual(1, _sent.Count);
            _server.Asked.Clear();
            Follow();
            CollectionAssert.AreEqual(new[] { BayAsk }, _server.Asked);
            Assert.AreEqual(("ORDER", true), (BayLabel(UnjamOrder), Desk.BayActForTests(UnjamOrder).interactable));
        }

        [Test]
        public void APriceThatHasChangedUnderTheFirstPress_AsksAnew()
        {
            OpenBay(TacSimBayRows.Row(string.Empty, Unjam()));
            PressBay(UnjamOrder);
            Bay(TacSimBayRows.Row(string.Empty, Unjam(900)));
            _server.Change("port.industry/bay");
            Follow();
            Assert.AreEqual("ORDER", BayLabel(UnjamOrder));
            PressBay(UnjamOrder);
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Confirm: Order unjam turret.cannon for 900.00cr", Desk.BayDeskTextForTests);
        }

        [Test]
        public void ThePickedJobs_GoIntoOneOrder()
        {
            OpenBay(TacSimBayRows.Row(string.Empty, Unjam(), Rearm, TacSimBayRows.Job("armor:hull", 120)));
            Desk.BayPickForTests("unjam:turret.cannon").onClick.Invoke();
            Desk.BayPickForTests("armor:hull").onClick.Invoke();
            const string both = "+bay/order #77=unjam:turret.cannon,armor:hull";
            PressBay(both);
            StringAssert.Contains("Confirm: Order unjam turret.cannon, armor hull for 135cr, in 1h00 IC time", Desk.BayDeskTextForTests);
            PressBay(both);
            CollectionAssert.AreEqual(new[] { both }, _sent);
            Follow();
            StringAssert.DoesNotContain("Picked:", Desk.BayDeskTextForTests);
        }

        [Test]
        public void WhatTheWorkshopPaysForAHull_IsShownBeforeThePress_AndABerthTakesOnePress()
        {
            OpenBay(TacSimBayRows.Row(@"""scrap"":{""can_scrap"":true,""scrap_blocked_text"":null,""credit_minor"":1234500,""credit_text"":""12345.00cr""},""can_berth"":true,""berth_blocked_text"":null"));
            StringAssert.Contains("Her hull: the workshop pays 12345.00cr", Desk.BayDeskTextForTests);
            PressBay("+bay/scrap #77");
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Confirm: Break her up for good, and get 12345.00cr", Desk.BayDeskTextForTests);
            PressBay("+bay/berth #77");
            CollectionAssert.AreEqual(new[] { "+bay/berth #77" }, _sent);
        }

        [Test]
        public void AShutGate_IsOffWithTheWordsOfTheCommand()
        {
            const string why = "The work draws 10 ammo_he_105 from the carrier's hold, which carries 4.";
            OpenBay(TacSimBayRows.Row(string.Empty, TacSimBayRows.Job("rearm:turret.cannon", 30, $@"""can_order"":false,""order_blocked_text"":""{why}""")));
            Assert.IsFalse(Desk.BayActForTests("+bay/order #77=rearm:turret.cannon").interactable);
            StringAssert.Contains(why, Desk.BayDeskTextForTests);
            Assert.IsNull(Desk.BayPickForTests("rearm:turret.cannon"));
        }

        [Test]
        public void AnotherHull_IsAskedForByHerNumber_AndACutListSaysSo()
        {
            var other = TacSimBayRows.Row(@"""hull_id"":""#12"",""hull_name"":""Dunnage"",""mark"":""RIG-02""", Unjam());
            Bay(TacSimBayRows.Row(), other);
            var cut = _server.Frames["port.industry"]["bay"];
            cut["total"] = JsonNode.FromLong(5);
            cut["truncated"] = JsonNode.FromBool(true);
            var hers = _server.Frames["port.industry"].Clone();
            hers["bay"] = BookFeed.List(other);
            _server.Frames["port.industry hull_id"] = hers;
            OpenTrade(TradeTerminalTab.Industry);
            _sent.Clear();
            StringAssert.Contains("3 more not shown.", Desk.BayDeskTextForTests);
            foreach (string named in new[] { "#12", "12", "rig-02", "Dunnage" })
            {
                Desk.ShowBay();
                Follow();
                _server.Asked.Clear();
                Desk.ShowBay(named);
                Follow();
                CollectionAssert.Contains(_server.Asked, @"port.industry {""hull_id"":""#12"",""sections"":[""bay""]}", named);
                StringAssert.Contains("[SHIP BAY & ORDNANCE] Dunnage (#12)", Desk.BayDeskTextForTests, named);
                Assert.IsNotNull(Desk.BayActForTests("+bay/order #12=unjam:turret.cannon"), named);
            }
            Desk.ShowBay("Nobody");
            Follow();
            StringAssert.Contains("No hull here has that name. Write her number, as #77.", Desk.BayDeskTextForTests);
            CollectionAssert.IsEmpty(_sent);
        }

        /// <summary>The cards beside the desk are of the hull that the desk is on, never of the first of the list in her place.</summary>
        [Test]
        public void ANameThatIsNotHere_OrdersNothingForAnotherHull()
        {
            OpenBay(TacSimBayRows.Row(string.Empty, Unjam()));
            Desk.SetProfitAdvisorOpen(true);
            Assert.IsNotNull(Desk.LatestRepairBudget.Order, Desk.LatestRepairBudget.Note);
            StringAssert.Contains("jobs of Phoenix (#77) go", Desk.LatestRepairBudget.Note);
            Desk.ShowBay("Nobody");
            Follow();
            Assert.AreEqual("Work Unknown", Desk.LatestRepairBudget.Label);
            Assert.IsNull(Desk.LatestRepairBudget.Order);
            Assert.AreEqual("Bale Unknown", Desk.LatestFieldRepairBale.StatusLabel);
        }

        [Test]
        public void InspectOnTheCardOfANewHull_ShowsHerBay()
        {
            OpenBay(TacSimBayRows.Row(), TacSimBayRows.Row(@"""hull_id"":""#12"",""hull_name"":""Dunnage"",""mark"":""PROS-09"""));
            Desk.IngestTabEchoLines(TradeTerminalTab.Industry, new[] { "Order 11: the yard commissions her as PROS-09; she is handed over when the work is done." });
            _server.Asked.Clear();
            _coord.Hud.GetComponentsInChildren<Button>(true).First(button => Label(button) == "INSPECT").onClick.Invoke();
            Follow();
            CollectionAssert.Contains(_server.Asked, @"port.industry {""hull_id"":""#12"",""sections"":[""bay""]}");
            CollectionAssert.IsEmpty(_sent);
        }

        /// <summary>What the bay can do depends on what is in the hold, and no hint tells the bay of that.</summary>
        [Test]
        public void TheBay_IsAskedForAgainWithTheBoard()
        {
            OpenBay(TacSimBayRows.Row(string.Empty, Unjam()));
            _server.Asked.Clear();
            _coord.Hud.GetComponentsInChildren<Button>(true).First(button => Label(button) == "REFRESH BOARD").onClick.Invoke();
            Follow();
            CollectionAssert.Contains(_server.Asked, BayAsk);
        }

        [Test]
        public void ALostAnswer_IsNoEmptyBay()
        {
            _server.Refusal = TooFast;
            OpenBay();
            StringAssert.Contains(TooFast, Desk.BayDeskTextForTests);
            StringAssert.DoesNotContain("No ship and no rig", Desk.BayDeskTextForTests);
            _server.Refusal = null;
            Desk.ShowBay();
            Follow();
            StringAssert.Contains("No ship and no rig of yours is here.", Desk.BayDeskTextForTests);
            _server.Frames["port.industry"]["bay"].RemoveKey("rows");
            Desk.ShowBay();
            Follow();
            StringAssert.Contains("What is in this list is unknown.", Desk.BayDeskTextForTests);
        }
    }
}
