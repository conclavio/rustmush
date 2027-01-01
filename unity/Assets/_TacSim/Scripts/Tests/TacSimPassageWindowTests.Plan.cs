using System.Linq;
using NUnit.Framework;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The departures that the form makes, against a recorded server.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        [Test]
        public void ADepartureOfTheFormTakesItsArrivalWithIt()
        {
            _server.Frames["port.fleet"]["hulls"] = HullsFeed.With().Data;
            TacSimOwnTime.NowForTests = 0L;
            OpenTrade(TacSimSailingPage.Plan);
            Follow();
            var hud = _coord.Hud;
            hud.Show(TacSimOrderForm.Depart);
            foreach (var (arrives, hour, sends) in new[] { ("+8h", "", "+ship/order depart ceres arrive=+8h"), (TacSimDepartFields.AtHour, "07:10", "+ship/order depart ceres arrive=07:10") })
            {
                hud.PickInForm(form => (form.Departure.To, form.Departure.Arrives) = ("ceres", arrives));
                if (hour.Length > 0) hud.TypeInto("arriveHour", hour);
                Assert.AreEqual((sends, (string)null), hud.InForm());
                hud.PressPlan("plan:add");
                CollectionAssert.IsEmpty(_sent, "it stands under To file");
                Assert.AreEqual(sends, PassageFeed.Added(hud).Single());
                Assert.AreEqual("Pick a place.", hud.InForm().Why, "the next departure begins with empty fields");
                hud.PlanDraft.Close();
            }
        }

        [Test]
        public void ALaterDepartureCanGoBackToThePortWhereTheShipLies()
        {
            OpenTrade(TacSimSailingPage.Plan);
            Trade.PickTrip("isidis");
            Follow();
            var hud = _coord.Hud;
            string Places()
            {
                Time.unscaledTime += 1f;
                hud.PlanPage.Form.Part<TacSimKitBox>("to").Button.onClick.Invoke();
                string shown = hud.PlanPage.Form.Places.Shown;
                hud.PlanPage.Leaves();
                Time.unscaledTime += 1f;
                return shown;
            }
            // Without a departure on the plan the form has only the places that the port clears the ship for, and picks none of them.
            hud.ReadHulls(HullsFeed.With());
            hud.Show(TacSimOrderForm.Depart);
            Assert.AreEqual("Pick a place.", hud.InForm().Why);
            StringAssert.Contains("Isidis", Places());
            StringAssert.DoesNotContain("Stickney", Places());
            hud.ReadHulls(HullsFeed.With(HullsFeed.Plan("running", 0, HullsFeed.Step(1, "", HullsFeed.Depart("ceres"), "stickney"))));
            hud.Sailing.Draw();
            StringAssert.Contains("Stickney", Places());
            hud.PickInForm(form => form.Departure.To = "stickney");
            Assert.AreEqual("+ship/order depart stickney", hud.InForm().Line);
            StringAssert.Contains(TacSimPlanFigures.LaterDeparture, hud.PlanPage.Words);
        }
    }
}
