using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;
using static TacSim.Tests.TacSimChartDataTests;

namespace TacSim.Tests
{
    /// <summary>What is picked on the solar chart, and when that ends. The frame is the recorded one, which is of Ceres Freeport.</summary>
    [TestFixture]
    internal sealed class TacSimChartPickTests
    {
        private TacSimChartPick _pick;

        [SetUp]
        public void SetUp()
        {
            _pick = new TacSimChartPick();
            _pick.Frame(Recorded());
        }

        private static string Said(TacSimChartPick pick) => $"{pick.Kind} {pick.Port ?? pick.Belt ?? pick.Body}".Trim() + (pick.IsOfThePlayer ? string.Empty : " by itself");

        /// <summary>The chart of another port, with these flights.</summary>
        internal static TacSimSolarChartFrame From(string port, params string[] to)
        {
            var frame = Recorded();
            frame.Vantage.Port = TacSimReference.PortName(port);
            frame.Vantage.Body = TacSimReference.BodyOfPort(port);
            foreach (var body in frame.Bodies) body.Here = body.Id == frame.Vantage.Body;
            frame.Routes.Clear();
            foreach (string venue in to) frame.Routes.Add(new SolarChartRoute { To = TacSimReference.PortName(venue), Venue = venue, Body = TacSimReference.BodyOfPort(venue) });
            return frame;
        }

        [Test]
        public void TheChartPicksNothingByItself()
        {
            Assert.AreEqual("Here by itself", Said(_pick));
            Assert.IsNull(_pick.RingBody);
            Assert.IsNull(_pick.Place);
        }

        [TestCase("phobos", "Place stickney", "mars")]
        [TestCase("mars", "Place stickney", "mars")]
        [TestCase("earth", "Place luna", "earth")]
        [TestCase("saturn", "Place titan", "saturn")]
        [TestCase("vesta", "Place rheasilvia", "vesta")]
        [TestCase("juno", "Body juno", "juno")]
        [TestCase("Juno", "Body juno", "juno")]
        [TestCase("ceres", "Here", null)]
        [TestCase("titan", "Place titan", "saturn")]
        [TestCase("nowhere", "Here by itself", null)]
        public void ABodyIsItsOnePlace_OrTheOnlyOneWithAFlight_OrItself(string body, string says, string ring)
        {
            _pick.PickBody(body);
            Assert.AreEqual((says, ring), (Said(_pick), _pick.RingBody));
        }

        [Test]
        public void ABodyWithSeveralFlightsIsTheBody()
        {
            _pick.Frame(From("luna", "deimos", "stickney"));
            _pick.PickBody("mars");
            Assert.AreEqual("Body mars", Said(_pick));
            // Two places and no flight there.
            _pick.Frame(From("luna", "titan"));
            _pick.PickBody("mars");
            Assert.AreEqual("Body mars", Said(_pick));
        }

        [Test]
        public void AWordThatIsAPlaceIsThePlace_UnlessTheBodyItselfIsMeant()
        {
            _pick.Frame(From("stickney", "ceres", "isidis"));
            _pick.PickBody("ceres");
            Assert.AreEqual("Place ceres", Said(_pick));
            _pick.PickBody("ceres", whole: true);
            Assert.AreEqual("Body ceres", Said(_pick));
            _pick.PickBody("phobos", whole: true);
            Assert.AreEqual("Here", Said(_pick), "the ship lies there");
        }

        [TestCase("Stickney Yards", "Place stickney")]
        [TestCase("stickney", "Place stickney")]
        [TestCase("AHUNA", "Place ahuna")]
        [TestCase("Ceres Freeport", "Here")]
        [TestCase("juno", "Body juno")]
        [TestCase("mars", "Place stickney")]
        [TestCase("isidis", "Place isidis")]
        public void APortIsPickedByItsWordOrItsName(string name, string says)
        {
            _pick.PickPort(name);
            Assert.AreEqual(says, Said(_pick));
        }

