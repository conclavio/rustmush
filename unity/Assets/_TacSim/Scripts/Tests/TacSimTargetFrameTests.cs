using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;
using static TacSim.Tests.PeopleRig;

namespace TacSim.Tests
{
    /// <summary>The frame of whom or what the player picked while they walk.</summary>
    [TestFixture]
    internal sealed class TacSimTargetFrameTests
    {
        private const string Nadia = "Nadia Okafor-Sato";
        private PeopleRig _rig;

        private TacSimTargetFrame Frame => _rig.Frame;

        [SetUp]
        public void SetUp() => _rig = new PeopleRig();

        [TearDown]
        public void TearDown() => _rig.Dispose();

        // ---- Who gets it --------------------------------------------------------------------------------------

        [Test]
        public void OnlyWhomThePlayerPickedHasTheFrame_AndWhoIsInFocusHasTheRingAlone()
        {
            _rig.Shows(Concourse, Nadia);
            var who = _rig.Person(Nadia);
            _rig.Player.transform.position = who.transform.position + new Vector3(0f, 0f, -2f);
            _rig.Player.FocusAmong(new[] { who });
            _rig.Tick();
            Assert.IsFalse(Frame.IsShown);
            Assert.AreSame(who.transform, _rig.Game.TargetRing.CurrentTargetTransform);
            StringAssert.StartsWith($"E Talk to {Nadia}", _rig.Prompt);

            _rig.Picks(who);
            Assert.AreEqual((true, Nadia), (Frame.IsShown, Frame.Card.Name));
            Assert.IsFalse(_rig.Hud.UnitFrames.IsTargetVisible, "the old card is for the other modes");
            Frame.PressClear();
            Assert.IsNull(_rig.Player.SelectedTarget);
            Assert.IsFalse(Frame.IsShown);
        }

        [TestCase(TacSimActiveStage.ShipHelmSeated)]
        [TestCase(TacSimActiveStage.PlanetarySurface)]
        [TestCase(TacSimActiveStage.SimulatorArena)]
        public void ItBelongsToTheWalk(TacSimActiveStage stage)
        {
            _rig.Shows(Exchange, Nadia);
            _rig.Picks(_rig.Person(Nadia));
            Assert.IsTrue(Frame.IsShown);
            _rig.Tick(stage);
            Assert.IsFalse(Frame.IsShown);
            _rig.Tick();
            Assert.IsTrue(Frame.IsShown, "the target is still picked");
            _rig.Hud.Stage = stage;
            _rig.Draw();
            Assert.IsFalse(Frame.IsShown, "also between two looks at who is here");
        }

        [Test]
        public void ItGoesWithTheHud_WithThePersonAndWithTheCharacter()
        {
            _rig.Shows(Exchange, Nadia);
            _rig.Picks(_rig.Person(Nadia));
            _rig.Hud.ApplyHudDensityPreset(TacSimHudDensityPreset.Cinematic);
            Assert.IsFalse(Frame.IsShown);
            _rig.Tick();
            Assert.IsFalse(Frame.IsShown);
            _rig.Hud.ApplyHudDensityPreset(TacSimHudDensityPreset.Standard);
            Assert.AreEqual((true, Nadia), (Frame.IsShown, Frame.Card.Name));

            _rig.Shows(Exchange);
            _rig.Tick();
            Assert.IsFalse(Frame.IsShown, "nobody is here now");

            _rig.Picks(_rig.Desk("Ice and fuel"));
            Assert.IsTrue(Frame.IsShown);
            _rig.Game.ResetSessionState();
            Assert.IsNull(Frame.Card, "another character picked nothing");
            _rig.Tick();
            Assert.IsFalse(Frame.IsShown);
        }

