using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The line of the panel for a quest that goes on ashore, and that one thing at most is amber at the helm.</summary>
    [TestFixture]
    internal sealed class TacSimHelmAshoreTests
    {
        private static void Holds(HelmBerthRig rig, string good, int tonnes) => (rig.Cargo, rig.Items) = tonnes == 0 ? (0, string.Empty)
            : (tonnes, $@"{{""good"":""{good}"",""label"":""{good}"",""unit"":""t"",""qty"":{tonnes},""movable_qty"":{tonnes},""unit_mass_kg"":1000}}");

        private static void Shows(HelmBerthRig rig, string title, string what)
        {
            Assert.AreEqual((title, what), (rig.Hud.QuestAshore?.Title, rig.Hud.QuestAshore?.What));
            StringAssert.Contains($"{title} · {what}\n{TacSimHelmBerth.InTheBar}", rig.Says);
            Assert.AreEqual(1, rig.QuestMarks, rig.Says);
            Assert.IsNull(TacSimHelmBerth.QuestFlight(rig.Hud));
        }

        /// <summary>The tour's first delivery, in the order in which it goes: the load, then what the flight takes, then the flight, and there the sale.</summary>
        [Test]
        public void BuyTheCargo_RestockTheShip_Fly_AndSellThere()
        {
            using var rig = new HelmBerthRig();
            (rig.Tank, rig.Stores) = (19, 2);
            rig.Short(19, 18, 2);
            rig.Sit();
            rig.Quests(QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Metals, 0));
            string title = rig.Hud.QuestJournal.GetTrackedActiveQuest().Title;
            Shows(rig, title, TacSimHelmAshore.Buy);

            Holds(rig, "metals", 60);
            rig.Sit();
            rig.Quests(QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Metals, 1));
            Shows(rig, title, TacSimHelmAshore.Restock);
            // Its flight is picked, and the ship has to be stocked before: the diamond stays at the step ashore.
            rig.Hud.PickTripTo("stickney");
            rig.Draw();
            Assert.AreEqual(1, rig.QuestMarks, rig.Says);
            rig.Hud.PickTripTo(null);

            (rig.Tank, rig.Stores) = (80, 60);
            rig.Fits();
            rig.Passage["stores_short_crew_days"] = JsonNode.FromLong(0);
            rig.Sit();
            Assert.IsNull(rig.Hud.QuestAshore);
            Assert.AreEqual("stickney", TacSimHelmBerth.QuestFlight(rig.Hud));

            (rig.Port, rig.Name) = ("stickney", "Stickney Yards");
            rig.Arrives();
            Assert.AreEqual(title, rig.Hud.QuestAshore?.Title);
            Assert.AreEqual(rig.Hud.QuestJournal.ShownCard.Next, rig.Hud.QuestAshore.What);
            Assert.AreEqual(1, rig.QuestMarks);
        }

        /// <summary>A new answer about the flight can come before the card of the quest is made anew. Then the two would both be amber.</summary>
        [Test]
        public void WhatTheFlightLacksNow_TakesTheDiamondFromDepart()
        {
            using var rig = new HelmBerthRig();
            Holds(rig, "metals", 60);
            rig.Sit();
            rig.Quests(QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Metals, 1));
            rig.Hud.PickTripTo("stickney");
            rig.Draw();
            Assert.AreEqual((true, 1), (rig.Hud.QuestAshore == null, rig.QuestMarks));
            rig.Blocked("The passage needs 70 crew-days of stores.");
            (rig.Passage["stores_needed_crew_days"], rig.Passage["stores_short_crew_days"]) = (JsonNode.FromLong(70), JsonNode.FromLong(10));
            rig.Draw();
            Assert.AreEqual((TacSimHelmAshore.Restock, "stickney"), (rig.Hud.QuestAshore?.What, TacSimHelmTrip.QuestFlight(rig.Hud)));
            Assert.AreEqual(1, rig.QuestMarks, rig.Says);
        }

        /// <summary>What a trip lacks stands in the panel, with its bars and the lines of the server. Without the trip there the card of the quest says it.</summary>
        [Test]
        public void TheCardOfTheQuest_LeavesTheFiguresOfTheTripToThePanel()
        {
            using var rig = new HelmBerthRig();
            Holds(rig, "metals", 60);
            rig.Short(19, 18, says: "The plan for Stickney Yards burns 36 t of reaction mass and keeps 1 t for maneuvers; the tank holds 19 t.");
            rig.Sit();
            rig.Quests(QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Metals, 1));
            string Ship() => rig.Hud.QuestJournal.ShownCard.Ship;
            StringAssert.Contains("the tank holds 19 t", Ship());
            rig.Hud.PickTripTo("luna");
            rig.Draw();
            StringAssert.Contains("the tank holds 19 t", Ship(), "the panel is about another trip");
            rig.Hud.PickTripTo("stickney");
            rig.Draw();
            StringAssert.DoesNotContain("the tank holds", Ship());
            StringAssert.Contains("the tank holds 19 t", rig.Says);
            Assert.AreEqual(1, rig.QuestMarks);
        }

        /// <summary>The goods of a refit stand in the way, and then the yard has it.</summary>
        [Test]
        public void ARefit_ClearsTheHoldFirst()
        {
            using var rig = new HelmBerthRig();
            rig.Quests(QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Refit, 0));
            string title = rig.Hud.QuestJournal.GetTrackedActiveQuest().Title;
            Shows(rig, title, TacSimHelmAshore.Refit);
            Holds(rig, "metal_ore", 12);
            rig.Sit();
            Shows(rig, title, TacSimHelmAshore.Clear);
        }

        [Test]
        public void OnAPad_AndOnTheWay_NobodyStepsAshore()
        {
            using var rig = new HelmBerthRig("settled", "ahuna", "Ahuna Flank");
            (rig.Tank, rig.Stores) = (0, 0);
            rig.Sit();
            rig.Quests(QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Metals, 0));
            Assert.IsNull(TacSimHelmAshore.Of(rig.Hud));
            Assert.IsNull(rig.Hud.QuestAshore);
        }

        /// <summary>Every quest of the packs at each of its steps, at both ports and on a pad, with an empty ship and a full one: at most one act is amber, over panel, bar and the card of the quest.</summary>
        [Test]
        public void OneThingAtMostIsAmber_ForEveryQuestAtEveryStep()
        {
            var wrong = new List<string>();
            int seen = 0, steps = 0, flights = 0, ashore = 0;
            foreach (var (berth, port, name) in new[] { ("docked", "ceres", "Ceres Freeport"), ("docked", "stickney", "Stickney Yards"), ("settled", "ahuna", "Ahuna Flank") })
            {
                using var rig = new HelmBerthRig(berth, port, name);
                foreach (var (tank, stores, good, tonnes) in new[] { (0, 0, "metals", 0), (80, 90, "metals", 60), (80, 90, "carbon_ore", 1) })
                {
                    (rig.Tank, rig.Stores) = (tank, stores);
                    Holds(rig, good, tonnes);
                    rig.Hud.PickTripTo(null);
                    rig.Sit();
                    foreach (var rigs in berth == "settled" ? new[] { new (int, string)[0], new[] { (1, "bay") }, new[] { (1, "out") } } : new[] { new[] { (1, "bay") } })
                    {
                        rig.Rigs(rigs);
                        foreach (var (pack, entry) in QuestFrames.All)
                        {
                            int all = QuestFrames.InHand(pack, entry, 0)["checkpoints"].AsArray().Count;
                            for (int recorded = 0; recorded <= all; recorded++)
                                foreach (int ready in recorded < all ? new[] { 0, 1 } : new[] { 0 })
                                {
                                    rig.Quests(QuestFrames.InHand(pack, entry, recorded, ready));
                                    seen++;
                                    if (rig.QuestMarks > 1) wrong.Add($"{port} {entry} {recorded}+{ready}: {rig.QuestMarks}\n{rig.Says}");
                                    if (rig.InTheBar != (rig.Hud.QuestAshore != null ? 1 : 0)) wrong.Add($"{port} {entry} {recorded}+{ready}: the bar has {rig.InTheBar}");
                                    if (rig.Hud.QuestJournal.NextFlight != null && rig.Hud.QuestAshore == null && rig.QuestMarks == 0) wrong.Add($"{port} {entry} {recorded}+{ready}: nobody has the flight of the quest\n{rig.Says}");
                                    if (rig.Hud.QuestAshore != null) ashore++;
                                    if (TacSimHelmBerth.QuestFlight(rig.Hud) != null) flights++;
                                    if (berth == "settled" && rig.QuestMarks == 1) steps++;
                                }
                        }
                    }
                }
            }
            CollectionAssert.IsEmpty(wrong, string.Join("\n\n", wrong.Take(5)));
            Assert.IsTrue(seen > 300 && steps > 20 && flights > 10 && ashore > 50, $"{seen} states, {steps} on a pad, {flights} flights, {ashore} ashore");
        }
    }
}
