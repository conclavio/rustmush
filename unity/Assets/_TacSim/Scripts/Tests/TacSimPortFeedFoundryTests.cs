using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The relay foundry and the relief cruiser on their feed (doc 53c unit CL.59), in a whole client that talks to the
    /// recorded server. The twins are `TacsimSquadFoundry.test.ts` and the terminal's `squad_desk/foundry_tests.rs`.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string AskFoundry = @"port.network {""sections"":[""relay_foundry"",""relay_fleet""]}";
        private const string Shut = "<color=#FFCC66>";

        private string Works => Squad.FoundryRowsForTests.Shown;
        private JsonNode Foundry => _server.Frames["port.network"]["relay_foundry"];
        private JsonNode Fleet => _server.Frames["port.network"]["relay_fleet"];

        /// <summary>The number of a half of the player's pairs in the sample, in the order of the list.</summary>
        private static string Half(int at) => Sample("port_network_foundry.json")["relay_foundry"]["pairs"]["rows"].AsArray()
            .SelectMany(pair => pair["halves"].AsArray()).ElementAt(at).Str("id");

        /// <summary>The player stands at the foundry as its official, owns three pairs and commands the cruiser.</summary>
        private void AsOfficial()
        {
            var seen = Sample("port_network_foundry.json");
            foreach (string section in new[] { "relay_foundry", "relay_fleet" }) _server.Frames["port.network"][section] = seen[section];
        }

        private void OpenFoundry()
        {
            OpenClient();
            Open(SocialModalTab.QuartersRelay);
        }

        [Test]
        public void NobodyButAnOfficialReadsTheCountsOfTheFoundry_AndNotZeroEither()
        {
            OpenFoundry();
            StringAssert.StartsWith("<b>Lunar entanglement foundry</b> <color=#66EEAA>[in service]</color>\nIt stands at Visiting Berth Gallery, and Concord Orbital Access runs it.\nYou have no relay pair.\nYou see no installed relay half here.\n", Works);
            foreach (string label in new[] { "ISSUE STOCK", "COLLECT", "LOAD", "UNLOAD", "DISCOVER", "REFIT" })
                CollectionAssert.IsEmpty(Squad.FoundryRowsForTests.Buttons(label), label);
            StringAssert.Contains($"{Shut}FUND FLEET: Fleet treasury authority required</color>", Works);
            Assert.IsFalse(Squad.FoundryRowsForTests.Buttons("FUND FLEET").Single().interactable);

            AsOfficial();
            _server.Change("port.network/relay_foundry");
            Answered();
            StringAssert.Contains("Blanks: 0 received, 8 of 13 issued.\nPairs made: 3 of 13.\nThe starting blanks are issued.\n" + Shut + $"ISSUE STOCK: {Foundry.Str("issue_stock_blocked_text")}</color>", Works);
        }

        [Test]
        public void TheOwnerOfAPairCollectsIt_AndAnOfficialWhoOwnsNoneHasNoButton()
        {
            AsOfficial();
            OpenFoundry();
            StringAssert.Contains($"<b>Pair wo#00000000000000d1</b> <color=#66EEAA>[waits for you at the foundry]</color>\n<b>Pair wo#00000000000000d2</b> <color=#8EB0CA>[collected]</color>\n<b>Your half {Half(0)}</b> <color=#66EEAA>[installed]</color>\nAt Visiting Berth Gallery.\n<b>Your half {Half(1)}</b> <color=#8EB0CA>[not installed]</color>\nAt Visiting Berth Gallery.\n", Works);
            // The one that stands installed has no act.
            Assert.AreEqual(3, Squad.FoundryRowsForTests.Buttons("LOAD").Count);
            Squad.FoundryRowsForTests.Buttons("LOAD")[1].onClick.Invoke();
            Press("COLLECT");
            CollectionAssert.AreEqual(new[] { $"+relaypair/load {Half(2)}", "+relaypair/collect wo#00000000000000d1" }, _sent);
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { AskFoundry }, _server.Asked);

            Set(Foundry, "pairs", @"{""rows"":[],""total"":0,""truncated"":false,""record_unreadable"":false}");
            _server.Change("port.network/relay_foundry");
            Answered();
            StringAssert.Contains("Blanks: 0 received, 8 of 13 issued.", Works);
            CollectionAssert.IsEmpty(Squad.FoundryRowsForTests.Buttons("COLLECT"));
        }

        [Test]
        public void AHalfAboardIsUnloaded_AndNothingIsSaidOfOneThatIsNotThePlayers()
        {
            Set(Foundry["pairs"], "rows", @"[{""work_order"":""wo#00000000000000d2"",""state"":""collected"",""can_collect"":null,""halves"":[{""id"":""#900"",""place_name"":""Long Vigil"",""is_aboard"":true,""is_installed"":false,""can_load"":false,""can_unload"":true}]}]");
            OpenFoundry();
            StringAssert.Contains("<b>Your half #900</b> <color=#8EB0CA>[aboard]</color>\nAboard the Long Vigil.", Works);
            foreach (string word in new[] { "other half", "missing", "lost", "half 1", "#899" }) StringAssert.DoesNotContain(word, Works);
            Press("UNLOAD");
            CollectionAssert.AreEqual(new[] { "+relaypair/unload #900" }, _sent);
        }

        [Test]
        public void SomebodyAtOneEndOfAPairDiscoversIt_AndReadsNothingOfTheOther()
        {
            _server.Frames["port.network"]["relay_foundry"]["mounts_here"] = Sample("port_network_foundry.json")["relay_foundry"]["mounts_here"];
            OpenFoundry();
            StringAssert.Contains("<b>Relay pair 00000000000000d2 half 1 (5 tonnes)</b> <color=#8EB0CA>[installed here]</color>\nDiscover files what you see here as intelligence.\nThe first discovery of a pair also puts it in the public chronicle for good, with your name, and advances the Concord's campaign against private pairs.\n", Works);
            foreach (string word in new[] { "half 2", Half(1), "other half" }) StringAssert.DoesNotContain(word, Works);
            Press("DISCOVER");
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains($"Press again to send: puts this pair in the public chronicle for good, with your name. +relaypair/discover {Half(0)}", Works);
            Press("CONFIRM DISCOVER");
            CollectionAssert.AreEqual(new[] { $"+relaypair/discover {Half(0)}" }, _sent);
        }

        [TestCase("ISSUE STOCK", "the foundry issues its starting blanks once.", "+relaypair/stock")]
        [TestCase("FUND FLEET", "pledges 6 payments of 10000.00cr from the Fleet treasury, the first one now.", "+relayfleet/fund")]
        [TestCase("POSTMASTER CONSENT", "records the Postmaster's consent for good.", "+relayfleet/consent yes")]
        [TestCase("REMOVE PAIR", "takes the relay pair out of the Long Vigil, and she cannot relay until it is fitted again.", "+relayfleet/remove")]
        public void WhatSpendsOrEndsTakesASecondPress_AndGoesOutOnce(string label, string names, string command)
        {
            AsOfficial();
            Set(Foundry, "can_issue_stock", "true");
            Set(Fleet, "can_consent", "true");
            Set(Fleet, "can_remove", "true");
            OpenFoundry();
            Press(label);
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains($"Press again to send: {names} {command}", Works);
            Press("CONFIRM " + label);
            CollectionAssert.AreEqual(new[] { command }, _sent);
            Assert.IsFalse(Squad.FoundryRowsForTests.Buttons("SENT").Single().interactable);
            _server.Pass(AnsweredMs);
            CollectionAssert.AreEqual(new[] { AskFoundry }, _server.Asked);
            CollectionAssert.IsEmpty(Squad.FoundryRowsForTests.Buttons("SENT"));
        }

        [Test]
        public void TheFirstRefitBindsThePairForGood_AndTheSameOneGoesBackOnOnePress()
        {
            AsOfficial();
            OpenFoundry();
            StringAssert.Contains($"<b>Pair wo#00000000000000d2</b> <color=#8EB0CA>[both halves are yours]</color>\n{Shut}REFIT: Refit needs both titled, usable halves", Works);
            Squad.FoundryRowsForTests.Buttons("REFIT")[1].onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains("Press again to send: binds pair wo#00000000000000d3 to the Long Vigil for good. +relayfleet/refit wo#00000000000000d3", Works);
            Set(Fleet, "is_refitted", "true");
            Feeds.Refresh("port.network", "relay_fleet");
            Answered();
            StringAssert.Contains("Her relay pair has been taken out, and only that one can go back.", Works);
            Squad.FoundryRowsForTests.Buttons("REFIT")[1].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+relayfleet/refit wo#00000000000000d3" }, _sent);
        }

        [Test]
        public void TheCruiserSaysHowFarTheProgramIs_AndWhetherSheRelaysOnlyToThoseWhoMayKnow()
        {
            long now = _server.Frames["port.network"].Long("now_ic");
            Set(Fleet["payments"], "next_ic", (now + 30 * 86_400).ToString());
            OpenFoundry();
            StringAssert.Contains("<b>A Half Afloat: the relief cruiser Long Vigil</b> <color=#66EEAA>[0 of 8 steps]</color>\nPayments: 0 of 6, 10000.00cr each. The next one is due in 1d.\n", Works);
            StringAssert.Contains("The Postmaster has not consented yet.\n", Works);
            StringAssert.Contains("No relay pair has been fitted to her yet.\nShe does not relay now.\n", Works);

            Set(Fleet, "is_refitted", "true");
            Set(Fleet, "is_mounted", "true");
            Set(Fleet, "is_relaying", "null");
            Set(Fleet, "consent_given", "true");
            Set(Fleet, "repair_text", @"""Fleet front missing""");
            Set(Fleet["payments"], "next_ic", now.ToString());
            Feeds.Refresh("port.network", "relay_fleet");
            Answered();
            StringAssert.Contains("steps]</color>\nThe program stands still: Fleet front missing\nPayments: 0 of 6, 10000.00cr each. The next one is due now.\n", Works);
            StringAssert.Contains("The Postmaster has consented.\n", Works);
            StringAssert.Contains($"Her relay pair is mounted.\n{Shut}REMOVE PAIR:", Works);
        }

        [Test]
        public void WhatTheServerDoesNotSayOfTheFoundryIsUnknown()
        {
            _server.Frames["port.network"]["relay_foundry"] = JsonNode.NewObject();
            _server.Frames["port.network"]["relay_fleet"] = JsonNode.NewObject();
            OpenFoundry();
            StringAssert.StartsWith("<b>unknown</b> <color=#8EB0CA>[state: unknown]</color>\nIt stands at unknown, and unknown runs it.\nBlanks: unknown received, unknown of unknown issued.\nPairs made: unknown of unknown.\nWhether the starting blanks are issued: unknown\n" + Shut + "ISSUE STOCK: The server did not say whether you can.</color>\nYour relay pairs: What is in this list is unknown.\nInstalled here: What is in this list is unknown.\n", Works);
            StringAssert.Contains("Whether a relay pair has been fitted to her: unknown\nWhether she relays: unknown\n", Works);

            Set(Foundry, "is_commissioned", "false");
            Set(Foundry, "facility_name", "null");
            Set(Foundry, "pairs", @"{""rows"":[],""total"":null,""truncated"":false,""record_unreadable"":true}");
            _server.Frames["port.network"]["relay_fleet"] = JsonNode.Null;
            Squad.ApplyRoom("#50");
            _server.Pass(AnsweredMs);
            CollectionAssert.Contains(_server.Asked, AskFoundry);
            StringAssert.StartsWith("<b>The lunar relay foundry</b> <color=#FFCC66>[not commissioned yet]</color>\nA record cannot be read, so there can be more.\n", Works);
            StringAssert.Contains("There is no relief program.", Works);
            CollectionAssert.IsEmpty(_sent);
        }
    }
}
