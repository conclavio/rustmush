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

namespace TacSim.Tests
{
    /// <summary>What is offered, in the log and in the window of a talk (board Frame-place and Frame-states-1).</summary>
    [TestFixture]
    internal sealed class TacSimOfferPanelTests
    {
        private const float Room = 400f;
        private readonly List<string> _sent = new List<string>();
        private GameObject _root;
        private TacSimKitDesk _desk;
        private TacSimOfferPanel _panel;
        private string _whyNot;
        private string _time;
        private bool _isOpen;
        private float _room;
        private float _height;
        private IReadOnlyList<string> _hidden;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("Log", typeof(RectTransform));
            _sent.Clear();
            (_whyNot, _time, _isOpen, _room, _hidden) = (null, "8 min left", true, Room, null);
            var slot = TacSimBarParts.Box(_root.transform, "OfferSlot");
            _desk = new TacSimKitDesk(_sent.Add, () => _whyNot);
            _panel = new TacSimOfferPanel(slot, null, _desk, ids => _hidden = ids, () => _isOpen = true, Draw, ends => ends == null || ends.IsNull ? string.Empty : _time);
            _desk.OnChanged += Draw;
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            UnityEngine.Object.DestroyImmediate(_root);
        }

        private void Draw() => _height = _panel.Draw(_isOpen, _room);

        private static readonly JsonNode Ends = JsonNode.Parse(@"{""clock"":""utc"",""at"":991}");

        private static TacSimOfferButton Offer(int id, string kind = "Quote", bool twice = false, long? minor = 45_000, bool ends = true) => new TacSimOfferButton
        {
            Id = $"offer:{id}", Command = $"+offer/take {id}", Names = $"Buy offer {id}", Twice = twice, Gate = new PortGateButton(true, true, null),
            Act = "Accept", Kind = kind, Subject = $"thing {id}", Detail = "at Ceres", Mark = TacSimMark.Dot, Ends = ends ? Ends : JsonNode.Null,
            Figure = minor == null ? null : "450.00cr", FigureMinor = minor, Money = minor == null ? TacSimOfferMoney.None : TacSimOfferMoney.Out,
        };

        private void Hear(params TacSimOfferButton[] offers)
        {
            _panel.Hear(offers, offers.Select(offer => offer.Id).ToList());
            Draw();
        }

        private Button Named(string name) => _root.GetComponentsInChildren<Button>(true).Single(one => one.name == name);
        private bool IsSeen(string name) => _root.GetComponentsInChildren<Transform>(true).Any(one => one.name == name && one.gameObject.activeInHierarchy);
        private string WordOf(string button) => Named(button).GetComponentInChildren<Text>(true).text;
        private string[] Words => _root.GetComponentsInChildren<Text>(true).Where(text => text.gameObject.activeInHierarchy && text.text.Length > 0).Select(text => text.text).ToArray();
        private TacSimKitButton Act(int id) => _panel.Rows.ButtonOf($"offer:{id}");

        [Test]
        public void OneOfferTwoOffersAndMore_AreAsHighAsOnTheBoard()
        {
            Draw();
            Assert.AreEqual((0f, false), (_height, _panel.IsVisible));
            Hear(Offer(1));
            Assert.AreEqual(77f, _height);
            CollectionAssert.Contains(Words, "Offers · 1");
            Assert.IsFalse(IsSeen("OffersMore"));
            Hear(Offer(1), Offer(2));
            Assert.AreEqual(118f, _height);
            Hear(Offer(1), Offer(2), Offer(3));
            Assert.AreEqual((152f, "1 more offer"), (_height, WordOf("OffersMore")));
            Hear(Enumerable.Range(1, 7).Select(id => Offer(id)).ToArray());
            Assert.AreEqual((152f, "5 more offers"), (_height, WordOf("OffersMore")));
            CollectionAssert.AreEqual(new[] { "Quote · thing 1 | at Ceres · 8 min left | Accept 450 cr", "Quote · thing 2 | at Ceres · 8 min left | Accept 450 cr" }, _panel.Shown);
        }

