using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>What shows a player the next step of their quest, from the playtest of 2026-12-25, against the recorded server.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string Stock = "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel";
        private const string Papers = "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll";
        private const string NextTable = "tacsim.quests.first_steps/quest.ma_connections";

        private TacSimQuestJournal Journal => _coord.Hud.QuestJournal;

        private void HasQuests(params string[] active) => Journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(
            JsonNode.Parse($@"{{""schema"":1,""available"":[],""completed"":[],""active"":[{string.Join(",", active)}]}}")));

        private static string QuestOf(string key, string checkpoint, string more = "") =>
            $@"{{""key"":""{key}"",""title"":""A quest""{more},""checkpoints"":[{checkpoint}]}}";

        /// <summary>The number is not the one of the game's content, which may change.</summary>
        private static string Fuel(int tonnes, string more = "") => QuestOf(Stock,
            $@"{{""id"":""buy_propellant"",""title"":""Buy at least {tonnes} tonnes of propellant at Ceres Exchange Hall"",""instructions"":""Go to the Exchange Hall."",""checked"":false,""live_ready"":false}}",
            @",""introduction"":""A Dray needs fuel for the Ceres-to-Stickney crossing."",""next_step"":""Buy the propellant""" + more);

        private void HasFuel(int tonnes)
        {
            Section("port.trade", "ship")["stowage"]["tank_kg"] = JsonNode.FromLong(tonnes * 1000);
            _server.Change("port.trade/ship");
            Follow();
        }

        private TacSim.World.MarketListingRow FuelAsk => Trade.Listings.Single(row => !row.IsWantedBid && row.GoodCode == "propellant");

        private string FuelRow => Words($"Listing_{FuelAsk.ListingId}");

        [Test]
        public void SignOnHasTheQuestColorWhileTheQuestAsksForIt()
        {
            OpenClient();
            Color SignOn()
            {
                _coord.ExecutePlayerCommand("ui:open_coop_enrol");
                Follow();
                return _coord.Hud.GetComponentsInChildren<Button>(true)
                    .Single(b => b.transform.parent.name == "ModalActionButtons" && Label(b) == TacSimCoopOffer.SignOn).colors.normalColor;
            }
            Color plain = SignOn();
            HasQuests(QuestOf(Papers, @"{""id"":""enroll_coop"",""title"":""Enroll"",""instructions"":""+coop/enroll <ship name>"",""checked"":false,""live_ready"":false}"));
            Color quest = SignOn();
            Assert.AreNotEqual(plain, quest);
            _coord.Hud.ShowDetailModal("A DESK", "Yes?", new List<(string, System.Action)> { ("[Q] Refit", () => { }) });
            Assert.AreEqual(_coord.Hud.DetailModalButton("[Q] Refit").colors.normalColor, quest);
        }

        [Test]
        public void ARowOfTheQuestOffersWhatIsStillMissing_AndTheOthersDoNot()
        {
            OpenTrade(TradeTerminalTab.Exchange);
            HasQuests(Fuel(66));
            HasFuel(0);
            _coord.Hud.SelectCustomTradeQuantity(30);
            ulong fuel = FuelAsk.ListingId, other = Trade.Listings.First(row => row.GoodCode == "carbon_ore").ListingId;
            StringAssert.Contains("[QUEST: 66 more needed]", FuelRow);
            StringAssert.Contains("PROPELLANT (REACTION MASS)", FuelRow);
            StringAssert.Contains("BUY 66", FuelRow);
            Assert.AreEqual((66, 30), (_coord.Hud.GetListingEffectiveQuantityForTests(fuel), _coord.Hud.GetListingEffectiveQuantityForTests(other)));

            HasFuel(30);
            StringAssert.Contains("[QUEST: 36 more needed]", FuelRow);
            StringAssert.Contains("BUY 36", FuelRow);
            // A step goes from there, and the player's own number stays.
            _coord.Hud.StepListingQuantityForTests(fuel, -1);
            StringAssert.Contains("BUY 35", FuelRow);
            HasFuel(31);
            StringAssert.Contains("BUY 35", FuelRow);

            Assert.IsTrue(_coord.Hud.ApplyQuestTradeQuantity());
            Assert.AreEqual(35, Trade.SelectedTradeQuantity);
            HasFuel(40);
            StringAssert.Contains("SET QUEST QTY (26)", string.Join("\n", _coord.Hud.GetComponentsInChildren<Text>(true).Select(t => t.text)));

            // No more than there is room for.
            HasQuests(Fuel(95));
            StringAssert.Contains("[QUEST: 55 more needed]", FuelRow);
            StringAssert.Contains("BUY 40", FuelRow);
        }

        [Test]
        public void TheNextStepStandsAboveTheLinesOfTheShip()
        {
            OpenClient();
            Follow();
            HasQuests(QuestOf(Stock, @"{""id"":""deliver_metals"",""title"":""Buy 60 tonnes of metals and deliver them to Stickney Yards"",""instructions"":""+ship/plan stickney"",""checked"":false,""live_ready"":false}",
                @",""next_step"":""Buy the metals"""));
            string card = Journal.TrackerDetailSnapshot;
            int next = card.IndexOf("Next:"), hold = card.IndexOf("[HOLD]"), voyage = card.IndexOf("Stickney Yards", card.IndexOf("[HOLD]"));
            Assert.Greater(next, 0, card);
            Assert.Greater(hold, next, card);
            Assert.Greater(voyage, hold, card);
        }

        [Test]
        public void AQuestThatNeedsNoFlightHasNoLineOfAVoyage()
        {
            OpenClient();
            Follow();
            foreach (string quest in new[] { Fuel(66), QuestOf(NextTable, @"{""id"":""meet_nadia"",""title"":""Meet Nadia"",""instructions"":""Find her in the Slack Line."",""checked"":false,""live_ready"":false}",
                @",""introduction"":""She is arranging a trip to Stickney.""") })
            {
                HasQuests(quest);
                Assert.IsFalse(Journal.TryGetActiveDestinationPort(out _));
                Assert.IsFalse(Journal.TryGetQuestPreflightReadinessSummary(Journal.GetTrackedActiveQuest(), out _, out _));
                StringAssert.DoesNotContain("Stickney Yards", Journal.TrackerDetailSnapshot);
            }
        }

        [Test]
        public void AStepThatIsMetBesideThePersonWhoTakesTheQuestIsRecorded_AndToTurnItInStaysAPress()
        {
            OpenClient();
            const string check = "+quest/check #325=" + NextTable, finish = "+quest/finish #325=" + NextTable;
            string Meets(bool recorded) => QuestOf(NextTable,
                $@"{{""id"":""meet_nadia"",""title"":""Meet Nadia"",""checked"":{(recorded ? "true" : "false")},""live_ready"":true}}",
                $@",""turn_in_id"":""#325"",""turn_in_here"":true,""check_cmd"":""{check}"",""finish_cmd"":""{finish}"",""can_check_now"":{(recorded ? "false" : "true")},""can_finish_now"":{(recorded ? "true" : "false")},""ready_to_finish"":{(recorded ? "true" : "false")}");
            HasQuests(Meets(false));
            HasQuests(Meets(false));
            CollectionAssert.AreEqual(new[] { check }, _sent);
            HasQuests(Meets(true));
            CollectionAssert.AreEqual(new[] { check }, _sent);
        }
    }
}