        [Test]
        public void APortWithoutAFlightIsAPlaceToo()
        {
            _pick.PickPort("isidis");
            Assert.AreEqual(("isidis", "mars", "mars"), (_pick.Port, _pick.Body, _pick.RingBody));
            Assert.IsNull(_pick.Place.Route);
            Assert.AreEqual("Isidis Concession", _pick.Place.Name);
        }

        [Test]
        public void ABeltHasTheRingOfTheBodyNearIt()
        {
            _pick.PickBelt("Saturn_B_Ring_Edge");
            Assert.AreEqual(("Belt saturn_b_ring_edge", "saturn"), (Said(_pick), _pick.RingBody));
            _pick.PickBelt("");
            Assert.AreEqual("Here by itself", Said(_pick));
        }

        [Test]
        public void OnAPadTheHomePortIsPicked_AndItsActsWork()
        {
            Assert.IsTrue(_pick.Frame(From("ahuna", "ceres")));
            Assert.AreEqual("Place ceres", Said(_pick));
            // The player looks at "here", and a new frame does not take that away.
            _pick.PickHere();
            Assert.IsFalse(_pick.Frame(From("ahuna", "ceres")));
            Assert.AreEqual("Here", Said(_pick));
            // What they pick elsewhere stays too.
            _pick.PickBody("juno");
            _pick.Frame(From("ahuna", "ceres"));
            Assert.AreEqual("Body juno", Said(_pick));
        }

        [Test]
        public void AVoyageEndsThePick_AndAFrameDoesNot()
        {
            _pick.PickPort("rheasilvia");
            Assert.IsFalse(_pick.Frame(From("stickney", "ceres")), "a player who boards can get the chart of another port");
            Assert.AreEqual("Place rheasilvia", Said(_pick));
            _pick.VoyageChanged(isUnderWay: true);
            Assert.AreEqual("Here by itself", Said(_pick));
            _pick.PickPort("rheasilvia");
            _pick.Frame(From("rheasilvia", "ceres"));
            Assert.AreEqual("Place ceres", Said(_pick), "the site that was picked is where the chart is of now, and the home port is picked there");
        }

        [Test]
        public void ALandingEndsThePick_AndPicksTheHomePort()
        {
            _pick.Frame(From("ahuna", "ceres"));
            _pick.VoyageChanged(isUnderWay: true);
            Assert.AreEqual("Here by itself", Said(_pick), "she has left the pad");
            _pick.VoyageChanged(isUnderWay: false);
            Assert.AreEqual("Place ceres", Said(_pick));
        }

        [Test]
        public void APortThatWasAskedForWaitsForItsChart()
        {
            var pick = new TacSimChartPick();
            pick.PickPort("Stickney Yards");
            Assert.AreEqual("Here by itself", Said(pick));
            Assert.IsTrue(pick.Frame(Recorded()));
            Assert.AreEqual("Place stickney", Said(pick));
            // The frame at hand is from before a trip: the next one decides once more, and only that one.
            pick.Frame(From("stickney", "ceres"));
            Assert.AreEqual("Here by itself", Said(pick));
            pick.PickPort("stickney", waits: true);
            pick.Frame(Recorded());
            Assert.AreEqual("Place stickney", Said(pick));
            pick.PickPort("luna", waits: true);
            pick.PickBody("juno");
            pick.Frame(Recorded());
            Assert.AreEqual("Body juno", Said(pick), "another pick ends the wait");
            // What the player presses in the chart is of that chart, and waits for none.
            pick.Frame(From("stickney", "ceres"));
            pick.PickPort("stickney", waits: true);
            pick.PickPort("ceres");
            pick.VoyageChanged(isUnderWay: true);
            pick.Frame(From("stickney", "ceres"));
            Assert.AreEqual("Here by itself", Said(pick));
            // The trip ends also what was asked for from outside.
            pick.PickPort("ceres", waits: true);
            pick.VoyageChanged(isUnderWay: false);
            pick.Frame(From("stickney", "ceres"));
            Assert.AreEqual("Here by itself", Said(pick));
        }

        [Test]
        public void AnotherCharacterHasNoPick()
        {
            _pick.PickPort("stickney");
            _pick.Forget();
            _pick.Frame(Recorded());
            Assert.AreEqual("Here by itself", Said(_pick));
        }
    }
}
