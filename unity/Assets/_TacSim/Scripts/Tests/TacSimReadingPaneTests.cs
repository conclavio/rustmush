using System;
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
    /// <summary>What a player only reads: a press asks for it, and the pane shows the server's words as they came.</summary>
    public sealed class TacSimReadingPaneTests
    {
        private GameObject _root;
        private TacSimGameCoordinator _coord;
        private List<string> _sent;

        [SetUp]
        public void SetUp()
        {
            Time.unscaledTime += 60f;
            _root = new GameObject("ReadingPaneRoot");
            _coord = _root.AddComponent<TacSimGameCoordinator>();
            _coord.EnsureSubsystems();
            _coord.Hud.ShowLoginOverlay(false);
            _sent = new List<string>();
            _coord.OnCommandDispatched += _sent.Add;
        }

        [TearDown]
        public void TearDown() => UnityEngine.Object.DestroyImmediate(_root);

        private void Press(Component window, string label)
        {
            var button = window.GetComponentsInChildren<Button>(true)
                .FirstOrDefault(b => b.GetComponentInChildren<Text>(true)?.text == label);
            // The windows hang under the canvas of the HUD, not under their own component.
            button ??= _root.GetComponentsInChildren<Button>(true).First(b => b.GetComponentInChildren<Text>(true)?.text == label);
            button.onClick.Invoke();
        }

        private void Server(params string[] lines)
        {
            foreach (string line in lines) _coord.SimulateServerSystemLineForTests(line);
        }

        [Test]
        public void NoTabAsksByItselfForWhatIsOnlyRead()
        {
            var world = _coord.Hud.SceneIntelModal;
            var squad = _coord.Hud.SocialModal;
            squad.SetActiveHullId("#91");
            world.SetOpen(true);
            foreach (SceneIntelTab tab in Enum.GetValues(typeof(SceneIntelTab))) world.SelectTab(tab);
            world.SetOpen(false);
            foreach (SocialModalTab tab in Enum.GetValues(typeof(SocialModalTab))) squad.SetOpen(true, tab);
            CollectionAssert.IsSupersetOf(_sent, new[] { "+factions", "+territory", "+enduser", "+law", "+notes", "+relay" });
            string[] read = { "+clocks", "+chronicle", "+recap", "+record", "+npc/", "+hull/box", "+relay/receipts" };
            CollectionAssert.IsEmpty(_sent.Where(c => read.Any(r => c.StartsWith(r, StringComparison.Ordinal))));
        }

        [Test]
        public void AnAnswerShowsAsItCameUntilTheNextCommand()
        {
            var world = _coord.Hud.SceneIntelModal;
            world.SetOpen(true);
            world.SelectTab(SceneIntelTab.FactionsClocks);
            Press(world, "READ CLOCKS");
            Assert.AreEqual("+clocks", _sent.Last());
            // The answer to the window's own query, which was on its way.
            Server("Factions:", "  Ceres Freeport  (4 known members)");
            Server("Faction clocks you know of:", "  Concession Review [5/6] — Martian Republic");
            StringAssert.Contains("> +clocks", world.ClocksSnapshot);
            StringAssert.DoesNotContain("known members", world.ClocksSnapshot);
            StringAssert.Contains(">Faction clocks you know of:<", world.ClocksSnapshot);
            StringAssert.Contains(">  Concession Review [5/6] — Martian Republic<", world.ClocksSnapshot);

            _coord.ExecutePlayerCommand("+orders");
            Server("You hold no orders.");
            StringAssert.Contains("Concession Review", world.ClocksSnapshot);
            StringAssert.DoesNotContain("You hold no orders.", world.ClocksSnapshot);
            StringAssert.StartsWith("Press RECENT", world.ChronicleSnapshot, "each pane shows its own answer only");
        }

        [Test]
        public void TheAnswerToAWindowsOwnQueryStaysOutOfThePane()
        {
            var squad = _coord.Hud.SocialModal;
            squad.SetActiveHullId("#91");
            squad.SetOpen(true, SocialModalTab.LogAndLaw);
            Press(squad, "READ BOX");
            Assert.AreEqual("+hull/box #91 24", _sent.Last());
            Server("06-01 08:00 out · surface from the bay of Phoenix", "  Valkyrie · Class I · governed · license active · seal 1a2b3c4d");
            StringAssert.Contains("seal 1a2b3c4d", squad.BlackBoxSnapshot);

            _coord.Hud.AppendModalResponseLine("Your notes:", unasked: true);
            StringAssert.DoesNotContain("Your notes:", squad.BlackBoxSnapshot);

            squad.SetOpen(false);
            squad.SetOpen(true, SocialModalTab.QuartersRelay);
            Press(squad, "READ RECEIPTS");
            Server("ceres-stickney Mail standard: queued 120, transmitted 125, arrived 185; 2 units.");
            StringAssert.Contains("arrived 185; 2 units.", squad.RelayReceiptsSnapshot);
            StringAssert.DoesNotContain("arrived 185", squad.BlackBoxSnapshot);
        }

        [Test]
        public void WhatOthersSayWhileAPaneIsOpenIsNoPartOfTheAnswer()
        {
            var world = _coord.Hud.SceneIntelModal;
            world.SetOpen(true);
            world.SelectTab(SceneIntelTab.RecordTickets);
            Press(world, "READ RECORD");
            Server("Your record:", "  No offense is proven against you.");
            string record = world.RecordSummarySnapshot;
            StringAssert.Contains("No offense is proven against you.", record);

            var kira = new MushObjRef { Id = "#12", Name = "Kira" };
            foreach (string kind in new[] { "say", "pose", "emit" })
                _coord.SimulateServerNarrativeForTests(new MushNarrativeEvent { Kind = kind, Actor = kira, Text = "The Registry holds your hull." });
            _coord.SimulateServerSystemLineForTests("[NOTICE] The game restarts in 5 minutes.", playerText: PlayerText.Whole);
            Server("MAIL: Message 3 in inbox", "From: Kira", "----", "You owe a fine.", "----");
            Assert.AreEqual(record, world.RecordSummarySnapshot);

            Server("The Registry holds the core fitted on the Phoenix impounded.");
            StringAssert.Contains("impounded", world.RecordSummarySnapshot, "the pane still shows what the server answers");
        }

        [Test]
        public void AWholePageOfAnArchiveShowsFromItsFirstLine()
        {
            var world = _coord.Hud.SceneIntelModal;
            world.SetOpen(true);
            world.SelectTab(SceneIntelTab.TerritoryChronicle);
            Press(world, "OLDER ARCHIVE");
            string[] page = Enumerable.Range(1, 500).Select(n => $"  Event {501 - n}: {new string('x', 100)}.").ToArray();
            Server("Previously, in the chronicle (archive page 0):");
            Server(page);
            string shown = world.ChronicleSnapshot;
            StringAssert.StartsWith("<color=#66CCFF>> +chronicle/archive 0</color>", shown);
            CollectionAssert.AreEqual(page.Select(line => $"<color=#BBD8EE>{line}</color>"), shown.Split('\n').Where(line => line.Contains("Event ")));
            // A Unity text stops at 65,000 vertices, four for a character.
            Assert.Less(world.GetComponentsInChildren<Text>(true).Max(text => text.text.Length), 16000);

            // The next answer begins in an empty pane.
            Press(world, "RECENT");
            Server("The chronicle is empty so far.");
            StringAssert.StartsWith("<color=#66CCFF>> +chronicle</color>", world.ChronicleSnapshot);
            StringAssert.DoesNotContain("Event ", world.ChronicleSnapshot);
        }

        [Test]
        public void ATradeQueryStillWaitingHidesNoLineOfTheAnswer()
        {
            var world = _coord.Hud.SceneIntelModal;
            world.SetOpen(true);
            _coord.ExecutePlayerCommand("+works");
            Press(world, "READ CLOCKS");
            Server("Faction clocks you know of:", "  Concession Review [5/6] — Martian Republic");
            StringAssert.Contains("Concession Review", world.ClocksSnapshot);
        }

        [Test]
        public void ARecapIsShownAndNothingIsReadFromIt()
        {
            var world = _coord.Hud.SceneIntelModal;
            world.SetOpen(true);
            _coord.ExecutePlayerCommand("+scene");
            Server("Docking Bay Confrontation (scene #42) — active");
            Assert.IsTrue(world.SceneNpcIntelState.InScene);
            Press(world, "RECAP");
            Server("Recap of Docking Bay Confrontation (scene #42) — as you witnessed it:", "  You are not in a scene.");
            Assert.IsTrue(world.SceneNpcIntelState.InScene);
            StringAssert.Contains("You are not in a scene.", world.RecapSnapshot);
        }

        [Test]
        public void TheChroniclesArchiveIsReadPageByPage()
        {
            var world = _coord.Hud.SceneIntelModal;
            world.SetOpen(true);
            world.SelectTab(SceneIntelTab.TerritoryChronicle);
            _sent.Clear();
            foreach (string label in new[] { "RECENT", "OLDER ARCHIVE", "OLDER ARCHIVE", "NEWER PAGE", "RECENT" }) Press(world, label);
            CollectionAssert.AreEqual(new[] { "+chronicle", "+chronicle/archive 0", "+chronicle/archive 1", "+chronicle/archive 0", "+chronicle" }, _sent);
        }

        [Test]
        public void TheRecordShowsAsItCameWithAButtonForAFine()
        {
            var world = _coord.Hud.SceneIntelModal;
            world.SetOpen(true);
            world.SelectTab(SceneIntelTab.RecordTickets);
            Press(world, "READ RECORD");
            Server(
                "Proven offenses:",
                "  Martian Republic: a sale of restricted goods, proven by a port audit, Day 12 08:30 IC; fine #44 of 500.00cr, past its grace: it holds your hull at its ports until paid (+debts/pay 44).",
                "Restrictions in force:",
                "  Martian Republic: trade refused. It lifts on paying fine #44.",
                "The Registry holds the core fitted on the Phoenix impounded.");
            StringAssert.Contains("The Registry holds the core fitted on the Phoenix impounded.", world.RecordSummarySnapshot);

            _sent.Clear();
            Assert.IsTrue(world.ClickPayFirstFineForTests());
            CollectionAssert.IsEmpty(_sent);
            Assert.IsTrue(world.ClickPayFirstFineForTests());
            CollectionAssert.AreEqual(new[] { "+debts/pay #44" }, _sent);
            Server("You pay fine #44.");
            StringAssert.Contains("You pay fine #44.", world.RecordSummarySnapshot);
            Assert.IsFalse(world.ClickPayFirstFineForTests(), "the paid fine has no button until the record is read again");
        }
    }
}
