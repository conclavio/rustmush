using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>
    /// No act that spends or ends something goes out on one press, by the server's list (Q-53-7). The twin of
    /// `web/src/lib/tacsim/acts.test.ts`.
    /// </summary>
    [TestFixture]
    public sealed class TacSimSecondPressGateTests
    {
        private GameObject _root;
        private TacSimGameCoordinator _coord;
        private readonly List<string> _out = new List<string>();

        [SetUp]
        public void SetUp()
        {
            TacSimSecondPress.DropWaiting();
            _root = new GameObject("GateTests");
            _coord = _root.AddComponent<TacSimGameCoordinator>();
            _coord.EnsureSubsystems();
            _coord.Hud.ShowLoginOverlay(false);
            _out.Clear();
            _coord.OnCommandDispatched += _out.Add;
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            Object.DestroyImmediate(_root);
            var es = Object.FindAnyObjectByType<EventSystem>();
            if (es != null) Object.DestroyImmediate(es.gameObject);
        }

        [Test]
        public void TheListTellsTheActs()
        {
            string path = Path.Combine(Path.GetDirectoryName(TacSimReference.RepoPath()), "..", "fixtures", "act_lines.json");
            foreach (var row in JsonNode.Parse(File.ReadAllText(path)).AsArray())
                Assert.AreEqual(row["says"].IsNull ? null : row.Str("says"), TacSimServerAct.Of(row.Str("line"))?.Says, row.Str("line"));
        }

        private List<string> Callouts() =>
            _coord.Hud.GetComponentsInChildren<Text>().Where(text => text.name.StartsWith("Callout_")).Select(text => text.text).ToList();

        [Test]
        public void EveryActOfTheListTakesTwoPressesAndGoesOutOnce()
        {
            Assert.Greater(TacSimServerAct.All.Count, 80);
            foreach (var act in TacSimServerAct.All)
            {
                string line = string.Join(" ", new[] { act.Command, act.Words, "7", act.Ends }.Where(part => part.Length > 0));
                _out.Clear();
                _coord.ExecutePlayerCommand(line);
                Assert.IsEmpty(_out, line);
                // A new order waits under "To file", and nothing asks about it before the player files it there.
                if (TacSimPlanDraft.IsNewOrder(line)) continue;
                Assert.IsTrue(Callouts().Exists(text => text.Contains(act.Says)), line);
                _coord.ExecutePlayerCommand(line);
                CollectionAssert.AreEqual(new[] { line }, _out);
                _coord.ExecutePlayerCommand(line);
                CollectionAssert.AreEqual(new[] { line }, _out, "the third press is a first one again");
                TacSimSecondPress.DropWaiting();
            }
        }

        [Test]
        public void AnotherLineAsksAnewAndAPlainOneGoesOut()
        {
            _coord.ExecutePlayerCommand("+market/buy #12=3 go max=5");
            _coord.ExecutePlayerCommand("+market/buy #12=4 go max=5");
            _coord.ExecutePlayerCommand("+market/buy propellant 20");
            CollectionAssert.AreEqual(new[] { "+market/buy propellant 20" }, _out);
        }

        [Test]
        public void AWindowThatHasAskedIsNotAskedAgain()
        {
            var desk = new TacSimSecondPress();
            Assert.IsFalse(desk.Press("+market/accept 4\n+market/accept 5", "pays 90cr"));
            Assert.IsTrue(desk.Press("+market/accept 4\n+market/accept 5", "pays 90cr"));
            _coord.ExecutePlayerCommand("+market/accept 4");
            _coord.ExecutePlayerCommand("+market/accept 4");
            CollectionAssert.AreEqual(new[] { "+market/accept 4" }, _out, "once");
        }

        [TestCase("+market/accept 4")]
        [TestCase("+ship/undock ceres")]
        public void WhatThePlayerTypedGoesOutAtOnce(string line)
        {
            TacSimSecondPress.LetGo(line);
            _coord.ExecutePlayerCommand(line);
            CollectionAssert.AreEqual(new[] { line }, _out);
        }

        /// <summary>A line that goes to the socket by itself would not meet the second press.</summary>
        [Test]
        public void NoActGoesStraightToTheSocket()
        {
            string scripts = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(TacSimReference.RepoPath()), "..", "..", "..", "..",
                "unity", "Assets", "_TacSim", "Scripts", "Runtime"));
            var past = new List<string>();
            foreach (string file in Directory.GetFiles(scripts, "*.cs", SearchOption.AllDirectories))
                foreach (System.Text.RegularExpressions.Match call in System.Text.RegularExpressions.Regex.Matches(
                    File.ReadAllText(file), @"\.SendLine\(\$?""([^""]*)"))
                    if (TacSimServerAct.Of(call.Groups[1].Value) != null) past.Add($"{Path.GetFileName(file)}: {call.Groups[1].Value}");
            Assert.IsEmpty(past);
        }
    }
}
