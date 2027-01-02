using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The facts of a quest that several windows share: its steps, what the ship lacks, whose it is, and the two acts that need no desk.</summary>
    [TestFixture]
    internal sealed class TacSimQuestStepTests
    {
        private const string Registry = "room.c05_registry", Exchange = "room.c07_exchange";
        private GameObject _root;
        private TacSimGameCoordinator _coord;
        private TacSimQuestJournal Journal => _coord.Hud.QuestJournal;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("QuestSteps");
            _coord = _root.AddComponent<TacSimGameCoordinator>();
            _coord.EnsureSubsystems();
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            Object.DestroyImmediate(_root);
        }

        private static string Step(string id, string kind, string room, bool isChecked = false, bool isReady = false, string more = "") =>
            $@"{{""id"":""{id}"",""title"":""Do {id}"",""instructions"":""Type +do {id}."",""room_entry"":""{room}"",""room_name"":""Exchange Hall"",""checked"":{(isChecked ? "true" : "false")},""live_ready"":{(isReady ? "true" : "false")},
               ""also_rooms"":[],""progress"":null,""objective"":{{""kind"":""{kind}""{more}}}}}";

        private static string Quest(string key, string more, params string[] steps) =>
            $@"{{""key"":""{key}"",""title"":""The {key.Substring(key.LastIndexOf('.') + 1)}"",""category"":""guided"",""giver_id"":""#801"",""giver_name"":""Ilse Oduya-Brandt"",""turn_in_id"":""#803"",""turn_in_name"":""Rosalind Qureshi-Mbeki""{more},""checkpoints"":[{string.Join(",", steps)}]}}";

        private MushQuestsPanel Show(string active, string available = "")
        {
            var panel = MushProtocol.ParseQuestsPanel(JsonNode.Parse($@"{{""schema"":1,""available"":[{available}],""completed"":[],""active"":[{active}]}}"));
            Journal.ApplyQuestsPanel(panel);
            return panel;
        }

        // ---- The steps ----------------------------------------------------------------------------------------

        [TestCase("prospecting_license", false, "Anywhere")]
        [TestCase("survey", false, "None")]
        [TestCase("survey", true, "Room")]
        [TestCase("surface_mine", false, "None")]
        [TestCase("rig_aboard", false, "Room")]
        [TestCase("market_sale", false, "Room")]
        [TestCase("a_kind_of_a_later_server", false, "Room")]
        public void ThePlaceOfAStepGoesByItsKind(string kind, bool isReady, string place)
        {
            var step = new MushQuestCheckpoint { RoomEntry = Exchange, RoomName = "Exchange Hall", LiveReady = isReady, Objective = new MushQuestObjective { Kind = kind } };
            var of = TacSimStepPlace.Of(step);
            Assert.AreEqual(place, of.Is.ToString());
            Assert.AreEqual(place == "Room" ? (Exchange, "Exchange Hall") : (string.Empty, string.Empty), (of.Entry, of.Name));
            step.RoomEntry = string.Empty;
            Assert.AreEqual(place == "Anywhere" ? "Anywhere" : "None", TacSimStepPlace.Of(step).Is.ToString());
        }

        [Test]
        public void AStepWithoutAnObjectiveHasItsRoom() =>
            Assert.AreEqual(TacSimStepPlace.Kind.Room, TacSimStepPlace.Of(new MushQuestCheckpoint { RoomEntry = Exchange }).Is);

        [Test]
        public void TheFirstOpenStepIsTheNextOne()
        {
            string[] steps =
            {
                Step("license", "prospecting_license", Exchange, isChecked: true, isReady: true), Step("rig", "rig_aboard", Exchange),
                Step("stores", "market_purchase", Exchange, isReady: true, more: @",""commodity"":""provisions"",""quantity"":10"), Step("fuel", "market_purchase", Exchange, more: @",""commodity"":""propellant"",""quantity"":5"),
            };
            var panel = Show(Quest("tacsim.quests.guided_onboarding/quest.guide_08_preflight", string.Empty, steps));
            var of = Journal.StepsOf(panel.Active[0]);
            CollectionAssert.AreEqual(new[] { TacSimStepState.Recorded, TacSimStepState.Next, TacSimStepState.Ready, TacSimStepState.Open }, of.Select(step => step.State));
            Assert.AreEqual((2, "rig", "Do rig", "Type +do rig.", string.Empty), (of[1].Number, of[1].Id, of[1].Title, of[1].Instructions, of[1].Count));
            Assert.AreSame(panel.Active[0].Checkpoints[1], of[1].Of);

            var offer = Show(string.Empty, Quest("tacsim.quests.guided_onboarding/quest.guide_08_preflight", string.Empty, Step("license", "prospecting_license", Exchange), Step("rig", "rig_aboard", Exchange))).Available[0];
            CollectionAssert.AreEqual(new[] { TacSimStepState.Open, TacSimStepState.Open }, Journal.StepsOf(offer).Select(step => step.State));
            CollectionAssert.IsEmpty(Journal.StepsOf((MushActiveQuest)null));
        }

        // ---- The row of a person ------------------------------------------------------------------------------

        [Test]
        public void ThePersonWhoTakesAQuestInHasItsRow()
        {
            Assert.IsNull(Journal.RowOf("#803", "Rosalind Qureshi-Mbeki"));
            string inHand = Quest("tacsim.quests.guided_onboarding/quest.guide_05_refit_prospector", string.Empty, Step("refit", "ship_refit", Registry));
            string other = Quest("tacsim.quests.other/quest.errand", string.Empty, Step("look", "observation", Exchange));
            Show(inHand);
            var row = Journal.RowOf("#803", "Rosalind Qureshi-Mbeki");
            Assert.AreEqual(("The guide_05_refit_prospector", "Guided tour, step 2 of 8 · Turn in here", TacSimMark.InHand), (row.Title, row.Line, row.Mark));
            Assert.AreEqual("Guided tour, step 2 of 8 · Turn in to Rosalind Qureshi-Mbeki", Journal.RowOf("#801", "Ilse Oduya-Brandt").Line);
            Assert.IsNull(Journal.RowOf("#900", "Dov Akintola"));

            Show(inHand + "," + other.Replace(@"""checkpoints""", @"""ready_to_finish"":true,""can_finish_now"":true,""checkpoints"""));
            row = Journal.RowOf("#803", "Rosalind Qureshi-Mbeki");
            Assert.AreEqual(("The errand", "Optional · Turn in here · 1 more", TacSimMark.TurnIn), (row.Title, row.Line, row.Mark), "the one that is ready goes first");
            Assert.AreEqual(("Open quest", TacSimKitKind.Way, (string)null), (row.Open.Label, row.Open.Kind, row.Open.Command));
            row.Open.Local();
            Assert.IsTrue(Journal.IsQuestDialogOpen);

            Show(string.Empty, other);
            row = Journal.RowOf("#801", "Ilse Oduya-Brandt");
            Assert.AreEqual(("The errand", "Optional · Quest offered", TacSimMark.Offer), (row.Title, row.Line, row.Mark));
        }

        [Test]
        public void TheRowOpensTheQuestThatItNames()
        {
            // Ma Petrossian has both from the start, and what is in hand could be looked at here.
            const string offered = "tacsim.quests.ma/quest.port_connections", inHand = "tacsim.quests.ma/quest.connections";
            Show(Quest(inHand, @",""can_check_now"":true", Step("meet", "observation", Exchange)), Quest(offered, string.Empty, Step("look", "observation", Exchange)));
            var row = Journal.RowOf("#801", "Ilse Oduya-Brandt");
            Assert.AreEqual((offered, "The port_connections"), (row.Id, row.Title));
            row.Open.Local();
            Assert.AreEqual((offered, "#801"), (Journal.DialogQuestKey, Journal.DialogNpcId));
            // The other one is behind it.
            Journal.CycleNpcDialogQuest();
            Assert.AreEqual(inHand, Journal.DialogQuestKey);
        }

        [Test]
        public void ThePageOfAQuestOpensFromTheJournal_AndTheCardSaysWhichIsOnTheHud()
        {
            const string key = "tacsim.quests.other/quest.errand";
            Show(Quest(key, string.Empty, Step("look", "observation", Exchange)));
            Assert.IsTrue(Journal.IsOnHud(key));
            Assert.IsFalse(Journal.IsOnHud("tacsim.quests.other/quest.another"));
            Assert.IsFalse(Journal.IsOnHud(string.Empty));
            Assert.IsTrue(Journal.OpenQuestFromJournal(key));
            Assert.AreEqual(key, Journal.DialogQuestKey);
        }

        // ---- The license and the lease ------------------------------------------------------------------------

        private static PortSectionView View(JsonNode frame, string section) => new PortSectionView(PortSectionState.Data, frame[section], frame);

        [Test]
        public void TheLicenseSaysItsPriceAndItsRealDays()
        {
            var act = TacSimPortActs.License(View(RecordedPortServer.Sample("port_operations.json"), "license"), "Buy a prospecting license, 7 days");
            Assert.AreEqual(("Buy a prospecting license, 7 days", "2,500 cr", "+license/buy go", TacSimPortActs.LicenseId), (act.Label, act.Price, act.Command, act.Id));
            Assert.AreEqual("pays 2,500 cr for 7 days (168 game days) of the prospecting license.", act.Names);
        }

        [Test]
        public void TheLeaseIsThatOfTheProspector_WithItsDepositInTheTotal()
        {
            var frame = RecordedPortServer.Sample("port_operations_field.json");
            var act = TacSimPortActs.Lease(View(frame, "rigs"), "Lease a surface rig", false);
            Assert.AreEqual(((string)null, "1,400 cr", TacSimPortActs.LeaseId), (act.Command, act.Price, act.Id));
            Assert.AreEqual("The Brine Lark has no vehicle bay; +coop/refit prospector at the Co-op office in Ceres Freeport fits one.", act.Reason);
            Assert.AreEqual("5,000 cr", TacSimPortActs.DepositOf(View(frame, "rigs")));

            frame["rigs"]["lease_offers"][0]["can_lease"] = JsonNode.FromBool(true);
            // The order of the designs is the server's.
            var offers = JsonNode.NewArray();
            foreach (var offer in frame["rigs"]["lease_offers"].AsArray().AsEnumerable().Reverse()) offers.Add(offer.Clone());
            frame["rigs"]["lease_offers"] = offers;
            act = TacSimPortActs.Lease(View(frame, "rigs"), "Lease a surface rig", false);
            Assert.AreEqual(("+tv/lease go", "1,400 cr", "6,400 cr"), (act.Command, act.Price, act.Total));
            Assert.AreEqual(((string)null, "The term of a rig has ended since this list was read."),
                (TacSimPortActs.Lease(View(frame, "rigs"), "Lease a surface rig", true).Command, TacSimPortActs.Lease(View(frame, "rigs"), "Lease a surface rig", true).Reason));
            StringAssert.StartsWith("leases a surface rig into your bay for 1,400 cr for 7 days (168 game days), and holds 5,000 cr as a deposit that you get back.", act.Names);
        }

        [Test]
        public void ASectionThatWasNotReadSaysSo()
        {
            foreach (var act in new[] { TacSimPortActs.License(PortSectionView.Loading, "Buy license"), TacSimPortActs.Lease(PortSectionView.Loading, "Lease rig", false) })
                Assert.AreEqual((false, true, "Loading..."), (act.IsOn, act.IsUnknown, act.Reason));
            var none = new PortSectionView(PortSectionState.Data, JsonNode.Parse(@"{""lease_offers"":[]}"), JsonNode.NewObject());
            Assert.IsTrue(TacSimPortActs.Lease(none, "Lease rig", false).IsUnknown);
            Assert.IsNull(TacSimPortActs.DepositOf(none));
        }
    }
}
