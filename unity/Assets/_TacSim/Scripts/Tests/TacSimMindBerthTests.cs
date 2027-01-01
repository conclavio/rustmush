using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The berth for a mind (doc 53 unit CL.36b): its words, which `mind_berth_words.json` holds to those of the web, and what a
    /// press does in the trade window and in the mind terminal. The twins are `mindBerth.test.ts` and `TacsimMindBerth.test.ts`.
    /// </summary>
    [TestFixture]
    public sealed class TacSimMindBerthTests
    {
        [Test]
        public void TheBerth_SaysTheSameAsTheWeb()
        {
            foreach (var of in RecordedPortServer.Sample("../mind_berth_words.json")["cases"].AsArray())
            {
                var frame = of["sample"].IsNull ? of["frame"] : RecordedPortServer.Sample(of.Str("sample"));
                var group = TacSimMindBerth.Of(frame["hulls"], frame, of.Str("license"), of.Str("organization"));
                var words = new List<string> { $"== {group.Title}" };
                words.AddRange(group.Lines.SelectMany(line => TacSimBayDeskTests.WordsOf(line.Text, line.Act)));
                CollectionAssert.AreEqual(of["words"].AsArray().ConvertAll(text => text.AsString()), words, of.Str("name"));
            }
        }
    }

    public sealed partial class TacSimPortFeedTests
    {
        private const string HullsAsk = @"port.fleet {""sections"":[""hulls""]}";

        private JsonNode FleetShip => _server.Frames["port.fleet"]["hulls"]["rows"][0];

        private void Allow(string gate)
        {
            FleetShip[gate] = JsonNode.FromBool(true);
            FleetShip[gate.Substring(4) + "_blocked_text"] = JsonNode.Null;
        }

        [Test]
        public void TheMindBerthOfTheTradeWindow_AsksForTheShips_AndSealsOnTheSecondPress()
        {
            Allow("can_seal");
            OpenTrade(TradeTerminalTab.Industry);
            _server.Asked.Clear();
            Press("Ship Mind");
            Follow();
            CollectionAssert.AreEqual(new[] { HullsAsk }, _server.Asked);
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains($"No mind is sealed aboard the {FleetShip.Str("hull_name")}.", Desk.BayDeskTextForTests);
            StringAssert.Contains("Type the number of a license.", Desk.BayDeskTextForTests);

            Desk.WriteMindToSealForTests("21", "house_kestrel");
            const string seal = "+ship/mind filed:21 org=house_kestrel go";
            PressBay(seal);
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains($"Confirm: Seal license 21 aboard the {FleetShip.Str("hull_name")} for house_kestrel", Desk.BayDeskTextForTests);
            PressBay(seal);
            PressBay(seal);
            CollectionAssert.AreEqual(new[] { seal }, _sent);
            Assert.AreEqual("SENT", BayLabel(seal));

            // The game refused it, and the ships come back as they were.
            Follow();
            Assert.AreNotEqual("SENT", BayLabel(seal));
            PressBay(seal);
            PressBay(seal);
            CollectionAssert.AreEqual(new[] { seal, seal }, _sent);
        }

        [Test]
        public void TheMindTerminal_ShowsWhyTheGameRefusedASeal()
        {
            Allow("can_seal");
            var root = new GameObject("MindBerth");
            try
            {
                var terminal = root.AddComponent<TacSimMindTerminal>();
                terminal.BuildTerminalUi();
                terminal.BindClient(_server.Client);
                void Say(string words)
                {
                    _server.Deliver("sys", $@"[{{""text"":""{words}""}}]");
                    _server.Pass(AnsweredMs);
                }
                terminal.SwitchTab(MindTerminalTab.HoldingsAndSealing);
                terminal.SetTerminalOpen(true);
                Say("Your license renews in 4 days.");
                StringAssert.DoesNotContain("renews", terminal.StatusBanner);

                root.GetComponentsInChildren<InputField>(true).Single(box => box.gameObject.name == "Input_License #").text = "21";
                var seal = root.GetComponentsInChildren<Button>(true).Single(button => button.gameObject.name == "Btn_Seal");
                seal.onClick.Invoke();
                seal.onClick.Invoke();
                Say("License 21 is not yours.");
                CollectionAssert.AreEqual(new[] { "+ship/mind filed:21 go" }, _server.Commands);
                Assert.AreEqual("License 21 is not yours.", terminal.StatusBanner);

                // The box for an organization goes with it, and is named before anything goes out.
                root.GetComponentsInChildren<InputField>(true).Single(box => box.gameObject.name == "Input_Organization (opt)" && box.transform.parent.name == "ShipMindSealBar").text = "house_kestrel";
                seal.onClick.Invoke();
                StringAssert.Contains("for house_kestrel", terminal.StatusBanner);
                seal.onClick.Invoke();
                _server.Pass(AnsweredMs);
                Assert.AreEqual("+ship/mind filed:21 org=house_kestrel go", _server.Commands.Last());
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void TheMindTerminal_ReadsTheBerthFromTheFeed_AndSendsNothingWhileAGateIsShut()
        {
            string ship = FleetShip.Str("hull_name");
            var root = new GameObject("MindBerth");
            try
            {
                var terminal = root.AddComponent<TacSimMindTerminal>();
                terminal.BuildTerminalUi();
                terminal.BindClient(_server.Client);
                Button Of(string label) => root.GetComponentsInChildren<Button>(true).Single(button => button.gameObject.name == "Btn_" + label);
                void Read() => _server.Pass(AnsweredMs);
                terminal.SwitchTab(MindTerminalTab.HoldingsAndSealing);
                terminal.SetTerminalOpen(true);
                Read();
                CollectionAssert.Contains(_server.Asked, HullsAsk);
                CollectionAssert.IsEmpty(_server.Commands);
                StringAssert.Contains($"No mind is sealed aboard the {ship}.", terminal.BerthTextForTests);
                StringAssert.Contains(FleetShip.Str("seal_blocked_text"), terminal.BerthTextForTests);
                Assert.IsFalse(Of("Seal").interactable);
                Assert.IsFalse(Of("Unseal").interactable);

                Of("Posture: Guard").onClick.Invoke();
                Assert.IsFalse(Of("Posture: Hold").interactable, "until the ship was read again");
                FleetShip["posture"] = JsonNode.FromString("guard");
                FleetShip["mind"] = JsonNode.Parse(@"{""record_unreadable"":false,""state"":""aboard"",""name"":""Line <b>Sentry"",""license_id"":42,""holds_hull"":true}");
                Allow("can_unseal");
                Read();
                StringAssert.Contains("Posture: guard.", terminal.BerthTextForTests);
                StringAssert.Contains("is sealed aboard the " + ship + " under license 42.", terminal.BerthTextForTests);
                StringAssert.DoesNotContain("<b>", terminal.BerthTextForTests);

                Of("Unseal").onClick.Invoke();
                Read();
                CollectionAssert.AreEqual(new[] { "+ship/posture guard" }, _server.Commands);
                StringAssert.StartsWith($"Unseal the mind aboard the {ship}: its claim closes", terminal.StatusBanner);
                Of("Unseal").onClick.Invoke();
                Of("Unseal").onClick.Invoke();
                Read();
                CollectionAssert.AreEqual(new[] { "+ship/posture guard", "+ship/mind off go" }, _server.Commands);

                terminal.SetTerminalOpen(false);
                _server.Asked.Clear();
                _server.Change("port.fleet/hulls");
                Read();
                CollectionAssert.IsEmpty(_server.Asked, "a closed window asks for nothing");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