        [Test]
        public void TheListOfWhoIsHerePicksTheFigure()
        {
            _rig.Shows(Exchange, Nadia, Margit);
            var ask = (Action<string, string, bool>)typeof(TacSimOpsDirectory).GetField("OnPresenceTargetRequested", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).GetValue(_rig.Hud.OpsDirectory);
            ask(Id(Margit), Margit, false);
            Assert.AreSame(_rig.Person(Margit), _rig.Player.SelectedTarget);
            Assert.AreEqual(Margit, Frame.Card.Name);
            ask("#404", "Somebody Else", false);
            Assert.AreSame(_rig.Person(Margit), _rig.Player.SelectedTarget);
            StringAssert.Contains("You cannot see", _rig.Hud.ChatLogSnapshot);
        }

        // ---- What it says -------------------------------------------------------------------------------------

        private static IEnumerable<TestCaseData> People()
        {
            TestCaseData Is(string marker, int count, TacSimMark mark, string line, params string[] acts) =>
                new TestCaseData(marker, count, mark, line, acts).SetName($"EachKindOfPersonHasTheirMarkLineAndActs: {marker} {count}");
            yield return Is(null, 0, TacSimMark.None, "", "Talk", "Look", "Say");
            yield return Is("available", 1, TacSimMark.Offer, "Offers a quest: A sample", "Quest", "Talk", "Look");
            yield return Is("available", 3, TacSimMark.Offer, "Offers a quest: A sample · 2 more", "Quest", "Talk", "Look");
            yield return Is("turn_in", 1, TacSimMark.TurnIn, "Ready to turn in: A sample", "Turn in", "Talk", "Look");
            yield return Is("in_progress", 1, TacSimMark.InHand, "In hand: A sample", "Talk", "Quest", "Look");
            yield return Is("passenger", 1, TacSimMark.Passenger, "A sample", "Talk", "Ask fare", "Look");
            yield return Is("crew_hire", 1, TacSimMark.Crew, "A sample", "Talk", "Crew terms", "Look");
        }

        [TestCaseSource(nameof(People))]
        public void EachKindOfPersonHasTheirMarkLineAndActs(string marker, int count, TacSimMark mark, string line, string[] acts)
        {
            _rig.Shows(Exchange, Nadia);
            if (marker != null) _rig.Marks(Mark(Nadia, marker, count: count));
            _rig.Picks(_rig.Person(Nadia), 2.3f);
            Assert.AreEqual((mark, line, "2.3 m"), (Frame.Card.Mark, Frame.Card.Line, Frame.Card.Distance));
            CollectionAssert.AreEqual(acts, Frame.ActWords);
            Assert.IsEmpty(Frame.ReasonShown);
        }

