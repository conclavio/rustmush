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
    /// <summary>
    /// The Market screen for an organization, renewals, offers and forks, and the Registry's part of the workshop (doc 53 unit
    /// CL.36). The words are in `form_words.json` and `mind_registry_words.json`, which the tests of the web and of the
    /// terminal read too.
    /// </summary>
    public sealed class TacSimMindDealsTests
    {
        private MushWsClient _ws;
        private GameObject _root;
        private TacSimMindTerminal _screen;
        private ulong _seq;

        [SetUp]
        public void Open()
        {
            _seq = 0;
            _ws = new MushWsClient();
            _root = new GameObject("MindDeals");
            _screen = _root.AddComponent<TacSimMindTerminal>();
            _screen.BuildTerminalUi();
            _screen.BindClient(_ws);
            _screen.SetTerminalOpen(true);
            Sent();
        }

        [TearDown]
        public void Close()
        {
            Object.DestroyImmediate(_root);
            _ws.Dispose();
        }

        private static JsonNode Fixture(string name) => RecordedPortServer.Sample("../" + name);
        private static JsonNode Page(string name) => Fixture($"market/{name}.json");

        private List<JsonNode> Sent()
        {
            var frames = new List<JsonNode>();
            while (_ws.TryDequeueOutbound(out string raw)) frames.Add(JsonNode.Parse(raw));
            return frames;
        }

        /// <summary>The typed requests that went out, without the asks for pages.</summary>
        private string[] Requests() => Sent().Where(frame => frame.Str("t") == "invoke").Select(frame =>
        {
            var request = frame["d"]["request"]["request"];
            return (request["action"].IsObject ? request["action"] : request).ToJson();
        }).ToArray();

        private void Show(string feed, JsonNode data)
        {
            var d = RecordedPortServer.Object(("feed", JsonNode.FromString(feed)), ("kind", JsonNode.FromString("keyframe")), ("data", data));
            _ws.InjectSyntheticEnvelope(MushProtocol.ParseEnvelope(RecordedPortServer.Object(("seq", JsonNode.FromULong(++_seq)), ("ts", JsonNode.FromLong(1000)), ("t", JsonNode.FromString("panel")), ("d", d)).ToJson()));
            _ws.PumpMainThread();
        }

        private static string Label(Button button) => button.GetComponentInChildren<Text>(true).text;

        private void Press(string label, int row = 0) =>
            _root.GetComponentsInChildren<Button>(true).Where(button => button.gameObject.activeSelf && Label(button) == label).ElementAt(row).onClick.Invoke();

        private InputField Box(string hint, int at = 0) => _root.GetComponentsInChildren<InputField>(true).Where(input => input.gameObject.name == "Input_" + hint).ElementAt(at);

        private void ShowOwner(long? organization, params string[] acts)
        {
            var page = Page("owner_page");
            page["organization"] = organization.HasValue ? JsonNode.FromLong(organization.Value) : JsonNode.Null;
            page["rows"][0]["actions"] = JsonNode.NewArray();
            foreach (string act in acts) page["rows"][0]["actions"].Add(JsonNode.FromString(act));
            Show("mind.holdings", page);
        }

        [Test]
        public void TheScreen_HasTheSentencesOfTheOtherClients()
        {
            var words = Page("form_words");
            var said = words["sentences"];
            // This screen has no keys, so it says the rest of the way on in its own words.
            StringAssert.StartsWith(said.Str("YOURS_ALONE").Split('.')[0], TacSimMindTerminal.YoursAlone);
            StringAssert.StartsWith(words["texts"].Str("acts_for").Split('.')[0], TacSimMindTerminal.ActsFor(30));
            foreach (var (name, sentence) in new[]
            {
                ("NOT_FORKABLE", TacSimMindTerminal.NotForkable), ("NO_ORGANIZATION", TacSimMindTerminal.NoOrganization), ("NO_QUOTE", TacSimMindTerminal.NoQuote),
                ("NO_RENEWAL_PRICE", TacSimMindTerminal.NoRenewalPrice), ("NO_FORK_NAME", TacSimMindTerminal.NoForkName), ("ATTEST_NOTE", TacSimMindTerminal.AttestNote),
                ("FORK_NOTE", TacSimMindTerminal.ForkNote), ("MORE_OFFERS", TacSimMindTerminal.MoreOffers)
            }) Assert.AreEqual(said.Str(name), sentence, name);
            Assert.AreEqual(words["titles"].Str("attest"), TacSimMindTerminal.AttestTitle(new MindHoldingRowView { FiledId = 7, Name = "Drift Kestrel" }));
            Assert.AreEqual(words["titles"].Str("fork"), TacSimMindTerminal.ForkTitle(new MindHoldingRowView { LicenceId = 41, Name = "Kestrel Line" }));
            Assert.AreEqual(words["texts"].Str("buys_for"), TacSimMindTerminal.BuysFor(30).Trim());
            Assert.AreEqual(words["texts"].Str("renewal_offer"), TacSimMindTerminal.RenewalOfferText(new MindRenewalOfferView { PriceText = "21.00cr", TermDays = 90, LeftIcSeconds = 100_000 }));
            Assert.AreEqual(words["texts"].Str("license_offer"), TacSimMindTerminal.LicenseOfferText(new MindLicenseOfferView { Licence = 12, PriceText = "9.00cr", ExpiresInSeconds = 60 }));
        }

        [Test]
        public void TheWorkshop_AsksTheRegistryAsTheOtherClientsDo()
        {
            foreach (var of in Fixture("mind_registry_words.json")["cases"].AsArray())
            {
                var form = of["form"];
                string Field(string name) => form.Str(name, string.Empty);
                var act = TacSimMindRegistry.ActOf(of.Str("kind"), Field("name"), Field("revision"), Field("charter"), Field("filed"), Field("hulls"), Field("text"));
                Assert.AreEqual((of["request"].IsObject ? of["request"].ToJson() : null, of.Str("names", string.Empty), of.Str("missing", string.Empty)),
                    (act.Request?.ToJson(), act.Names, act.Missing), of.ToJson());
            }
        }

        [Test]
        public void AFiling_TakesTheNewestSavedRevision_AndAsksTwice()
        {
            _screen.SwitchTab(MindTerminalTab.Workshop, autoRefresh: false);
            Press("Rate");
            CollectionAssert.IsEmpty(Requests());
            Assert.AreEqual("Open a mind of yours and name one of its saved revisions.", _screen.StatusBanner);
            _screen.HandleInvokeResult(1, "mind", JsonNode.Parse(@"{""status"":""read"",""name"":""scout"",""base"":{""edit"":5,""revision"":4},""draft"":{""source"":""""},""diagnostics"":[]}"));
            Press("Rate");
            CollectionAssert.AreEqual(new[] { @"{""op"":""rate"",""name"":""scout"",""revision"":""4""}" }, Requests());
            Press("File");
            CollectionAssert.IsEmpty(Requests());
            Assert.AreEqual("File scout@4 under the charter scout. The Registry takes its filing fee, and the server does not say how much that is.", _screen.StatusBanner);
            Press("CONFIRM");
            CollectionAssert.AreEqual(new[] { @"{""op"":""file"",""name"":""scout"",""revision"":""4"",""charter_name"":null}" }, Requests());
        }

        [Test]
        public void TheOwnersLicense_IsRenewed_AndAnOpenLicenseForked()
        {
            Press("Renew Owner's");
            Assert.AreEqual("Select a row first.", _screen.StatusBanner);
            ShowOwner(null, "publish", "attest");
            Press("Select");
            Press("Renew Owner's");
            Press("CONFIRM");
            CollectionAssert.AreEqual(new[] { @"{""act"":""attest"",""filed"":7}" }, Requests());

            Show("mind.holdings", Page("paid_page"));
            Press("Select", 1);
            Press("Fork");
            Assert.AreEqual(TacSimMindTerminal.NotForkable, _screen.StatusBanner);
            Press("Select");
            Press("Fork");
            Assert.AreEqual(TacSimMindTerminal.NoForkName, _screen.StatusBanner);
            Box("Fork name").text = " Kestrel Two ";
            Press("Fork");
            Press("CONFIRM");
            CollectionAssert.AreEqual(new[] { @"{""act"":""fork"",""licence"":41,""name"":""Kestrel Two""}" }, Requests());
        }

        [Test]
        public void ALicenseIsOffered_AndAnOfferTaken_OnlyWithItsPrice()
        {
            var paid = Page("paid_page");
            paid["offers"] = JsonNode.Parse(@"[{""licence"":12,""price_minor"":""900"",""price_text"":""9.00cr"",""expires_in_seconds"":60}]");
            Show("mind.holdings", paid);
            Assert.AreEqual("12", Box("Offered #").text);
            Press("Select");
            Press("Offer");
            CollectionAssert.IsEmpty(Requests());
            Box("Player").text = "Vex";
            Box("Price cr").text = "9.00";
            Press("Offer");
            StringAssert.Contains("Offer license 41: Kestrel Line to Vex for 9.00cr.", _screen.StatusBanner);
            Press("CONFIRM");
            // With no price it asks for the terms.
            Press("Accept");
            Box("Price, or none").text = "9.00";
            Press("Accept");
            Press("CONFIRM");
            CollectionAssert.AreEqual(new[]
            {
                @"{""act"":""resell"",""licence"":41,""player"":""Vex"",""price"":""9.00""}",
                @"{""act"":""resell_accept"",""licence"":12,""price"":null}",
                @"{""act"":""resell_accept"",""licence"":12,""price"":""9.00""}"
            }, Requests());
        }

        /// <summary>The number of the last request that went out.</summary>
        private ulong LastRequest() => Sent().Last(frame => frame.Str("t") == "invoke")["d"].ULong("id", 0);

        private int PagesAsked() => Sent().Count(frame => frame.Str("t") == "req");

        [Test]
        public void WhatTheBuyerNeeds_IsShownOnceTheServerTookTheOffer_AndStays()
        {
            const string needs = "Vex accepts it here with the license number 41 and the price 9.00.";
            bool Shown() => _root.GetComponentsInChildren<Text>(true).Any(text => text.text.Contains(needs));
            Show("mind.holdings", Page("paid_page"));
            Press("Select");
            Box("Player").text = "Vex";
            Box("Price cr").text = "9.00";
            foreach (bool taken in new[] { false, true })
            {
                Press("Offer");
                Press("CONFIRM");
                Assert.IsFalse(Shown());
                _screen.HandleInvokeResult(LastRequest(), "mind", JsonNode.Parse(taken ? @"{""status"":""staged"",""line"":""Offered.""}" : @"{""status"":""error"",""code"":""refused"",""message"":""No such player.""}"));
                Show("mind.holdings", Page("paid_page"));
                Assert.AreEqual(taken, Shown());
            }
            Press("Select", 1);
            Assert.IsFalse(Shown());
        }

        [Test]
        public void AReceipt_AsksForThePagesAgain_WhileTheyAreOnTheScreen()
        {
            void Receipt(string commit)
            {
                _ws.InjectSyntheticEnvelope(MushProtocol.ParseEnvelope($@"{{""seq"":{++_seq},""ts"":1000,""t"":""view"",""d"":{{""view"":""resolution.outcome"",""schema_version"":1,""generation"":{_seq},""sequence"":1,""commit"":""{commit}"",""data"":{{""schema_version"":1,""commit"":""{commit}""}}}}}}"));
                _ws.PumpMainThread();
            }
            _screen.SwitchTab(MindTerminalTab.Market, autoRefresh: false);
            var market = Page("market_page");
            string code = market["rows"][0].Str("code");
            market["own"]["quotes"] = JsonNode.NewArray();
            Show("mind.market", market);
            Press("Quote");
            _screen.HandleInvokeResult(LastRequest(), "mind", JsonNode.Parse(@"{""status"":""staged"",""line"":""Asked for a quote.""}"));
            Assert.AreEqual(2, PagesAsked());
            // The answer to that was read before the quote was committed.
            Show("mind.market", market);
            Receipt("00000000000010000000000000000001");
            Assert.AreEqual(2, PagesAsked());
            Receipt("00000000000020000000000000000002");
            Assert.AreEqual(2, PagesAsked());
            market["own"] = Page("market_page")["own"];
            market["own"]["quotes"][0]["code"] = JsonNode.FromString(code);
            Show("mind.market", market);
            Press("Pay");
            StringAssert.Contains($"for listing {code}", _screen.StatusBanner);

            _screen.SwitchTab(MindTerminalTab.Workshop, autoRefresh: false);
            Receipt("00000000000030000000000000000003");
            Assert.AreEqual(0, PagesAsked());
        }

        [Test]
        public void ForAnOrganization_ItReadsAndActs_AndOffersNothingThatIsForThePlayerAlone()
        {
            Box("Organization #").text = "the guild";
            Press("Act For");
            Assert.AreEqual(TacSimMindTerminal.NoOrganization, _screen.StatusBanner);
            Box("Organization #").text = "30";
            Press("Act For");
            CollectionAssert.AreEqual(new[] { 30L, 30L }, Sent().Where(frame => frame.Str("t") == "req").Select(frame => frame["d"]["q"]["d"].Long("organization")));

            // A page that was asked for before the choice is not shown.
            Show("mind.market", Page("market_page"));
            Assert.IsNull(_screen.MarketPage);
            ShowOwner(30, "attest");
            Press("Select");
            foreach (string label in new[] { "Offer", "Fork", "List", "Accept" })
            {
                Press(label);
                Assert.AreEqual(TacSimMindTerminal.YoursAlone, _screen.StatusBanner, label);
            }
            Press("Renew Owner's");
            Press("CONFIRM");
            CollectionAssert.AreEqual(new[] { @"{""act"":""attest"",""filed"":7,""organization"":30}" }, Requests());
            _screen.ResetSessionState();
            Assert.IsNull(_screen.Organization);
        }

        [Test]
        public void NothingIsPaidWhosePriceIsNotOnTheScreen()
        {
            var market = Page("market_page");
            string code = market["own"]["quotes"][0].Str("code"), price = market["own"]["quotes"][0].Str("price_text");
            Show("mind.market", market);
            Press("Pay Quote");
            StringAssert.Contains($"Pay {price} for listing {code}", _screen.StatusBanner);
            Press("CONFIRM PAY");
            CollectionAssert.AreEqual(new[] { $@"{{""act"":""pay"",""code"":""{code}""}}" }, Requests());
            market["own"]["quotes"][0]["code"] = market["rows"][0]["code"];
            market["own"]["quotes"][0]["expired"] = JsonNode.FromBool(true);
            Show("mind.market", market);
            Press("Pay");
            Assert.AreEqual(TacSimMindTerminal.NoQuote, _screen.StatusBanner);

            var paid = Page("paid_page");
            Show("mind.holdings", paid);
            Press("Pay Renew");
            Assert.AreEqual(TacSimMindTerminal.NoRenewalPrice, _screen.StatusBanner);
            paid["rows"][0]["renewal_offer"] = JsonNode.Parse(@"{""price_minor"":""2100"",""price_text"":""21.00cr"",""term_days"":90,""expires_ic"":9,""expires_in_ic_seconds"":100000}");
            Show("mind.holdings", paid);
            Press("Pay Renew");
            StringAssert.Contains("The offer: 21.00cr for 90 IC days, open for 2 more IC days.", _screen.StatusBanner);
            CollectionAssert.IsEmpty(Requests());
            Press("CONFIRM PAY");
            CollectionAssert.AreEqual(new[] { @"{""act"":""renew_pay"",""licence"":41}" }, Requests());
        }

        [Test]
        public void ALineThatNamesAMind_IsShownOnlyAfterACommandOfTheBerth()
        {
            void Say(string words)
            {
                _ws.InjectSyntheticEnvelope(MushProtocol.ParseEnvelope($@"{{""seq"":{++_seq},""ts"":1000,""t"":""sys"",""d"":[{{""text"":""{words}""}}]}}"));
                _ws.PumpMainThread();
            }
            Say("Your license renews in 4 days.");
            StringAssert.DoesNotContain("renews", _screen.StatusBanner);
            _screen.UnsealShipMind();
            Say("The Phoenix has no mind sealed.");
            Assert.AreEqual("The Phoenix has no mind sealed.", _screen.StatusBanner);
        }
    }
}
