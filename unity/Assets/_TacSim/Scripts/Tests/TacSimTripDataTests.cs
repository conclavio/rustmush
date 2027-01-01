using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>What the tab Sailing plan reads of a trip beside the words that all clients share: the parts of a passage, of a flight, and of its legs.</summary>
    public sealed class TacSimTripDataTests
    {
        private static TacSimPassage Passage(string file, string set = "{}", bool old = false, int failed = 0, string trouble = null)
        {
            var frame = RecordedPortServer.Sample($"{file}.json");
            foreach (var change in JsonNode.Parse(set).AsObject()) frame["passage"][change.Key] = change.Value;
            return TacSimPassage.Read(new PortSectionView(PortSectionState.Data, frame, frame, old, trouble, failed));
        }

        [Test]
        public void EachRecordedArrival_SaysForHowMuchOfTheWayTheDriveIsOff()
        {
            var it = Passage("port_passage_coast");
            CollectionAssert.AreEqual(new int?[] { 13, 61, 85, 92, 95, 97 }, it.Arrivals.Select(row => row.DriveOff));
            Assert.IsNotNull(it.CoastIcSecs);
            Assert.AreEqual(((int?)null, (int?)null, (int?)0), (TacSimArrival.DriveOffPercent(null, 5L), TacSimArrival.DriveOffPercent(3L, 0L), TacSimArrival.DriveOffPercent(0L, 5L)));
        }

        [Test]
        public void TheWayHomeWithOre_IsSaidForAHullThatTakesIt()
        {
            var it = Passage("port_passage_site");
            Assert.AreEqual((86, (int?)1, (int?)1), (it.Laden.CargoT, it.Laden.BurnT, it.Laden.CrewDays));
            Assert.AreEqual((PortSectionState.Data, false, (bool?)null, (TacSimThrottleFit)null), (it.State, it.IsOld, it.IsMet, it.ThrottleFit));
            Assert.IsNull(Passage("port_passage").Laden, "a port is no landing site");
            var heavy = Passage("port_passage_site", @"{ ""home_leg"": { ""burn_t"": 1, ""crew_days"": 1, ""laden"": { ""cargo_t"": 86, ""burn_t"": null, ""crew_days"": null } } }");
            Assert.AreEqual((86, (int?)null), (heavy.Laden.CargoT, heavy.Laden.BurnT), "the ship could not lift with it");
            Assert.IsNull(Passage("port_passage_site", @"{ ""home_leg"": { ""burn_t"": 1, ""crew_days"": 1, ""laden"": null } }").Laden);
        }

        [TestCase("181000", "181000", false)]
        [TestCase("181001", "181000", true)]
        [TestCase("181001", "null", false)]
        [TestCase("null", "181000", false)]
        public void AShipIsTooHeavyOnlyByWhatTheServerSays(string payload, string most, bool isTooHeavy) =>
            Assert.AreEqual(isTooHeavy, Passage("port_passage", $@"{{ ""payload_kg"": {payload}, ""max_payload_kg"": {most} }}").IsTooHeavy);

        [Test]
        public void WhatWasAskedForIsMet_OrNot_OrWasNotAsked()
        {
            Assert.AreEqual(((bool?)true, (bool?)false, (bool?)null), (
                Passage("port_passage", @"{ ""asked"": { ""arrive_ic"": 9, ""fuel_t"": null, ""is_met"": true } }").IsMet,
                Passage("port_passage", @"{ ""asked"": { ""arrive_ic"": 9, ""fuel_t"": null, ""is_met"": false } }").IsMet,
                Passage("port_passage", @"{ ""asked"": null }").IsMet));
            var fit = Passage("port_passage_site", @"{ ""throttle_that_fits"": { ""throttle_permille"": 520, ""burn_t"": 3, ""crew_days"": 1, ""total_ic_secs"": 5000 } }");
            Assert.AreEqual((520, (int?)3, (int?)1, (int?)520), (fit.ThrottleFit.Throttle, fit.ThrottleFit.BurnT, fit.ThrottleFit.CrewDays, fit.ThrottleThatFits));
        }

        [Test]
        public void OnlyAnAnswerThatTheServerMakesThePlayerWaitFor_IsOld()
        {
            Assert.IsFalse(Passage("port_passage", old: true).IsOld, "the next answer is on its way");
            Assert.IsTrue(Passage("port_passage", old: true, failed: 3).IsOld);
            Assert.IsFalse(Passage("port_passage", old: true, failed: 3, trouble: "The server did not answer.").IsOld);
            Assert.AreEqual(PortSectionState.Loading, TacSimPassage.Read(PortSectionView.Loading).State);
        }

        private static TacSimFlight Flight(string phases) => TacSimFlight.Read(JsonNode.Parse(phases));

        [Test]
        public void AFlightHasItsParts_AlsoOverTwoLegs()
        {
            var it = Flight(@"[{""kind"":""burn"",""until_ic_secs"":100},{""kind"":""coast"",""until_ic_secs"":700},{""kind"":""brake"",""until_ic_secs"":800},{""kind"":""burn"",""until_ic_secs"":900},{""kind"":""coast"",""until_ic_secs"":900},{""kind"":""brake"",""until_ic_secs"":1000}]");
            CollectionAssert.AreEqual(new[] { (TacSimFlight.Part.Burn, 0f, 0.1f), (TacSimFlight.Part.Coast, 0.1f, 0.7f), (TacSimFlight.Part.Brake, 0.7f, 0.8f), (TacSimFlight.Part.Burn, 0.8f, 0.9f), (TacSimFlight.Part.Coast, 0.9f, 0.9f), (TacSimFlight.Part.Brake, 0.9f, 1f) }, it.Parts);
        }

        [Test]
        public void TheDriveSaysWhatItDoesNowAndWhatComesNext()
        {
            // 24 seconds of the game are one of the player.
            var coast = Flight($@"[{{""kind"":""burn"",""until_ic_secs"":{24 * 3_600}}},{{""kind"":""coast"",""until_ic_secs"":{24 * 7_200}}},{{""kind"":""brake"",""until_ic_secs"":{24 * 14_400}}}]");
            Assert.AreEqual(("Burn, drive off in 1 h 00 min", "Coast, brakes in 30 min", "Brake"), (coast.NowWords(0f), coast.NowWords(0.375f), coast.NowWords(0.75f)));
            Assert.AreEqual("Burn, turns in 1 h 05 min", Flight($@"[{{""kind"":""burn"",""until_ic_secs"":{24 * 3_900}}},{{""kind"":""brake"",""until_ic_secs"":{24 * 7_800}}}]").NowWords(0f));
        }

        private static TacSimPassageNow Now(string file, double passed = 0, string set = null)
        {
            var frame = RecordedPortServer.Sample($"{file}.json");
            var row = frame["hulls"]["rows"].AsArray().First(one => one.Bool("is_commanded"));
            if (set != null) row["voyage"]["legs"] = JsonNode.Parse(set);
            return TacSimPassageNow.Of(row, frame, passed);
        }

        [Test]
        public void ThePassageOfAShip_SaysItsLegsAndWhatItTook()
        {
            var it = Now("port_fleet_under_way");
            Assert.AreEqual(("#449", "Passenger Moth", (int?)41, (int?)8, false), (it.HullId, it.HullName, it.DepartedBurnT, it.DepartedCrewDays, it.IsStopped));
            Assert.AreEqual(("Leg 1 to Ceres Freeport", "arrives in 3 h 14 min"), (it.LegName(0), it.LegSays(0)));
            Assert.AreEqual(("arrives in 1 min", "due now"), (Now("port_fleet_under_way", 11_650).LegSays(0), Now("port_fleet_under_way", 99_999).LegSays(0)));
            CollectionAssert.IsEmpty(it.StoppedWords);
            var unsaid = Now("port_fleet_under_way", set: @"[{""to_name"":null,""due_ic"":null,""is_done"":null}]");
            Assert.AreEqual(("Leg 1 to an unknown place", "arrival time unknown"), (unsaid.LegName(0), unsaid.LegSays(0)));
        }

        [Test]
        public void AShipThatStopped_SaysWhyAndWhichLegsItDidNotReach()
        {
            var it = Now("port_fleet_stopped");
            CollectionAssert.AreEqual(new[] { "passed", "not reached" }, Enumerable.Range(0, it.Legs.Count).Select(it.LegSays));
            CollectionAssert.AreEqual(new[] { "The passage stopped: carrier hull disabled into an open-epoch derelict", "The ship goes no further until it is towed in or staff place it." }, it.StoppedWords);
            Assert.AreEqual((52, 5), (it.DepartedBurnT, it.DepartedCrewDays));
        }

        [Test]
        public void AShipAtItsBerth_HasNothingToSay()
        {
            var it = Now("port_fleet_plan");
            Assert.AreEqual((0, (string)null, (string)null, (int?)null), (it.Legs.Count, it.StoppedText, it.HeldText, it.DepartedBurnT));
        }
    }
}
