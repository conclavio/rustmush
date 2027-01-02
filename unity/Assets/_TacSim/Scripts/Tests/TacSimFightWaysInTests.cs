#if !UNITY_5_3_OR_NEWER
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>A fight in the palette, the directory and the window of signals: the acts are those of its screen, and none of the three has a chance to hit, a best one or advice.</summary>
    public sealed class TacSimFightWaysInTests : TacSimFightCommandSeat
    {
        private List<string> Titles(string query = "")
        {
            Palette.SetOpen(true);
            Palette.SetQuery(query);
            return Palette.GetFilteredTitlesSnapshot();
        }

        private void Run(string title)
        {
            CollectionAssert.Contains(Titles(title), title);
            Assert.AreEqual(title, Palette.SelectedEntryTitle);
            Assert.IsTrue(Palette.ExecuteSelected());
            Palette.SetOpen(false);
            Tick();
        }

        private static string[] Of(List<string> titles, string start) => titles.Where(title => title.StartsWith(start)).ToArray();

        // ---- The palette -------------------------------------------------------------------------------------

        [Test]
        public void ThePaletteGivesTheActsOfTheScreen()
        {
            Sit(Lead(@"{ ""posture"": ""return"", ""mind"": { ""name"": ""Standard Doctrine"", ""profiles"": [""Line"", ""Hunter""], ""active"": 0, ""class"": ""II"", ""core"": ""II"", ""off"": false, ""next_switch_ms"": null }, ""rules"": [] }"));
            foreach (var (title, line) in new[]
            {
                ("Fire the main gun [Space]", "fire"), ("Volley [G]", "fire all"), ("Fire: Laser [2]", "fire laser"), ("Scan the target [N]", "scan BA"), ("Hold fire [F]", "fire hold"),
                ("Stop [X]", "speed 0"), ("Drive to The Crossroads (B)", "drive B"), ("Lock by rule [L]", "LOCK nearest WHEN nolock"), ("Profile: Hunter", "MIND PROFILE Hunter"), ("Posture: guard", "MIND POSTURE guard"),
                ("Engage, to all", "ORDER ALL ENGAGE BA"), ("Hold, to all", "ORDER ALL HOLD"), ("Advance to B  The Crossroads, to all", "ORDER ALL ADVANCE B"), ("Support me, to all", "ORDER ALL SUPPORT RA"), ("Release, to all", "ORDER ALL RELEASE"),
            })
            {
                Sent.Clear();
                Run(title);
                CollectionAssert.AreEqual(new[] { line }, Sent, title);
            }
            var titles = Titles();
            CollectionAssert.IsEmpty(Of(titles, "Profile: Line"), "it flies by that one");
            CollectionAssert.IsEmpty(Of(titles, "Jammer"));
            CollectionAssert.IsEmpty(Of(titles, "Wilco"));
        }

        /// <summary>It is one act with the slot: the palette asks the first time, and either of them is the second press.</summary>
        [Test]
        public void ExitAndConcedeTakeTwoPressesFromThePaletteToo()
        {
            Sit(Lead().With(FightFrames.Ship));
            foreach (var (title, line) in new[] { ("Exit", "exit"), ("Concede", "sim concede"), ("Abort the match", "sim abort") })
            {
                Sent.Clear();
                Run(title);
                CollectionAssert.IsEmpty(Sent, title);
                Assert.IsNotNull(Fight.Asks, title);
                Run(title);
                CollectionAssert.AreEqual(new[] { line }, Sent);
                if (title == "Exit") Push(Lead().With(FightFrames.Ship));
            }
        }

        [Test]
        public void ANeutralIsAskedAboutFromThePaletteToo()
        {
            var frame = Lead();
            frame["contacts"][0]["relation"] = JsonNode.FromString("neutral");
            Sit(frame);
            Run("Fire the main gun [Space]");
            CollectionAssert.IsEmpty(Sent);
            Assert.IsNotNull(Fight.NeutralAsks);
            Run("Volley [G]");
            CollectionAssert.AreEqual(new[] { "fire all" }, Sent, "what was pressed second goes out");
        }

        [Test]
        public void WhatCannotGoIsNotOffered()
        {
            Sit(Lead(@"{ ""power"": ""off"" }"));
            var cold = Titles();
            CollectionAssert.IsSubsetOf(new[] { "Startup [Z]", "Hold fire [F]", "Hold, to all" }, cold);
            foreach (string gone in new[] { "Fire the main", "Volley", "Stop", "Drive to", "Face" }) CollectionAssert.IsEmpty(Of(cold, gone), gone);
            Push(Lead(@"{ ""power"": ""starting"" }"));
            CollectionAssert.IsEmpty(Of(Titles(), "Startup"), "it comes up already");
            Push(Lead(@"{ ""immobile"": true }"));
            var still = Titles();
            CollectionAssert.DoesNotContain(still, "Stop [X]");
            CollectionAssert.Contains(still, "Scan the target [N]");
            Push(Lead(@"{ ""wreck"": true }"));
            var wreck = Titles();
            foreach (string gone in new[] { "Lock ", "Scan", "Volley", "Hold, to", "Lock by rule" }) CollectionAssert.IsEmpty(Of(wreck, gone), gone);
            CollectionAssert.Contains(wreck, "Camera [V]");
        }

        [Test]
        public void ThePaletteOrdersTheDetachmentAndAnswersItsLeader()
        {
            Sit(Practice(order: OrderOf("HOLD")));
            Run("Hold, to all");
            CollectionAssert.AreEqual(new[] { Prefix + "ALL HOLD" }, Sent);
            Fight.SlotPicked = "2";
            Run("Withdraw, to RB");
            Assert.AreEqual(Prefix + "2 WITHDRAW", Sent.Last());
            Run("Wilco [Y]");
            Assert.AreEqual("WILCO DT:7:2 3", Sent.Last());
            Push(Practice(leader: 3, order: OrderOf("HOLD")));
            CollectionAssert.IsEmpty(Of(Titles(), "Hold, to"), "another one leads");
        }

        [Test]
        public void AFriendIsInTheListAndAWreckIsNot()
        {
            var frame = Lead();
            var contacts = frame["contacts"].AsArray();
            contacts.Add(contacts[0].Clone().With(@"{ ""id"": ""f1"", ""designator"": ""RG"", ""relation"": ""friend"" }"));
            contacts.Add(contacts[0].Clone().With(@"{ ""id"": ""w1"", ""designator"": ""BW"", ""reads_dead"": true }"));
            Sit(frame);
            var titles = Titles();
            Assert.AreEqual(1, titles.Count(title => title.StartsWith("Lock RG") && title.Contains("friend")));
            CollectionAssert.IsEmpty(Of(titles, "Lock BW"));
        }

        /// <summary>Nothing there could ask for a second press, and a shot would go past its question.</summary>
        [Test]
        public void InTheCleanViewThePaletteHasNoActOfAFight()
        {
            Sit(Lead());
            Hud.DisplayOptions.SetHudDensityPreset(TacSimHudDensityPreset.Cinematic, save: false);
            try
            {
                Tick();
                var titles = Titles();
                foreach (string gone in new[] { "Fire the main", "Exit", "Lock BA" }) CollectionAssert.IsEmpty(Of(titles, gone), gone);
            }
            finally
            {
                Hud.DisplayOptions.SetHudDensityPreset(TacSimHudDensityPreset.Standard, save: false);
            }
        }

        [Test]
        public void TheKeyForTheJammerOfAMacroIsTheAct()
        {
            Sit(Lead(@"{ ""ecm"": ""on"" }"));
            Assert.IsTrue(Fight.TakesVerb("emcon"));
            CollectionAssert.AreEqual(new[] { "emcon off" }, Sent);
            Push(Lead());
            Assert.IsTrue(Fight.TakesVerb("emcon"));
            Assert.AreEqual("This machine has no jammer.", Fight.WhyOff);
            Assert.AreEqual(1, Sent.Count);
        }

        /// <summary>A macro is an act of the screen too: it asks what the act asks, and nothing is called out over the view.</summary>
        [Test]
        public void AMacroIsTheActAndCallsNothingOut()
        {
            Sit(Lead());
            Hud.FloatingCallouts.ResetSessionState();
            Assert.IsTrue(Game.DispatchQuickMacroForTests("Leave", "exit"));
            CollectionAssert.IsEmpty(Sent);
            Assert.IsTrue(Fight.AsksToEnd);
            Assert.IsTrue(Game.DispatchQuickMacroForTests("Scan", "scan"));
            CollectionAssert.AreEqual(new[] { "scan BA" }, Sent);
            Assert.AreEqual(string.Empty, Hud.FloatingCallouts.LastShownText);
        }

        // ---- The directory -----------------------------------------------------------------------------------

        private TacSimOpsDirectory Directory => Hud.OpsDirectory;

        private void OpenDirectory(OpsDirectoryTab tab)
        {
            Directory.UpdateLiveRoom(null, TacSimActiveStage.SimulatorArena);
            Directory.SetOpen(true);
            Directory.SelectTab(tab);
        }

        [Test]
        public void TheDirectoryHasThePlacesThatTheServerTold()
        {
            Sit(Lead(), hasGround: false);
            OpenDirectory(OpsDirectoryTab.DeckDirectory);
            Assert.AreEqual(0, Directory.VisibleDirectoryRowCount, "the built-in ground is not this one");
            Assert.AreEqual("Asking for the map.", Directory.ModalMetaSnapshot);
            var ground = FightFrames.Ground;
            ground["match"] = Lead()["match"];
            Game.ArenaStage.ApplyLiveArenaMap(ground);
            Tick();
            OpenDirectory(OpsDirectoryTab.DeckDirectory);
            Assert.AreEqual(Fight.Ground.Places.Count, Directory.VisibleDirectoryRowCount);
            StringAssert.Contains("A  The Ford", Directory.GetDirectoryRowLabel(0));
            Assert.AreEqual("`DRIVE` sends your machine there. `SQUAD ADV` orders an advance there, to all.", Directory.DirectoryHintSnapshot, "nobody walks here");
            Assert.IsTrue(Directory.TriggerDirectoryRowAction(0, secondary: false));
            OpenDirectory(OpsDirectoryTab.DeckDirectory);
            Assert.IsTrue(Directory.TriggerDirectoryRowAction(1, secondary: true));
            CollectionAssert.AreEqual(new[] { "drive A", "ORDER ALL ADVANCE B" }, Sent);
        }

        [Test]
        public void TheDirectoryHasNoOrderForWhoCanOrderNobody()
        {
            Sit(Lead(@"{ ""command"": null, ""immobile"": true }"));
            OpenDirectory(OpsDirectoryTab.DeckDirectory);
            Assert.AreEqual("`DRIVE` sends your machine there.", Directory.DirectoryHintSnapshot);
            Assert.IsFalse(Directory.GetDirectoryRowInteractableForTests(0, secondary: false), "it cannot move");
            Assert.IsFalse(Directory.GetDirectoryRowInteractableForTests(0, secondary: true));
            Push(Practice());
            OpenDirectory(OpsDirectoryTab.DeckDirectory);
            Assert.IsTrue(Directory.TriggerDirectoryRowAction(0, secondary: true));
            CollectionAssert.AreEqual(new[] { Prefix + "ALL ADVANCE A" }, Sent);
        }

        [Test]
        public void TheDirectorySaysWhatTheFrameSays()
        {
            Sit(Lead(@"{ ""score"": { ""text"": ""10/11 shots hit (90%), 0 kills"" } }"));
            OpenDirectory(OpsDirectoryTab.ActiveOps);
            string words = Directory.OpsSummarySnapshot;
            foreach (string said in new[] { "IN A MATCH", "RA", "red team", "10/11 shots hit (90%), 0 kills", "Target BA", "hostile" }) StringAssert.Contains(said, words);
            Assert.IsTrue(Directory.IsArenaScanOpsInteractable);
            Push(Lead(@"{ ""wreck"": true }"));
            OpenDirectory(OpsDirectoryTab.ActiveOps);
            StringAssert.Contains("a wreck", Directory.OpsSummarySnapshot);
            Assert.IsFalse(Directory.IsArenaScanOpsInteractable);
            Push(FightFrames.Field);
            OpenDirectory(OpsDirectoryTab.ActiveOps);
            StringAssert.Contains("IN AN OPEN FIELD", Directory.OpsSummarySnapshot);
        }

        // ---- Signals -----------------------------------------------------------------------------------------

        private TacSimSceneAndIntelModal Signals => Hud.SceneIntelModal;

        private void OpenSignals()
        {
            Signals.SetActiveStage(TacSimActiveStage.SimulatorArena);
            Signals.SetOpen(true);
        }

        [Test]
        public void TheSignalsHaveTheRowsOfTheScreen()
        {
            var frame = ScreenPictures.SixSlots();
            Sit(frame);
            Signals.SelectTab(SceneIntelTab.RpScene);
            OpenSignals();
            Assert.AreEqual(SceneIntelTab.SignalContacts, Signals.ActiveTab);
            Assert.AreEqual(Fight.Contacts.Count, Signals.VisibleContactRowCount);
            for (int i = 0; i < Fight.Contacts.Count; i++) StringAssert.StartsWith($"<b>{Fight.Contacts[i].Name}</b>", Signals.GetContactRowSnapshotForTests(i));
            StringAssert.Contains("PRACTICE DETACHMENT", Signals.ContactDetailSnapshot);
            string near = $"{Fight.Frame.LockRangeM} m";
            Assert.AreNotEqual(Fight.Frame.LockRangeM, Fight.Frame.Lock.RangeM);
            StringAssert.Contains(near, Signals.GetContactRowSnapshotForTests(0), "one distance for the lock, the finer one");
            StringAssert.Contains(near, Signals.ContactDetailSnapshot);
            Signals.ClickPrimaryIntelActionForTests();
            StringAssert.StartsWith("scan ", Sent.Single());
            Game.ArenaStage.ExitArena();
            Tick();
            Signals.SetActiveStage(TacSimActiveStage.StationWalk);
            Assert.IsFalse(Signals.IsArenaSignalModeActive);
            StringAssert.Contains("SIGNAL PROPAGATION CONTACTS", Signals.ContactsHeaderSnapshot);
        }

        /// <summary>The same words as on the card of the target, for one that shows its side, for a wreck, and for the own machine when it is one.</summary>
        [Test]
        public void TheSignalsHaveTheWordsOfTheCard()
        {
            var frame = Lead(@"{ ""sight_m"": 450 }");
            var contacts = frame["contacts"].AsArray();
            contacts[0].With(@"{ ""aspect"": ""left"" }");
            contacts.Add(contacts[0].Clone().With(@"{ ""id"": ""w1"", ""designator"": ""BW"", ""aspect"": ""front"", ""moving"": false, ""health"": ""wreck"", ""reads_dead"": true, ""range_m"": 1550 }"));
            Sit(frame);
            OpenSignals();
            StringAssert.Contains(" · left side to you · ", Signals.GetContactRowSnapshotForTests(0));
            string wreck = Enumerable.Range(0, Fight.Contacts.Count).Select(Signals.GetContactRowSnapshotForTests).Single(row => row.StartsWith("<b>BW</b>"));
            foreach (string gone in new[] { "to you", "stands", "wreck · wreck" }) StringAssert.DoesNotContain(gone, wreck);
            StringAssert.Contains(TacSimFightWords.Distance(1550f), wreck);
            StringAssert.Contains("Sight 450 m", Signals.ContactDetailSnapshot);
            Push(Lead(@"{ ""sight_m"": 450, ""wreck"": true }"));
            OpenSignals();
            StringAssert.DoesNotContain("450", Signals.ContactDetailSnapshot + Signals.ContactsHeaderSnapshot);
            StringAssert.Contains("A wreck has no sensors.", Signals.ContactDetailSnapshot);
        }

        [Test]
        public void ARowLocksAlsoAFriendAndNeverAWreck()
        {
            var frame = Lead(@"{ ""lock"": null, ""ecm"": ""off"", ""rules"": [] }");
            var contacts = frame["contacts"].AsArray();
            contacts.Add(contacts[0].Clone().With(@"{ ""id"": ""f1"", ""designator"": ""RG"", ""relation"": ""friend"" }"));
            contacts.Add(contacts[0].Clone().With(@"{ ""id"": ""w1"", ""designator"": ""BW"", ""reads_dead"": true }"));
            Sit(frame);
            OpenSignals();
            for (int i = 0; i < Fight.Contacts.Count; i++) Signals.ClickContactRowForTests(i);
            CollectionAssert.AreEqual(Fight.Contacts.Where(one => !one.IsWreck).Select(one => $"lock {one.Name}"), Sent);
            CollectionAssert.IsSubsetOf(new[] { "lock RG" }, Sent);
            Assert.IsTrue(Signals.IsIntelSecondaryActionInteractable);
            Sent.Clear();
            Signals.ClickSecondaryIntelActionForTests();
            CollectionAssert.AreEqual(new[] { "emcon on" }, Sent);
            Push(Lead());
            OpenSignals();
            Assert.IsFalse(Signals.IsIntelSecondaryActionInteractable, "it has no jammer");
        }

        [Test]
        public void ARowAsksWhereARuleOfThePlayerWouldFireAtAFriend()
        {
            var frame = Lead(@"{ ""lock"": null, ""contacts"": [{ ""id"": ""f1"", ""designator"": ""RG"", ""relation"": ""friend"", ""range_m"": 90 }] }").With($@"{{ ""rules"": [{ScreenPictures.Rules(3)}] }}");
            Sit(frame);
            OpenSignals();
            Signals.ClickContactRowForTests(0);
            CollectionAssert.IsEmpty(Sent);
            Assert.AreEqual("Your rule would fire at RG. Press again to lock.", Fight.Asks);
            Signals.ClickContactRowForTests(0);
            CollectionAssert.AreEqual(new[] { "lock RG" }, Sent);
        }

        // ---- All of them -------------------------------------------------------------------------------------

        /// <summary>The chance of each gun stands in the card of the target and nowhere else. Nothing is called best, and nobody is a he or a she.</summary>
        [Test]
        public void NoneOfThemHasAChanceOrPicksForThePlayer()
        {
            Sit(Lead(@"{ ""rules"": [], ""score"": null }"));
            OpenDirectory(OpsDirectoryTab.ActiveOps);
            OpenSignals();
            var said = Titles().Where(title => !title.StartsWith("Fire by rule")).Concat(Palette.GetFilteredSubtitlesSnapshot().Where(words => !words.Contains("odds >="))).ToList();
            var ours = new List<string> { Directory.OpsSummarySnapshot, Signals.ContactDetailSnapshot, Signals.ContactsHeaderSnapshot, Squad.Words };
            ours.AddRange(Enumerable.Range(0, Signals.VisibleContactRowCount).Select(Signals.GetContactRowSnapshotForTests));
            ours.AddRange(said.SkipWhile(title => !title.StartsWith("Fire the main")).TakeWhile(title => !title.StartsWith("Exit")));
            string all = string.Join("\n", ours);
            StringAssert.DoesNotContain("%", all);
            foreach (string word in new[] { "best", "she", "her", "his", "weapons?", "odds", "chance" }) StringAssert.DoesNotMatch($@"(?i)\b{word}\b", all);
        }
    }
}
#endif
