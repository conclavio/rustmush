using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The windows that check a departure, against a recorded server (doc 53 unit CL.34).</summary>
    public sealed partial class TacSimPortFeedTests
    {
        [Test]
        public void AWindowDrawsAgainWhenThePassageHasCome_AndWhenItHasChanged()
        {
            OpenClient();
            Follow();
            _coord.Hud.CharacterSheet.SetOpen(true);
            _coord.Hud.CharacterSheet.SelectTab(CharacterSheetTab.ShipCargo);
            Follow();
            Follow();
            StringAssert.Contains("[READY TO LEAVE] Fuel 108/50 t · Provisions 146/10 d", _coord.Hud.CharacterSheet.ShipOrdersSnapshot);

            HasEmptyTanks();
            _server.Frames[PortFeedStore.PassageFeed]["passage"]["can_depart"] = JsonNode.FromBool(false);
            _server.Change("port.trade/ship");
            Follow();
            StringAssert.Contains("[FUEL AND PROVISIONS SHORT] Fuel 0/50 t (50 t short)", _coord.Hud.CharacterSheet.ShipOrdersSnapshot);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void TheThrottleOfTheSailingDeskAsksForOnePassage_AndADepartureIsFiledWhole()
        {
            OpenTrade(TradeTerminalTab.Sailing);
            Follow();
            _server.AskedForPassages.Clear();
            _coord.Hud.TriggerSailingThrottleForTests();
            Follow();
            CollectionAssert.AreEqual(new[] { @"port.passage {""to"":""ceres"",""throttle"":750}" }, _server.AskedForPassages);

            _coord.Hud.TriggerSailingQueueDepartForTests();
            Assert.AreEqual("+ship/order check depart ceres throttle=750", _sent.Single());
            _server.Panel(TacSimPlanDraft.Feed, "keyframe", TacSimPlanDraftTests.AnswerTo(_sent[0], "plain"));
            Follow(0);
            Assert.AreEqual("+ship/order file rev=4 from=stickney depart ceres throttle=750", _sent.Last());
        }
    }
}
