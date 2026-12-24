using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// The journey, the checkpoints and what is held on their feed (doc 53c unit CL.57a), in a whole client that talks to the
    /// recorded server. The twins are `TacsimSquadTravel.test.ts` and the terminal's `squad_desk/travel_tests.rs`.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private string Journey => Squad.JourneyRowsForTests.Shown;
        private string Watch => Squad.WatchRowsForTests.Shown;
        private JsonNode Travel => _server.Frames["atlas.travel"];

        private void OpenTravel()
        {
            OpenClient();
            Open(SocialModalTab.TravelWatch);
            _sent.Clear();
        }

        /// <summary>Time goes on without another answer.</summary>
        private void Wait(float seconds)
        {
            Time.unscaledTime += seconds;
            Squad.Update();
        }

        /// <summary>Somebody on their own feet, before the first checkpoint.</summary>
        private void Walk(string more = "")
        {
            long now = Travel.Long("now_ic");
            Travel["journey"] = JsonNode.Parse($@"{{""kind"":""road"",""vehicle"":null,""way"":""North Ridge Road"",""at"":""Depot"",
                ""next"":{{""name"":""Gate Seven"",""due_ic"":{now + 24 * 125}}},""arrival_ic"":{now + 24 * 600},""held"":null,
                ""destination"":""Rim Camp"",""can_cancel"":true,""cancel_blocked_text"":null{more}}}");
        }

        [Test]
        public void AWatchAnOrderToWaitAndAHoldAreThere_AndEachCanBeEnded()
        {
            OpenTravel();
            Assert.AreEqual("You are not traveling.", Journey.Trim());
            StringAssert.Contains("<b>You watch Water Tower</b>\nOn the Studio Tour.\nWhatever comes along stops in front of you.", Watch);
            StringAssert.Contains("<b>Security Gate</b>\nOn the Studio Tour.\n<color=#FFCC66>WATCH: You are already staking a checkpoint out (+stakeout/end first).</color>", Watch);
            StringAssert.Contains("<b>Studio Tour Bus stands here</b>\nBoard it and it will take you.\nIt may have left since. REFRESH looks again.\n<color=#FFCC66>HOLD VEHICLE: The Studio Tour Bus is already stopped here.</color>", Watch);
            StringAssert.Contains("<b>You wait for Ann</b>\nIf they come to where you are, you stop them.", Watch);
            StringAssert.Contains("<b>You hold Studio Tour Bus at Water Tower</b>\nIt lasts as long as somebody stays at the checkpoint.", Watch);
            Assert.IsTrue(Squad.WatchRowsForTests.Buttons("WATCH").Concat(Squad.WatchRowsForTests.Buttons("HOLD VEHICLE")).All(b => !b.interactable));

            Press("END WATCH");
            Press("STOP WAITING");
            Press("LET GO");
            CollectionAssert.AreEqual(new[] { "+stakeout/end", "+intercept/release #92", "+intercept/release #2" }, _sent);
            _server.Asked.Clear();
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { @"atlas.travel {""sections"":[""journey"",""watch""]}" }, _server.Asked);
        }

        [Test]
        public void APassengerHasNoButtonToTurnBack()
        {
            OpenClient();
            _server.Frames["atlas.travel"] = RecordedPortServer.Sample("atlas_travel_passenger.json");
            Open(SocialModalTab.TravelWatch);
            StringAssert.Contains("<b>Aboard the Studio Tour Bus, on the Studio Tour</b>\n<color=#FFCC66>Stopped at Water Tower by Watcher, 0s ago.</color>\nNext is Forecourt & Bus Stop.", Journey);
            CollectionAssert.IsEmpty(Squad.JourneyRowsForTests.Buttons("TURN BACK"));
            CollectionAssert.IsEmpty(Squad.JourneyRowsForTests.Buttons("STOP HERE"));
            StringAssert.DoesNotContain("You are not traveling.", Journey);
            StringAssert.DoesNotContain("Arrives", Journey);
            Wait(61f);
            StringAssert.Contains("Stopped at Water Tower by Watcher, 1m ago.", Journey);
        }

        [Test]
        public void AWalkerReadsRealTimes_AndWhatAStopDoesBeforeThePress()
        {
            OpenClient();
            Walk(@",""turns_back"":true");
            Open(SocialModalTab.TravelWatch);
            StringAssert.Contains("<b>On the North Ridge Road</b>\nPast Depot.\nNext is Gate Seven, in about 2m.\nArrives in about 10m.\nYou go to Rim Camp.\nTURN BACK takes you to the room you left.", Journey);
            Wait(100f);
            StringAssert.Contains("Next is Gate Seven, in about 25s.\nArrives in about 8m.", Journey);
            Wait(100f);
            StringAssert.Contains("Next is Gate Seven, now.", Journey);

            Set(Travel["journey"], "turns_back", "false");
            _server.Change("atlas.travel/journey");
            Answered();
            StringAssert.Contains("STOP HERE leaves you on the road, where you are.", Journey);
            _sent.Clear();
            Press("STOP HERE");
            CollectionAssert.AreEqual(new[] { "+travel/cancel" }, _sent);

            Walk();
            _server.Change("atlas.travel/journey");
            Answered();
            StringAssert.Contains("TURN BACK: The server did not say whether it takes you back or leaves you on the road.", Journey);
            Assert.IsFalse(Squad.JourneyRowsForTests.Buttons("TURN BACK").Single().interactable);
        }

        [Test]
        public void AShipAndARoadThatSomebodyIsStrandedOnHaveNoButton()
        {
            OpenTravel();
            foreach (var (key, json, says) in new[]
            {
                ("vehicle", @"""Phoenix""", "<b>Aboard the Phoenix, under way</b>\n+travel/status says where she is bound and when she arrives.\nShe may have docked since. REFRESH looks again."),
                ("kind", @"""stranded""", "<b>Stopped on the North Ridge Road</b>\nAt Depot.\n+travel lists the ends of the road that you can go to."),
                // A restart forgets where they were.
                ("at", "null", "<b>Stopped on the North Ridge Road</b>\nWhere on the road is not known any more."),
                ("way", "null", "<b>Stopped on the way</b>"),
            })
            {
                if (key == "vehicle")
                {
                    Walk(@",""turns_back"":false");
                    Set(Travel["journey"], "kind", @"""ship""");
                    Set(Travel["journey"], "can_cancel", "false");
                }
                Set(Travel["journey"], key, json);
                _server.Change("atlas.travel/journey");
                Answered();
                StringAssert.Contains(says, Journey);
                CollectionAssert.IsEmpty(Squad.JourneyRowsForTests.Buttons("STOP HERE"));
            }
        }

        [Test]
        public void AHoldCountsDown_AndAVehicleAndACheckpointAreTakenFromTheirGates()
        {
            OpenClient();
            var watch = Travel["watch"];
            Set(watch, "watching", "null");
            Set(watch, "waiting_for", "null");
            Set(watch, "holding", $@"{{""rows"":[{{""id"":""#7"",""name"":""Gil"",""at"":""Depot"",""by"":""intercept"",""ends_utc"":{Travel.Long("now_utc") + 600}}}]}}");
            Set(watch, "checkpoints", @"{""rows"":[{""name"":""Gate"",""ways"":[""Ridge Road"",""Rim Way""],""can_watch"":true}]}");
            Set(watch, "vehicle_here", @"{""id"":""#2"",""name"":""Studio Tour Bus"",""can_hold"":true}");
            Open(SocialModalTab.TravelWatch);
            StringAssert.Contains("<b>You watch no checkpoint</b>\n<b>Gate</b>\nOn the Ridge Road, the Rim Way.", Watch);
            StringAssert.Contains("<b>You wait for nobody</b>\n<b>You hold Gil at Depot</b>\nIt ends by itself in about 10m.", Watch);
            Wait(300f);
            StringAssert.Contains("It ends by itself in about 5m.", Watch);
            Wait(400f);
            StringAssert.Contains("It ends by itself now.", Watch);
            _sent.Clear();
            Press("WATCH");
            Press("HOLD VEHICLE");
            CollectionAssert.AreEqual(new[] { "+stakeout Gate", "+intercept #2" }, _sent);
        }

        /// <summary>53c §3.15: that the other is under way is not to be learned here.</summary>
        [Test]
        public void WhomSomebodyWaitsForReadsTheSame_WhateverTheyDo()
        {
            OpenTravel();
            string still = Watch;
            Set(Travel["watch"], "waiting_for", @"{""id"":""#92"",""name"":""Ann"",""at"":""Gate"",""is_under_way"":true,""next"":{""name"":""Gate""}}");
            _server.Change("atlas.travel/watch");
            Answered();
            Assert.AreEqual(still, Watch);
        }

        [Test]
        public void ATypedNameStaysUntilTheWatchHasIt()
        {
            OpenTravel();
            Squad.InterceptInputForTests.text = "gil";
            var send = Squad.InterceptButtonForTests;
            send.onClick.Invoke();
            send.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+intercept gil" }, _sent);
            Say("No such traveler.");
            Answered();
            Assert.AreEqual("gil", Squad.InterceptInputForTests.text);
            Assert.IsTrue(send.interactable);
            Set(Travel["watch"], "waiting_for", @"{""id"":""#7"",""name"":""Gil""}");
            send.onClick.Invoke();
            Answered();
            Assert.AreEqual(string.Empty, Squad.InterceptInputForTests.text);
            StringAssert.Contains("<b>You wait for Gil</b>", Watch);
            CollectionAssert.AreEqual(new[] { "#2" }, TacSimTravelFeeds.InterceptedBy("tour bus", Travel["watch"]));
            CollectionAssert.AreEqual(new[] { "#7" }, TacSimTravelFeeds.InterceptedBy("#7", Travel["watch"]));
        }

        [Test]
        public void WhatTheServerDoesNotSayOfAJourneyOrAWatchIsUnknown()
        {
            OpenClient();
            Travel["journey"] = JsonNode.Parse(@"{""kind"":""road""}");
            Travel["watch"] = JsonNode.Parse(@"{""holding"":{""rows"":[{}]}}");
            Open(SocialModalTab.TravelWatch);
            StringAssert.Contains("<b>On the unknown</b>\nPast unknown. Whether somebody stopped it: unknown\nNext: unknown\nArrives at an unknown time.\nWhere you go: unknown\n<color=#FFCC66>TURN BACK: The server did not say whether you can.</color>", Journey);
            StringAssert.Contains("<b>What you watch: unknown</b>\nWhat is in this list is unknown.\n<b>A vehicle here: unknown</b>\n<b>Whom you wait for: unknown</b>\n<b>You hold unknown at unknown</b>\nIt ends by itself at an unknown time.\n<color=#FFCC66>LET GO: The server did not say which one it is.</color>", Watch);
            Assert.IsFalse(Squad.WatchRowsForTests.Buttons("LET GO").Single().interactable);
        }
    }
}
