using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>
    /// Quests and people, from the reports of players (review 53a, section 11). The web's twin is
    /// `web/src/components/TacsimQuestsAndPeople.test.ts`.
    /// </summary>
    public sealed class TacSimQuestsAndPeopleTests
    {
        private const string SafePassage = "tacsim.quests.safe_passage/quest.ma_safe_passage";
        private const string FirstPapers = "tacsim.quests.guided_onboarding/quest.guide_01_coop_enroll";

        private GameObject _root;
        private readonly List<string> _sent = new List<string>();

        [SetUp]
        public void Rest() => _sent.Clear();

        [TearDown]
        public void TearDown()
        {
            if (_root != null) Object.DestroyImmediate(_root);
        }

        private TacSimHudController Hud()
        {
            _root = new GameObject("QuestsAndPeopleRoot");
            var hud = _root.AddComponent<TacSimHudController>();
            hud.BuildHud();
            hud.OnCommandSubmitted += _sent.Add;
            return hud;
        }

        private static MushQuestsPanel Panel(string active = "", string completed = "")
            => MushProtocol.ParseQuestsPanel(JsonNode.Parse(
                "{\"schema\":1,\"available\":[],\"active\":[" + active + "],\"completed\":[" + completed + "]}"));

        private static string Quest(string key, string title, string nextStep, string instructions = "")
            => $"{{\"key\":\"{key}\",\"title\":\"{title}\",\"next_step\":\"{nextStep}\",\"checkpoints\":[{{\"id\":\"one\"," +
               $"\"title\":\"{title}\",\"instructions\":\"{instructions}\",\"checked\":false,\"live_ready\":false}}]}}";

        /// <summary>The passage is done and paid, and Ma records it at Ceres.</summary>
        private const string PaidPassage =
            "{\"key\":\"" + SafePassage + "\",\"title\":\"See her safely there\"," +
            "\"next_step\":\"Record this step at The Slack Line, Ceres Freeport (+quest/check)\"," +
            "\"next_room_entry\":\"room.c10_slack_line\",\"next_room_name\":\"The Slack Line\"," +
            "\"checkpoints\":[{\"id\":\"paid_arrival\",\"title\":\"Bring Nadia to Stickney and settle the fare\"," +
            "\"instructions\":\"Read +ship/plan stickney and prepare your ship. Then return to Ma in the Slack Line.\"," +
            "\"room_entry\":\"room.c10_slack_line\",\"checked\":false,\"live_ready\":true}]}";

        private static Button Named(GameObject root, string label)
            => root.GetComponentsInChildren<Button>(true)
                .Single(b => b.gameObject.activeSelf && b.GetComponentInChildren<Text>()?.text == label);

        [Test]
        public void B568_ASideQuestDoesNotWearTheCountOfTheTour()
        {
            var hud = Hud();
            string done = $"{{\"key\":\"{FirstPapers}\",\"title\":\"First Papers\"}}";
            hud.QuestJournal.ApplyQuestsPanel(Panel(Quest(SafePassage, "See her safely there", "Record this step"), completed: done));
            // The next step of the tour stands there until the player picks the side quest.
            Assert.AreEqual("NEXT GUIDED (2/8) [!] · TOUR 1/8", hud.QuestJournal.PinnedCategory);
            hud.QuestJournal.CycleTrackedQuest();
            Assert.AreEqual("QUEST (0/1) [J]", hud.QuestJournal.PinnedCategory);
            StringAssert.Contains("Record this step", hud.QuestJournal.TrackerDetailSnapshot);

            const string second = "tacsim.quests.guided_onboarding/quest.guide_02_provisions_fuel";
            hud.QuestJournal.ApplyQuestsPanel(Panel(Quest(second, "Stock the Locker", "Buy provisions"), completed: done));
            Assert.AreEqual("QUEST (0/1) · TOUR 2/8 [J]", hud.QuestJournal.PinnedCategory);
        }

        [Test]
        public void B568_ACaptainWhosePassageIsDoneAndPaidIsSentHomeToRecordIt()
        {
            var hud = Hud();
            hud.QuestJournal.ApplyQuestsPanel(Panel(PaidPassage));
            var quest = hud.QuestJournal.GetTrackedActiveQuest();
            Assert.IsTrue(hud.QuestJournal.TryGetActiveDestinationPort(out var port));
            Assert.AreEqual("ceres", port.PortId);
            Assert.AreEqual("room.c10_slack_line", hud.QuestJournal.ResolveObjectiveRoomEntry(quest));
            Assert.IsTrue(hud.QuestJournal.TryGetSuggestedCommand(quest, out _, out string command));
            Assert.AreEqual("+ship/plan ceres", command);
        }

        [Test]
        public void B564_TheDeskThatAQuestNeedsHasAMarkWhileTheBarShowsItsButton()
        {
            _root = new GameObject("QuestDeskRoot");
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            coord.StationWorld.BuildStation(null, "neighborhood.ceres_freeport");
            var hud = coord.Hud;
            Transform Mark() => coord.StationWorld.transform.Find("QuestDeskMark");

            hud.RefreshContextualQuickActions("room.c05_registry", isSeatedAtHelm: false);
            Assert.IsNull(Mark());

            hud.QuestJournal.ApplyQuestsPanel(Panel(Quest(FirstPapers, "First Papers", "Enroll", "+coop/enroll <ship name>")));
            Assert.AreEqual("[Q] Enroll Charter Hull", hud.GetQuickActionLabelForTests(1));
            Assert.IsNotNull(Mark());
            Assert.IsTrue(coord.StationWorld.TryGetRoomCounterFootprint("room.c05_registry", out var desk));
            // The west half of the counter is the desk of the Co-op, and the other half is a shop.
            Assert.AreEqual(
                coord.StationWorld.AtlasToUnity(desk.CenterAtlasX - desk.HalfWidthX * 0.5f, desk.TopWorldY + 1.15f, desk.CenterAtlasY),
                Mark().position);

            // A station that is built again keeps it.
            coord.StationWorld.BuildStation(null, "neighborhood.stickney_yards");
            Assert.IsNull(Mark());
            coord.StationWorld.BuildStation(null, "neighborhood.ceres_freeport");
            Assert.IsNotNull(Mark());

            // The way to another room is no act at the desk of this one.
            hud.SetQuestExitBreadcrumb("Registry", "west", 1);
            hud.RefreshContextualQuickActions("room.c06_clearing", isSeatedAtHelm: false);
            StringAssert.StartsWith("[Q] ->", hud.GetQuickActionLabelForTests(0));
            Assert.IsNull(Mark());
        }

        [Test]
        public void B564_TheDesksOfAHaulAndOfAPassageHaveTheMarkOnlyWhereTheQuestNeedsThem()
        {
            _root = new GameObject("QuestDeskRoot");
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            var hud = coord.Hud;
            bool Marked(string pack, string room)
            {
                if (coord.StationWorld.LoadedPackId != pack) coord.StationWorld.BuildStation(null, pack);
                hud.RefreshContextualQuickActions(room, isSeatedAtHelm: false);
                return coord.StationWorld.transform.Find("QuestDeskMark") != null;
            }
            // The way to the next room can stand before the room's own buttons.
            bool Shows(string label) => Enumerable.Range(0, 9).Any(i => hud.GetQuickActionLabelForTests(i) == label);
            const string ceres = "neighborhood.ceres_freeport", stickney = "neighborhood.stickney_yards";

            // The metals of the tour are sold at the Receiving Counter.
            hud.QuestJournal.ApplyQuestsPanel(Panel(Quest(
                "tacsim.quests.guided_onboarding/quest.guide_03_metals_delivery", "Metals Down the Corridor",
                "Buy 60 tonnes of metals at Ceres and deliver them to Stickney Yards",
                "+market/buy metals 60 go, +ship/plan stickney, +market/sell")));
            Assert.IsTrue(Marked(stickney, "room.p07_receiving"));
            Assert.IsTrue(Shows("[Q] Visual Trade Board"));

            // The captain sails home to record the passage, and is not told to sail once they are there.
            hud.QuestJournal.ApplyQuestsPanel(Panel(PaidPassage));
            Assert.IsTrue(Marked(stickney, "room.p05_harbourmaster"));
            Assert.IsTrue(Shows("[Q] Sailing & Route Plan"));
            Assert.IsFalse(Marked(ceres, "room.c14_dockmaster"));
            Assert.IsTrue(Shows("Sailing & Route Plan"));

            // Dov's quest names only the way home. The captain sails out for the fittings first.
            hud.QuestJournal.ApplyQuestsPanel(Panel(Quest(
                "tacsim.quests.first_steps/quest.dov_fittings", "A small useful cargo",
                "Complete a Stickney-to-Ceres fittings trade",
                "At Stickney, use +market/list to find crated fittings (industrial_parts), then +market/quote <listing>=1. " +
                "+ship/plan ceres checks the voyage. At Ceres, sell at least one tonne with +market/sell <listing>=1.")));
            Assert.IsTrue(Marked(ceres, "room.c14_dockmaster"));
            Assert.IsTrue(Shows("[Q] Sailing & Route Plan"));
            coord.TradeState.CargoLots.Add(new HoldCargoLot { GoodId = "industrial_parts", Quantity = 1 });
            // With the fittings aboard they sell at the chandlery, and do not sail.
            Assert.IsTrue(Marked(ceres, "room.c08_chandlery"));
            hud.RefreshContextualQuickActions("room.c14_dockmaster", isSeatedAtHelm: false);
            Assert.IsTrue(Shows("Sailing & Route Plan"));
        }

        [Test]
        public void B565_AQuestBuyHasTheQuestColorAndGoesWhenItIsPressed()
        {
            var hud = Hud();
            int bought = 0, shop = 0, refit = 0;
            hud.ShowDetailModal("DOV AKINTOLA", "The chandler looks up.", new List<(string, Action)>
            {
                ("[QUEST BUY] 30 VOYAGE PROVISIONS (300.00cr)", () => bought++),
                ("[Q] Refit Dray-P (+coop/refit prospector)", () => refit++),
                ("[SHOP] Buy & Sell", () => shop++),
            });
            Color Of(string label) => Named(_root, label).targetGraphic.color;
            hud.RefreshContextualQuickActions("room.c05_registry", isSeatedAtHelm: false);
            hud.QuestJournal.ApplyQuestsPanel(Panel(Quest(FirstPapers, "First Papers", "Enroll", "+coop/enroll <ship name>")));
            Color quest = Of("[Q] Enroll Charter Hull");
            Assert.AreEqual(quest, Of("[QUEST BUY] 30 VOYAGE PROVISIONS (300.00cr)"));
            Assert.AreEqual(quest, Of("[Q] Refit Dray-P (+coop/refit prospector)"));
            Assert.AreNotEqual(quest, Of("[SHOP] Buy & Sell"));

            Assert.IsTrue(hud.TriggerDetailModalButtonContaining("[QUEST BUY]"));
            Assert.IsFalse(hud.TriggerDetailModalButtonContaining("[QUEST BUY]"));
            Assert.AreEqual(1, bought);
            for (int i = 0; i < 2; i++)
            {
                Assert.IsTrue(hud.TriggerDetailModalButtonContaining("[SHOP]"));
                Assert.IsTrue(hud.TriggerDetailModalButtonContaining("[Q] Refit"));
            }
            Assert.AreEqual((2, 2), (shop, refit));
        }

        [Test]
        public void B566_ATravelerIsAskedForAFare()
        {
            var hud = Hud();
            hud.QuestJournal.ApplyQuestsPanel(Panel());
            hud.QuestJournal.ApplyMarks("#2", MushProtocol.ParseQuestMarkers(JsonNode.Parse("[" +
                "{\"npc_id\":\"#805\",\"npc_name\":\"Nadia Okafor-Sato\",\"marker\":\"passenger\",\"title\":\"Seeking paid passage\",\"command\":\"+passage/offer #805\"}," +
                "{\"npc_id\":\"#806\",\"npc_name\":\"Tomas Lindholm\",\"marker\":\"crew_hire\",\"title\":\"For hire\",\"command\":\"+sortie/crew\"}]")));
            hud.ShowDetailModal("TOMAS LINDHOLM", "Yes?", npcName: "Tomas Lindholm");
            Assert.IsFalse(hud.TriggerDetailModalButtonContaining("Ask for a fare"));

            hud.ShowDetailModal("NADIA OKAFOR-SATO", "Yes?", npcName: "Nadia Okafor-Sato");
            Assert.IsTrue(hud.TriggerDetailModalButtonContaining("[$] Ask for a fare"));
            CollectionAssert.AreEqual(new[] { "+passage/offer #805" }, _sent);
        }

        [Test]
        public void B571_AnAnswerThatTheWindowShowsAlreadyIsNotAdded()
        {
            var hud = Hud();
            const string mars = "A quarter of the sky, the terminator a soft line. It never sets.";
            hud.ShowDetailModal("INSPECT MARS", mars);
            hud.AppendModalResponseLine($"<color=#BBD8EE>{mars}</color>", playerText: true);
            Assert.AreEqual(mars, hud.DetailModalBodySnapshot);
            hud.AppendModalResponseLine("Phobos turns.");
            Assert.AreEqual($"{mars}\n\nPhobos turns.", hud.DetailModalBodySnapshot);
        }
    }
}