        [Test]
        public void TheOthersOpenInPlace_Scroll_AndCloseAgain()
        {
            _room = 234f;
            Hear(Enumerable.Range(1, 7).Select(id => Offer(id, twice: true)).ToArray());
            Named("OffersMore").onClick.Invoke();
            Assert.AreEqual((234f, "Show fewer", 7), (_height, WordOf("OffersMore"), _panel.Shown.Count));
            var pane = _root.GetComponentsInChildren<ScrollRect>(true).Single();
            Assert.AreEqual(7 * 33f + 6 * 8f, pane.content.sizeDelta.y);
            // The deed of the last one is under what the pane shows, and comes up.
            Assert.AreEqual(0f, pane.content.anchoredPosition.y);
            Act(7).Button.onClick.Invoke();
            Assert.Greater(pane.content.anchoredPosition.y, 0f);
            pane.content.anchoredPosition = new Vector2(0f, 10f);
            Draw();
            Assert.AreEqual(10f, pane.content.anchoredPosition.y, "the player scrolled back");
            Named("OffersMore").onClick.Invoke();
            Assert.AreEqual((152f, 2, 0f), (_height, _panel.Shown.Count, pane.content.anchoredPosition.y));

            Named("OffersMore").onClick.Invoke();
            Hear(Offer(1), Offer(2));
            Hear(Offer(1), Offer(2), Offer(3));
            Assert.AreEqual(2, _panel.Shown.Count, "a list that got short is closed");
        }

        [Test]
        public void TheLowLogHasOneLine_AndNoAct()
        {
            _isOpen = false;
            Hear(Offer(1, "Passage"), Offer(2), Offer(3, "Hire"), Offer(4, "Survey"), Offer(5, "Core"), Offer(6, "Quest"), Offer(7, "Seat"));
            Assert.AreEqual(43f, _height);
            CollectionAssert.AreEqual(new[] { "Offers · 7: Passage, Quote and 5 more" }, _panel.Shown);
            Assert.IsFalse(IsSeen("RowAct"));
            Named("OffersShow").onClick.Invoke();
            Assert.AreEqual((true, 152f), (_isOpen, _height));

            // The player made the list whole and then the log low: next time it starts with two again.
            Named("OffersMore").onClick.Invoke();
            _isOpen = false;
            Draw();
            Named("OffersShow").onClick.Invoke();
            Assert.AreEqual(2, _panel.Shown.Count);

            _room = TacSimOfferPanel.LeastRoom - 1f;
            Draw();
            Assert.AreEqual(43f, _height, "a high log without room for a row has the line too");
        }

        [TestCase("Passage", "Passage")]
        [TestCase("Passage", "Passage Passage")]
        [TestCase("Hire and Survey", "Hire Survey Hire")]
        [TestCase("Passage, Quote and 5 more", "Passage Quote Hire Hire Survey Core Seat")]
        [TestCase("Hire, Quote and 1 more", "Hire Hire Quote Seat")]
        public void TheLineNamesTwoKinds_AndCountsTheOthers(string line, string kinds) =>
            Assert.AreEqual(line, TacSimOfferPanel.KindsLine(kinds.Split(' ').Select((kind, id) => Offer(id, kind)).ToList()));

        [Test]
        public void HideTakesAllThatStand_AlsoThoseBehindThePill()
        {
            Hear(Enumerable.Range(1, 7).Select(id => Offer(id)).ToArray());
            Named("OffersHide").onClick.Invoke();
            CollectionAssert.AreEqual(Enumerable.Range(1, 7).Select(id => $"offer:{id}"), _hidden);
            CollectionAssert.IsEmpty(_sent, "nothing is declined");
        }

        [Test]
        public void AnOfferThatSpendsAsksInItsRow_AndTheFirstPressBelongsToItsId()
        {
            Hear(Offer(1, twice: true), Offer(2));
            Act(1).Button.onClick.Invoke();
            Assert.AreEqual("Quote · thing 1 | at Ceres · 8 min left | Confirm 450 cr | Press again to send: Buy offer 1", _panel.Shown[0]);
            Assert.AreEqual(118f + 4f + 17f, _height);
            // The same offer with another number is another offer, though its command and its words are the same.
            var again = Offer(1, twice: true);
            again.Id = "offer:9";
            Hear(again, Offer(2));
            StringAssert.DoesNotContain("Confirm", _panel.Shown[0]);
            Time.unscaledTime += TacSimKitDesk.HoldSeconds;
            Act(9).Button.onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            Act(9).Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+offer/take 1" }, _sent);
        }