        /// <summary>The page is that of the quest on the card, and not of the one that comes first with this person.</summary>
        [Test]
        public void TheQuestOnTheCardIsTheOneThatOpens()
        {
            _rig.Shows(Exchange, Rosalind);
            _rig.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse($@"{{""schema"":1,""active"":[],""completed"":[],""available"":[
                {{""key"":""first"",""title"":""The first"",""giver_id"":""{Id(Rosalind)}""}},{{""key"":""second"",""title"":""The second"",""giver_id"":""{Id(Rosalind)}""}}]}}")));
            _rig.Marks(Mark(Rosalind, "available", "The second", "second", 2));
            _rig.Picks(_rig.Person(Rosalind), 2f);
            Assert.AreEqual("Offers a quest: The second · 1 more", Frame.Card.Line);
            Assert.IsTrue(Frame.Press("Quest"));
            Assert.AreEqual("second", _rig.Hud.QuestJournal.DialogQuestKey);
        }

        [Test]
        public void ThePilotIsPagedAndWrittenToFromFarAway()
        {
            _rig.Shows(Exchange, "Pilot Aria");
            _rig.Picks(_rig.Person("Pilot Aria"), 12f);
            Assert.AreEqual((TacSimMark.None, "Pilot", "12.0 m · walk closer"), (Frame.Card.Mark, Frame.Card.Line, Frame.Card.Distance));
            CollectionAssert.AreEqual(new[] { "Walk closer", "Page", "Look", "Mail" }, Frame.ActWords);
            Assert.IsTrue(Frame.Press("Look"));
            CollectionAssert.AreEqual(new[] { "look Pilot Aria" }, _rig.Sent);
        }

        [Test]
        public void FarAwayTheFirstActIsToWalkCloser_AndWhatNeedsTheReachIsOff()
        {
            _rig.Shows(Exchange, Nadia);
            _rig.Marks(Mark(Nadia, "passenger", "Seeking paid passage to Stickney Yards"));
            _rig.Picks(_rig.Person(Nadia), 11f);
            Assert.AreEqual("11.0 m · walk closer", Frame.Card.Distance);
            CollectionAssert.AreEqual(new[] { "Walk closer", "-Talk", "-Ask fare", "Look" }, Frame.ActWords);
            Assert.IsEmpty(Frame.ReasonShown, "the distance says why");
            Assert.IsFalse(Frame.Press("Talk"));

            // It runs with the player, and the acts come on without another press.
            _rig.StandsFrom(_rig.Person(Nadia), 3f);
            Assert.AreEqual("3.0 m", Frame.Card.Distance);
            CollectionAssert.AreEqual(new[] { "Talk", "Ask fare", "Look" }, Frame.ActWords);
            Assert.IsTrue(Frame.Press("Ask fare"));
            CollectionAssert.AreEqual(new[] { $"+about {Id(Nadia)}" }, _rig.Sent);
        }

        [Test]
        public void WithoutTheServerNobodyWalksCloser()
        {
            _rig.Shows(Exchange, Nadia);
            _rig.Picks(_rig.Person(Nadia), 11f);
            using var ws = new MushWsClient();
            typeof(MushWsClient).GetProperty(nameof(MushWsClient.State)).GetSetMethod(true)?.Invoke(ws, new object[] { MushWsConnectionState.Reconnecting });
            typeof(TacSimHudController).GetField("_boundWs", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(_rig.Hud, ws);
            Assert.AreEqual("Reconnecting. Nothing can be sent now.", _rig.Hud.WhyNothingGoes);
            _rig.Tick();
            CollectionAssert.AreEqual(new[] { "-Walk closer", "-Talk", "-Look", "Say" }, Frame.ActWords);
            Assert.AreEqual(_rig.Hud.WhyNothingGoes, Frame.ReasonShown);
        }

        [Test]
        public void WhatIsAskedOfADeskOfThePortNeedsNoReach()
        {
            _rig.Shows(Exchange, Rosalind);
            _rig.MinedWithTheRigOut(Rosalind, 0);
            _rig.Marks(Mark(Rosalind, "turn_in", "Scan, Sound, and Mine a Landing Site", Mining));
            _rig.Picks(_rig.Person(Rosalind), 12f);
            Assert.AreEqual((TacSimMark.Blocked, true, "Carbon ore: 0 of 1 t aboard"), (Frame.Card.Mark, Frame.Card.IsBlocked, Frame.ReasonShown));
            Assert.AreEqual("Recover the rig before you turn in: Scan, Sound, and Mine a Landing Site · step 4 of 8", Frame.Card.Line);
            CollectionAssert.AreEqual(new[] { "Walk closer", "Recover rig", "-Talk", "Look" }, Frame.ActWords);
            Assert.IsTrue(Frame.Press("Recover rig"));
            CollectionAssert.AreEqual(new[] { TacSimRecoverRig.Command }, _rig.Sent);
            CollectionAssert.Contains(Frame.ActWords, "-Sent", "it goes once");

            _rig.MinedWithTheRigOut(Rosalind, 1);
            _rig.Tick();
            Assert.AreEqual((TacSimMark.TurnIn, false), (Frame.Card.Mark, Frame.Card.IsBlocked));
        }

        [Test]
        public void ADeskHasNoMark_AndTheDiamondWhenTheQuestPointsAtIt()
        {
            _rig.Shows(Exchange, Rosalind);
            var desk = _rig.Desk("Ice and fuel");
            _rig.Picks(desk);
            Assert.AreEqual((TacSimMark.None, false), (Frame.Card.Mark, Frame.Card.IsQuestPlace));
            _rig.Station.MarkQuestDesk(Exchange, "propellant");
            _rig.Tick();
            Assert.IsTrue(Frame.Card.IsQuestPlace);
            _rig.Picks(_rig.Desk("Metals and ore"));
            Assert.IsFalse(Frame.Card.IsQuestPlace, "it is at the other desk");
            _rig.Station.MarkQuestDesk(string.Empty);
        }

        [Test]
        public void ADistanceIsTheSameInEveryLanguage()
        {
            var was = CultureInfo.CurrentCulture;
            try
            {
                CultureInfo.CurrentCulture = new CultureInfo("de-DE");
                Assert.AreEqual("11.0 m · walk closer", TacSimGameCoordinator.DistanceText(11f, false, false));
                Assert.AreEqual("1.8 m · blocked", TacSimGameCoordinator.DistanceText(1.8f, true, true));
                Assert.AreEqual("2.3 m", TacSimGameCoordinator.DistanceText(2.31f, true, false));
            }
            finally
            {
                CultureInfo.CurrentCulture = was;
            }
        }

        // ---- The frame alone ----------------------------------------------------------------------------------

        private static (GameObject root, TacSimTargetFrame frame, List<string> sent) Alone(Func<string> whyNot = null)
        {
            var root = new GameObject("Hud", typeof(RectTransform));
            var sent = new List<string>();
            return (root, new TacSimTargetFrame(root.transform, null, sent.Add, whyNot ?? (() => null)), sent);
        }

        private static TacSimTargetCard Card(string name, string line, params TacSimAct[] acts) =>
            new TacSimTargetCard { Mark = TacSimMark.Crew, Name = name, Line = line, Distance = "2.3 m", Acts = acts.ToList() };

        [Test]
        public void WhileNothingGoesWhatSendsIsOffAndSaysWhy_AndWhatOpensStaysOn()
        {
            string why = null;
            var (root, frame, sent) = Alone(() => why);
            bool opened = false;
            try
            {
                var card = Card("Rook Adeyemi", "Available for crew", new TacSimAct { Label = "Talk", Local = () => opened = true }, TacSimAct.Free("Crew terms", "+sortie/crew"));
                frame.Show(card);
                CollectionAssert.AreEqual(new[] { "Talk", "Crew terms" }, frame.ActWords);
                float high = Height(frame);
                why = "Reconnecting. Nothing can be sent now.";
                frame.Show(card);
                CollectionAssert.AreEqual(new[] { "Talk", "-Crew terms" }, frame.ActWords);
                Assert.AreEqual(why, frame.ReasonShown);
                Assert.Greater(Height(frame), high, "the reason has a place of its own");
                Assert.IsTrue(frame.Press("Talk"));
                Assert.IsTrue(opened);
                Assert.IsEmpty(sent);
                why = null;
                frame.Show(card);
                CollectionAssert.AreEqual(new[] { "Talk", "Crew terms" }, frame.ActWords);
                Assert.IsEmpty(frame.ReasonShown);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }

            float Height(TacSimTargetFrame of) => root.transform.Find(TacSimTargetFrame.ObjectName).GetComponent<RectTransform>() is var rect ? rect.offsetMax.y - rect.offsetMin.y : 0f;
        }

        [Test]
        public void AnActThatIsOffForAReasonOfItsOwnSaysItHere_AlsoWhereNoActSendsALine()
        {
            const string why = "Reconnecting. Nothing can be sent now.";
            var (root, frame, _) = Alone(() => why);
            try
            {
                // A quest in hand whose next step is a desk: no act of it sends a line.
                frame.Show(Card("Rosalind Qureshi-Mbeki", "In hand", TacSimAct.Off("Walk closer", why), TacSimAct.Off("Talk", null), new TacSimAct { Label = "Restock", Local = () => { } }));
                CollectionAssert.AreEqual(new[] { "-Walk closer", "-Talk", "Restock" }, frame.ActWords);
                Assert.AreEqual(why, frame.ReasonShown);
                frame.Show(Card("Rosalind Qureshi-Mbeki", "In hand", new TacSimAct { Label = "Walk closer", Local = () => { } }, TacSimAct.Off("Talk", null)));
                Assert.IsEmpty(frame.ReasonShown, "the distance says why");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ALongNameAndALongLineWrap_AndNothingLiesOverAnother()
        {
            var (root, frame, _) = Alone();
            try
            {
                var card = Card("Margit Søndergaard-Achebe von Oduya-Brandt zu Stickney", "Available for crew (detachment commander; duties: mining, recovery; hiring port: ceres)",
                    TacSimAct.Free("Walk closer", "a"), TacSimAct.Free("Recover rig", "b"), TacSimAct.Free("Crew terms", "c"), TacSimAct.Free("Exchange", "d"), TacSimAct.Off("Look", null));
                card.Reason = "The hull is wrecked. The airlock is locked.";
                card.IsBlocked = true;
                frame.Show(card);
                var rect = (RectTransform)root.transform.Find(TacSimTargetFrame.ObjectName);
                var parts = rect.Cast<Transform>().Where(one => one.gameObject.activeSelf).Cast<RectTransform>().ToList();
                Assert.AreEqual(3 + 1 + 1 + 5 + 1, parts.Count, "three texts, the mark, the cross, five acts and the reason");
                Rect At(RectTransform one) => Rect.MinMaxRect(one.offsetMin.x, one.offsetMin.y, one.offsetMax.x, one.offsetMax.y);
                float height = rect.offsetMax.y - rect.offsetMin.y;
                for (int a = 0; a < parts.Count; a++)
                {
                    var one = At(parts[a]);
                    Assert.GreaterOrEqual(one.xMin, 12f, parts[a].name);
                    Assert.LessOrEqual(one.xMax, TacSimTargetFrame.Width - 12f + 0.01f, parts[a].name);
                    Assert.GreaterOrEqual(one.yMin, -height + 12f - 0.01f, parts[a].name);
                    for (int b = 0; b < a; b++) Assert.IsFalse(one.Overlaps(At(parts[b])), $"{parts[a].name} and {parts[b].name}");
                }
                Assert.AreEqual(card.Name, rect.GetComponentsInChildren<Text>().First(text => text.fontSize == 17).text, "a name is never cut");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void WithoutAMarkTheNameMovesToTheEdge()
        {
            var (root, frame, _) = Alone();
            try
            {
                var card = Card("Maren Halvorsen", string.Empty);
                float Left() => root.GetComponentsInChildren<Text>().First(text => text.text == card.Name).rectTransform.offsetMin.x;
                frame.Show(card);
                Assert.AreEqual(44f, Left());
                frame.Show(card = new TacSimTargetCard { Name = "Maren Halvorsen" });
                Assert.AreEqual(12f, Left());
                frame.Show(card = new TacSimTargetCard { Name = "Maren Halvorsen", IsQuestPlace = true });
                Assert.AreEqual(44f, Left(), "the diamond has the place of the mark");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void ABlockedThingHasARedLineAndSaysSo()
        {
            var (root, frame, _) = Alone();
            try
            {
                var rect = root.transform.Find(TacSimTargetFrame.ObjectName);
                Color Line() => rect.GetComponent<TacSimChrome>().SkinFor(rect.GetComponent<Image>().color, 400f, 100f).Ring;
                frame.Show(Card("Outer airlock", string.Empty));
                Assert.AreEqual(TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.50f), Line());
                var card = Card("Outer airlock", string.Empty, TacSimAct.Off("Use", "The ship is docking. The airlock is locked."), TacSimAct.Free("Look", "look"));
                (card.Mark, card.IsBlocked, card.IsShut, card.Reason) = (TacSimMark.Blocked, true, true, "The ship is docking. The airlock is locked.");
                frame.Show(card);
                Assert.AreEqual(TacSimPalette.Red, Line());
                CollectionAssert.AreEqual(new[] { "-Use", "Look" }, frame.ActWords);
                Assert.AreEqual(card.Reason, frame.ReasonShown);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }
    }
}
