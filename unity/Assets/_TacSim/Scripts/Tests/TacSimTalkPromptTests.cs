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
    /// <summary>What the keys E and F say before a person, a desk or a door.</summary>
    [TestFixture]
    internal sealed class TacSimTalkPromptTests
    {
        private const string Nadia = "Nadia Okafor-Sato";
        private PeopleRig _rig;

        [SetUp]
        public void SetUp() => _rig = new PeopleRig();

        [TearDown]
        public void TearDown() => _rig.Dispose();

        private TacSimPromptTone Tone => _rig.Hud.Prompt.First.Value.Tone;

        /// <summary>The player stands before somebody and has them in focus.</summary>
        private void Before(string name, float metres = 2.2f)
        {
            var who = _rig.Person(name);
            _rig.Player.transform.position = who.transform.position + new Vector3(0f, 0f, -metres);
            _rig.Player.FocusAmong(new[] { who });
            _rig.Tick();
        }

        [TestCase(null, 0, "E Talk to Nadia Okafor-Sato / 2.2 m", TacSimPromptTone.Plain)]
        [TestCase("available", 1, "E Talk to Nadia Okafor-Sato / Offers a quest", TacSimPromptTone.Quest)]
        [TestCase("available", 2, "E Talk to Nadia Okafor-Sato / Offers 2 quests", TacSimPromptTone.Quest)]
        [TestCase("turn_in", 1, "E Turn in to Nadia Okafor-Sato / A sample", TacSimPromptTone.Quest)]
        [TestCase("in_progress", 1, "E Talk to Nadia Okafor-Sato / In hand: A sample", TacSimPromptTone.Plain)]
        [TestCase("passenger", 1, "E Talk to Nadia Okafor-Sato / A sample · 2.2 m", TacSimPromptTone.Plain)]
        [TestCase("crew_hire", 1, "E Talk to Nadia Okafor-Sato / A sample · 2.2 m", TacSimPromptTone.Plain)]
        public void AnAmberCapIsForAQuestThatCanBeTakenOrHandedInNow(string marker, int count, string says, TacSimPromptTone tone)
        {
            _rig.Shows(Concourse, Nadia);
            if (marker != null) _rig.Marks(Mark(Nadia, marker, count: count));
            Before(Nadia);
            Assert.AreEqual((says, tone), (_rig.Prompt, Tone));
        }

        [Test]
        public void WhileTheRigIsOutTheKeyIsRed_AndSaysWhatIsAboard()
        {
            _rig.Shows(Exchange, Rosalind);
            _rig.MinedWithTheRigOut(Rosalind, 0);
            _rig.Marks(Mark(Rosalind, "turn_in", "Scan, Sound, and Mine a Landing Site", Mining));
            Before(Rosalind);
            Assert.AreEqual(("E Recover rig first / Carbon ore: 0 of 1 t aboard", TacSimPromptTone.Blocked), (_rig.Prompt, Tone));
            Assert.AreEqual(TacSimPalette.Red, _rig.Hud.Prompt.Title.color);

            _rig.MinedWithTheRigOut(Rosalind, 1);
            _rig.Tick();
            Assert.AreEqual(("E Turn in to Rosalind Qureshi-Mbeki / Scan, Sound, and Mine a Landing Site", TacSimPromptTone.Quest), (_rig.Prompt, Tone));
            Assert.AreEqual(TacSimPalette.Text, _rig.Hud.Prompt.Title.color);
        }

        [Test]
        public void AShopAndItsKeeperHaveAKeyEach_AndEachIsAButton()
        {
            _rig.Shows(Exchange, Rosalind, Margit);
            var desk = _rig.Desk("Ice and fuel");
            _rig.Player.transform.position = desk.customTargetRingWorldPos;
            _rig.Player.FocusAmong(new[] { desk });
            _rig.Tick();
            StringAssert.StartsWith("E Ice and fuel / Open shop | F Talk to Rosalind Qureshi-Mbeki / Occator Water & Propellant's factor", _rig.Prompt);
            StringAssert.EndsWith(" m", _rig.Prompt);
            Button Block(string name) => _rig.Hud.GetComponentsInChildren<Button>().Single(one => one.name == name);
            Block("PromptUse").onClick.Invoke();
            Assert.IsTrue(_rig.Hud.IsTradePanelOpen);
            _rig.Hud.TryCloseTopmostModal();
            Block("PromptTalk").onClick.Invoke();
            Assert.IsTrue(_rig.Hud.IsDetailModalOpen);
            StringAssert.Contains(Rosalind, _rig.Hud.DetailModalBodySnapshot);
        }

        [Test]
        public void HowFarItIsRunsWithThePlayer_AndTheKeysStayTheSame()
        {
            _rig.Shows(Concourse, Nadia);
            Before(Nadia, 3f);
            StringAssert.EndsWith("3.0 m", _rig.Prompt);
            _rig.StandsFrom(_rig.Person(Nadia), 2f);
            StringAssert.EndsWith("2.0 m", _rig.Prompt);
        }

        [Test]
        public void AboardAfterAnArrivalItSaysWhereSheIs_UntilSomethingIsAtHand()
        {
            var trade = _rig.Game.TradeState;
            trade.StandAboard("#99", docked: false, settledPad: false, port: string.Empty);
            trade.StandAboard("#99", docked: true, settledPad: false, port: "stickney");
            Assert.AreEqual("Stickney Yards", trade.RecentArrivalPort);
            _rig.Tick(TacSimActiveStage.StationWalk);
            Assert.IsFalse(_rig.Hud.Prompt.IsShown, "ashore it is no news");
            _rig.Tick(TacSimActiveStage.ShipInteriorWalk);
            Assert.AreEqual("Arrived at Stickney Yards / Step ashore to trade or turn in", _rig.Prompt);
            Assert.IsFalse(_rig.Hud.Prompt.Root.GetComponentInChildren<Button>().interactable, "there is no key behind it");

            var couch = new GameObject("Couch").AddComponent<WorldInteractable>();
            couch.transform.SetParent(_rig.Game.transform, false);
            (couch.kind, couch.promptTitle, couch.promptSubtitle) = (InteractableKind.BridgeHelmSeat, "Take the helm", "Sit down");
            _rig.Hud.SetFocusedInteractable(couch);
            Assert.AreEqual("E Take the helm / Sit down", _rig.Prompt);
            _rig.Hud.SetFocusedInteractable(null);
            StringAssert.StartsWith("Arrived", _rig.Prompt);
            _rig.Tick(TacSimActiveStage.ShipHelmSeated);
            _rig.Draw();
            Assert.IsFalse(_rig.Hud.Prompt.IsShown, "the helm has a line of its own for it");
        }

        [Test]
        public void ADoorThatIsShutSaysWhy()
        {
            _rig.Game.SyncStageDirectorForTests(isAboardShip: true);
            var door = new GameObject("Airlock").AddComponent<WorldInteractable>();
            door.transform.SetParent(_rig.Game.transform, false);
            (door.kind, door.promptTitle, door.promptSubtitle) = (InteractableKind.AirlockDisembark, "Disembark <b>Salt Moth</b>", "Step out");
            _rig.Hud.SetFocusedInteractable(door);
            Assert.AreEqual(("E Disembark Salt Moth / Step out", TacSimPromptTone.Plain), (_rig.Prompt, Tone), "no markup");
            _rig.Game.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{""enabled"":true,""venue"":"""",""listings"":[],""ship"":{""hull_id"":""#99"",""docked"":false,""voyage"":{""status"":""under_way"",""origin"":""ceres"",""destination"":""stickney"",""eta_real_seconds"":600}}}"));
            _rig.Hud.SetFocusedInteractable(door);
            Assert.AreEqual(("E Disembark Salt Moth / The ship is under way. The airlock is sealed.", TacSimPromptTone.Blocked), (_rig.Prompt, Tone));
        }

        [Test]
        public void ItGoesWithTheHud_AndWithTheCharacter()
        {
            _rig.Shows(Concourse, Nadia);
            Before(Nadia);
            _rig.Hud.ApplyHudDensityPreset(TacSimHudDensityPreset.Cinematic);
            _rig.Tick();
            Assert.IsFalse(_rig.Hud.Prompt.IsShown);
            _rig.Player.PressTalk();
            Assert.IsTrue(_rig.Hud.IsDetailModalOpen, "the keys go on");
            _rig.Hud.TryCloseTopmostModal();
            _rig.Hud.ApplyHudDensityPreset(TacSimHudDensityPreset.Standard);
            Assert.IsTrue(_rig.Hud.Prompt.IsShown);
            _rig.Game.ResetSessionState();
            _rig.Hud.ResetSessionState();
            Assert.IsFalse(_rig.Hud.Prompt.IsShown);
            _rig.Tick();
            Assert.IsFalse(_rig.Hud.Prompt.IsShown);
        }

        // ---- The panel alone ----------------------------------------------------------------------------------

        [Test]
        public void ItStandsInTheMiddleOverTheQuickBar_AndIsNeverWiderThanTheRoomBetweenTheColumnAndTheTracker()
        {
            var root = new GameObject("Hud", typeof(RectTransform));
            try
            {
                var prompt = new TacSimTalkPrompt(root.transform, null, () => { }, () => { });
                prompt.StandOn(100f);
                string far = new string('w', 200);
                foreach (bool two in new[] { false, true })
                {
                    prompt.Show(new TacSimPromptBlock("E", far, far, "2.2 m"), two ? new TacSimPromptBlock("F", far, far, "offers a quest") : (TacSimPromptBlock?)null);
                    var rect = (RectTransform)prompt.Root.transform;
                    foreach (float screen in new[] { 1600f, 2133f })
                    {
                        float left = screen * 0.5f + rect.offsetMin.x, right = screen * 0.5f + rect.offsetMax.x;
                        Assert.AreEqual(TacSimFrameLayout.MiddleOf(screen), (left + right) * 0.5f, 0.01f);
                        Assert.GreaterOrEqual(left, TacSimFrameLayout.RightAreaLeft);
                        Assert.LessOrEqual(right, screen - TacSimFrameLayout.SideMargin - TacSimFrameLayout.TrackerWidth - TacSimFrameLayout.Gap);
                    }
                    Assert.AreEqual((100f, 100f + TacSimTalkPrompt.Height), (rect.offsetMin.y, rect.offsetMax.y));
                    StringAssert.EndsWith("… · 2.2 m", prompt.Line.text, "how far it is stays whole");
                }
                // Beside a panel there are 580 units, and long words are cut sooner.
                prompt.StandBeside(TacSimFrameLayout.PanelWidth, 1600f);
                var beside = (RectTransform)prompt.Root.transform;
                Assert.AreEqual(750f, 800f + (beside.offsetMin.x + beside.offsetMax.x) * 0.5f, 0.01f);
                Assert.LessOrEqual(beside.offsetMax.x - beside.offsetMin.x, 580f);
                prompt.StandBeside(TacSimFrameLayout.TrackerWidth, 1600f);
                Assert.AreEqual(850f, 800f + (beside.offsetMin.x + beside.offsetMax.x) * 0.5f, 0.01f);
                prompt.StandOn(134f);
                Assert.AreEqual(134f, ((RectTransform)prompt.Root.transform).offsetMin.y, "the quick bar has two rows now");
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