        /// <summary>
        /// The rows stand on a fixed foot, so the line of an offer moves those above it by its height when it comes and when it goes, and
        /// so does a row.
        /// The button of another offer lies under the mouse then, and once took the second click of a double click.
        /// </summary>
        [Test]
        public void WhenTheRowsHaveMoved_NoOtherOfferTakesAPressForAMoment()
        {
            void Click(int id) => Act(id).Button.onClick.Invoke();
            void Moment() => Time.unscaledTime += TacSimKitDesk.HoldSeconds;
            Hear(Offer(1, "Passage"), Offer(2, twice: true), Offer(3, "Passage"));
            Click(2);
            Click(1);
            Named("OffersHide").onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            Assert.IsNull(_hidden);
            Click(2);
            CollectionAssert.AreEqual(new[] { "+offer/take 2" }, _sent, "the one that was pressed waits for nothing");
            Click(1);
            Named("OffersHide").onClick.Invoke();
            Assert.AreEqual(1, _sent.Count, "sent");
            Assert.IsNull(_hidden);
            Moment();
            // Its row goes when the server has the answer.
            Hear(Offer(1, "Passage"), Offer(3, "Passage"));
            Click(1);
            Assert.AreEqual(1, _sent.Count, "gone");
            Moment();

            // One that comes, or that runs out, moves them as well, and the new one waits too.
            Hear(Offer(4, twice: true), Offer(1, "Passage"));
            Click(1);
            Click(4);
            Assert.AreEqual(1, _sent.Count, "came");
            Assert.IsFalse(_desk.IsArmed(Offer(4, twice: true).ForKit()));
            Moment();
            Click(4);
            Hear(Offer(5, "Passage"), Offer(4, twice: true));
            Click(5);
            Assert.AreEqual(1, _sent.Count, "came while another waited");
            Click(4);
            Assert.AreEqual("+offer/take 4", _sent[1], "what waits for its second press gets it");
            Moment();
            _sent.RemoveAt(1);
            Hear(Offer(4, twice: true), Offer(1, "Passage"));
            Moment();
            Time.unscaledTime += TacSimKitDesk.SentSeconds;
            Click(4);
            Time.unscaledTime += TacSimSecondPress.WindowSeconds + 0.1f;
            TacSimSecondPress.Tick();
            Click(1);
            Assert.AreEqual(1, _sent.Count, "fallen back");
            Moment();
            Click(1);
            CollectionAssert.AreEqual(new[] { "+offer/take 2", "+offer/take 1" }, _sent);
            Named("OffersHide").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "offer:4", "offer:1" }, _hidden);
        }

        [Test]
        public void APlainOfferGoesOnce_UntilItIsGoneOrFiveSecondsAreOver()
        {
            Hear(Offer(1), Offer(2));
            Act(1).Button.onClick.Invoke();
            Act(1).Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+offer/take 1" }, _sent);
            StringAssert.EndsWith("| Sent", _panel.Shown[0]);
            Assert.IsTrue(Act(2).Button.interactable);
            // The server refused it, and then no new list comes.
            Time.unscaledTime += TacSimKitDesk.SentSeconds + 0.1f;
            _desk.Tick();
            StringAssert.EndsWith("| Accept 450 cr", _panel.Shown[0]);
            // One that went away and came back is new.
            Act(1).Button.onClick.Invoke();
            Hear(Offer(2));
            Hear(Offer(1), Offer(2));
            StringAssert.EndsWith("| Accept 450 cr", _panel.Shown[0]);
        }

        [Test]
        public void AnOfferWhoseRowIsReadAgain_IsStillOnItsWay()
        {
            Hear(Offer(1));
            Act(1).Button.onClick.Invoke();
            _panel.Hear(Array.Empty<TacSimOfferButton>(), new[] { "offer:1" });
            Draw();
            Assert.AreEqual(0f, _height);
            Hear(Offer(1));
            StringAssert.EndsWith("| Sent", _panel.Shown[0]);
        }

        [Test]
        public void WithoutAConnection_TheRowsStay_AndTheReasonStandsOnce()
        {
            var shut = Offer(2);
            shut.Gate = new PortGateButton(true, false, "That ship has no free berth.");
            Hear(Offer(1, twice: true), shut);
            Act(1).Button.onClick.Invoke();
            _whyNot = "Reconnecting. Nothing can be sent now.";
            TacSimSecondPress.DropWaiting();
            _desk.Tick();
            Assert.AreEqual(1, Words.Count(word => word == _whyNot));
            CollectionAssert.AreEqual(new[]
            {
                "Quote · thing 1 | at Ceres · 8 min left | Accept 450 cr", "Quote · thing 2 | at Ceres · 8 min left | Accept 450 cr | That ship has no free berth.",
            }, _panel.Shown);
            Assert.IsFalse(Act(1).Button.interactable);
            Assert.IsTrue(Named("OffersHide").interactable);
            _whyNot = null;
            _desk.Tick();
            Assert.IsTrue(Act(1).Button.interactable);
        }

        [Test]
        public void AnOfferWithoutPriceOrEnd_SaysNothingOfThem_AndAnUnknownPriceIsSaid()
        {
            var unknown = Offer(2, minor: null);
            (unknown.Figure, unknown.Money) = (TacSimFeedWords.Unknown, TacSimOfferMoney.In);
            Hear(Offer(1, minor: null, ends: false), unknown);
            CollectionAssert.AreEqual(new[] { "Quote · thing 1 | at Ceres | Accept", "Quote · thing 2 | at Ceres · 8 min left | Accept unknown" }, _panel.Shown);
        }

        [Test]
        public void TheTimeThatIsLeftGoesOn()
        {
            Hear(Offer(1));
            Assert.IsFalse(_panel.HasTimeMoved());
            _time = "7 min left";
            Assert.IsFalse(_panel.HasTimeMoved(), "it looks once in a second");
            Time.unscaledTime += 1.1f;
            Assert.IsTrue(_panel.HasTimeMoved());
            Draw();
            StringAssert.Contains("7 min left", _panel.Shown[0]);
            Time.unscaledTime += 1.1f;
            Assert.IsFalse(_panel.HasTimeMoved());
        }

        // ---- In the client ----------------------------------------------------------------------------------

        private static void With(string id, Action<ScreenStage> check)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            check(stage);
        }

        private static RectTransform Part(ScreenStage stage, string name) => stage.Hud.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == name);

        [Test]
        public void TheLinesOfTheLogGiveWayToTheOffers_AndComeBack() => With("main-offers", stage =>
        {
            RectTransform slot = Part(stage, "OfferSlot"), lines = Part(stage, "CommsViewport");
            float high = slot.offsetMax.y - slot.offsetMin.y;
            Assert.Greater(high, 100f);
            Assert.GreaterOrEqual(lines.offsetMin.y, slot.offsetMax.y);
            Assert.AreEqual(7, stage.Hud.ChatOffersForTests.Count);
            stage.Hud.DismissChatOffersForTests();
            Assert.AreEqual(0f, slot.offsetMax.y - slot.offsetMin.y);
            Assert.IsFalse(stage.Hud.IsChatOfferBarVisible);
        });

        [Test]
        public void AFirstPressDoesNotOutliveTheRowThatShowsIt() => With("main-offers", stage =>
        {
            Assert.IsTrue(stage.Hud.ChatOfferTextsForTests.Any(row => row.Contains("Confirm")));
            // The log goes low.
            if (stage.Hud.IsLogOpen) stage.Hud.ToggleCommsExpanded();
            stage.Hud.DrawOffers();
            Assert.AreEqual(1, stage.Hud.ChatOfferTextsForTests.Count);
            stage.Hud.ShowLog();
            stage.Hud.DrawOffers();
            Assert.IsFalse(stage.Hud.ChatOfferTextsForTests.Any(row => row.Contains("Confirm")));
        });

        [Test]
        public void AnotherCharacterSeesNoneOfIt() => With("main-offers-list", stage =>
        {
            Assert.AreEqual(7, stage.Hud.ChatOfferTextsForTests.Count);
            stage.Hud.ResetSessionState();
            Assert.IsFalse(stage.Hud.IsChatOfferBarVisible);
            CollectionAssert.IsEmpty(stage.Hud.ChatOffersForTests);
            CollectionAssert.IsEmpty(stage.Server.Client.Offers.Standing, "or the next answer would bring them back");
            Assert.AreEqual(0, stage.Hud.VisibleModalOfferCount);
        });

        [Test]
        public void TheWindowOfATalkHasTheSameRow_AndItsWordsStandAboveIt() => With("main-offers-talk", stage =>
        {
            RectTransform bar = Part(stage, "ModalOfferActionBar"), words = Part(stage, "ModalViewport");
            Assert.IsTrue(stage.Hud.IsModalOfferRowVisible);
            Assert.Greater(words.offsetMin.y, bar.offsetMax.y);
            StringAssert.Contains("Passage · Nadia Okafor-Sato | to Stickney Yards · ", stage.Hud.ModalOfferTextsForTests.Single());
            stage.Hud.CloseDetailModal(cancelServerRequest: true);
            Assert.IsFalse(stage.Hud.IsModalOfferRowVisible);
            Assert.AreEqual(8f, words.offsetMin.y);
        });
    }
}
