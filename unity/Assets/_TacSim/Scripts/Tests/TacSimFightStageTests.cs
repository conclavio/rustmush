using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Arena;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>What the stage of a fight does with a frame: the ground it asks for, a question about a neutral, and what it never orders by itself.</summary>
    public sealed class TacSimFightStageTests
    {
        private GameObject _root;
        private OocArenaController _arena;
        private readonly List<string> _sent = new List<string>(), _said = new List<string>();
        private int _asked;

        [SetUp]
        public void SetUp()
        {
            Time.unscaledTime = 100f;
            _sent.Clear();
            _said.Clear();
            _asked = 0;
            _root = new GameObject("Fight");
            _arena = _root.AddComponent<OocArenaController>();
            Hear(_arena);
        }

        private void Hear(OocArenaController arena)
        {
            arena.OnLiveCockpitVerbRequested += _sent.Add;
            arena.OnFireHeldBack += _said.Add;
            arena.OnRequestArenaMapSubscribe += () => _asked++;
        }

        [TearDown]
        public void TearDown()
        {
            Time.unscaledTime = 0f;
            Object.DestroyImmediate(_root);
        }

        private void Push(string change = "{}", string name = "cockpit_frame")
        {
            var frame = TacSimFightFrameTests.Json(name);
            foreach (var one in JsonNode.Parse(change).AsObject()) frame[one.Key] = one.Value;
            _arena.ApplyLiveCockpitFrame(frame);
        }

        private static string Neutral(string name = "N1", string relation = "neutral") =>
            $@"{{ ""lock"": ""id-1"", ""lock_designator"": ""{name}"", ""contacts"": [{{ ""id"": ""id-1"", ""designator"": ""{name}"", ""cell"": [20, 20], ""relation"": ""{relation}"", ""range_m"": 90 }}] }}";

        [Test]
        public void TheQuestionAboutANeutralEndsAfterEightSeconds()
        {
            Push(Neutral());
            Assert.IsNull(_arena.NeutralAskLeft);
            Assert.IsFalse(_arena.MayFireAtLock());
            Assert.AreEqual("N1 is neutral. Nothing was fired: press again to fire on them.", _said.Single());
            Time.unscaledTime = 104f;
            Assert.AreEqual(0.5f, _arena.NeutralAskLeft.Value, 0.01f);
            Time.unscaledTime = 108.5f;
            Assert.IsNull(_arena.NeutralAskLeft);
            Assert.IsFalse(_arena.MayFireAtLock(), "the answer came too late, so it is asked anew");
            Assert.AreEqual(2, _said.Count);
            Time.unscaledTime = 110f;
            Assert.IsTrue(_arena.MayFireAtLock());
            Time.unscaledTime = 200f;
            Assert.IsTrue(_arena.MayFireAtLock(), "this lock is not asked about again");
            Assert.AreEqual(2, _said.Count);
        }

        [Test]
        public void AnotherNameOfTheSameLockKeepsTheQuestionAndAnotherRelationEndsIt()
        {
            Push(Neutral("X3"));
            Assert.IsFalse(_arena.MayFireAtLock());
            Push(Neutral("N1"));
            Assert.IsNotNull(_arena.NeutralAskLeft, "X3 is N1 now, and the same contact");
            Push(Neutral("N1", "hostile"));
            Assert.IsNull(_arena.NeutralAskLeft);
            Assert.IsTrue(_arena.MayFireAtLock());
            Push(Neutral("N1"));
            Assert.IsFalse(_arena.MayFireAtLock(), "it reads neutral again, and that was not asked");
        }

        [Test]
        public void TheGroundIsAskedForEveryFiveSecondsUntilItIsThere()
        {
            Push();
            Push();
            Assert.AreEqual(1, _asked);
            Time.unscaledTime = 105f;
            Push();
            Assert.AreEqual(2, _asked);
            Assert.IsNull(_arena.GroundTold, "the ground that stands in the view meanwhile is not told");
            var lines = new List<string>();
            _arena.OnArenaCombatLog += lines.Add;
            _arena.ApplyLiveArenaMap(TacSimFightFrameTests.Json("arena_map"));
            _arena.ApplyLiveArenaMap(TacSimFightFrameTests.Json("arena_map"));
            Assert.AreEqual(7, _arena.GroundTold.Match);
            Assert.AreEqual(1, lines.Count(line => line.StartsWith("The ground of")), "one line for each match");
            Time.unscaledTime = 300f;
            Push();
            Assert.AreEqual(2, _asked);
        }

        /// <summary>The server can send the ground before the first frame of the machine. The log names it then as well, and not by the id of its file.</summary>
        [Test]
        public void TheLogNamesTheGroundAlsoBeforeTheFirstFrame()
        {
            var lines = new List<string>();
            _arena.OnArenaCombatLog += lines.Add;
            _arena.ApplyLiveArenaMap(TacSimFightFrameTests.Json("arena_map_ground"));
            Assert.IsFalse(_arena.IsArenaActive);
            StringAssert.StartsWith("The ground of <b>Proving ground</b> is loaded: ", lines.Single());
        }

        [Test]
        public void AMachineWithoutPowerIsNotStartedByTheClient()
        {
            foreach (string power in new[] { "off", "offline", "starting" }) Push($@"{{ ""power"": ""{power}"" }}");
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void HeatThatIsNotSentIsGone()
        {
            Push(@"{ ""heat"": { ""heat"": 52, ""max"": 60, ""overheated"": true } }");
            Assert.AreEqual(52, _arena.State.Heat);
            Push(@"{ ""heat"": null }");
            Assert.AreEqual((0, false), (_arena.State.Heat, _arena.State.Overheated));
        }

        [Test]
        public void AContactThatNobodyCanPlaceStaysAndHasNoBodyInTheView()
        {
            Push(@"{ ""contacts"": [{ ""id"": ""a"", ""designator"": ""X9"", ""cell"": null, ""relation"": ""unknown"", ""range_m"": 300, ""bearing_deg"": 40 }] }");
            Assert.AreEqual("X9", _arena.State.Contacts.Single().Designator);
            Assert.IsFalse(_arena.TryGetContactWorldPosition("X9", out _));
        }

        [Test]
        public void TheWholeFrameGoesToTheScreenOfAFight()
        {
            var heard = new List<JsonNode>();
            _arena.OnFightFrame += heard.Add;
            Push();
            Assert.AreEqual(7, heard.Single().Int("match"));
        }

        /// <summary>A field has a ramp and no pod. The server refuses `EXIT` there, and the view stays.</summary>
        [Test]
        public void AnExitClosesTheViewOfASimulatorAndNotThatOfAField([Values] bool isField)
        {
            Object.DestroyImmediate(_arena);
            var game = _root.AddComponent<TacSimGameCoordinator>();
            game.EnsureSubsystems();
            _arena = game.ArenaStage;
            _arena.ApplyLiveCockpitFrame(TacSimFightFrameTests.Json(isField ? "field_frame" : "cockpit_frame"));
            Assert.AreEqual(isField ? 1 : (int?)null, _arena.OpenField);
            game.Hud.Stage = TacSimActiveStage.SimulatorArena;
            game.Hud.FollowFight();
            foreach (string _ in new[] { "first", "second" })
            {
                ScreenStage.AMoment();
                Assert.IsTrue(game.Hud.Fight.TakesVerb("exit"));
            }
            Assert.AreEqual(isField, _arena.IsArenaActive);
        }
    }
}
