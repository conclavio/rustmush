using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>The orders of the bridge come from the rows of `space.cockpit`, and the space log from its frames (CL.8e).</summary>
    [TestFixture]
    public sealed class TacSimSpaceOrderTests
    {
        private const string Refusal = "Your bridge station (none) does not control the ship.";
        private GameObject _root;

        [SetUp]
        public void SetUp() => _root = new GameObject("SpaceOrderTests");

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
            var es = Object.FindAnyObjectByType<EventSystem>();
            if (es != null) Object.DestroyImmediate(es.gameObject);
        }

        /// <summary>A table or a sample that the tests of all three clients read.</summary>
        private static JsonNode Fixture(string name)
        {
            for (string dir = TestContext.CurrentContext.TestDirectory; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
            {
                string path = Path.Combine(dir, "web", "src", "lib", "fixtures", "space", name);
                if (File.Exists(path)) return JsonNode.Parse(File.ReadAllText(path));
            }
            Assert.Fail("No fixture " + name);
            return null;
        }

        private TacSimGameCoordinator Bridge(out List<string> sent)
        {
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            coord.Hud.ShowLoginOverlay(false);
            coord.Player.IsSeatedAtHelm = true;
            coord.SyncStageDirectorForTests(isAboardShip: true);
            coord.Hud.Overlays.SetHelmSeatedVisible(true);
            var lines = sent = new List<string>();
            coord.OnCommandDispatched += lines.Add;
            return coord;
        }

        private static JsonNode Fight() => JsonNode.Parse(@"{
            ""seated"": true, ""mode"": ""bubble"", ""hull_pct"": 90, ""delta_v_mps"": 500, ""emcon"": ""STD"", ""pdc_mode"": ""AUTO"",
            ""fire"": { ""lock_id"": ""raider"", ""lock"": { ""id"": ""raider"", ""label"": ""Raider"", ""range_m"": 9000, ""facet"": ""front"" },
                ""mounts"": [ { ""id"": ""l1"", ""family"": ""laser"", ""mode"": ""offense"", ""state"": ""ready"" } ] } }");

        private static void ShowContacts(SpaceFlightController space) => space.ApplyHolotankFeed(JsonNode.Parse(@"{ ""range_km"": 100, ""contacts"": [
            { ""id"": ""self"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 },
            { ""id"": ""raider"", ""label"": ""Raider"", ""relation"": ""hostile"", ""locked"": true, ""x_km"": 9, ""y_km"": 0, ""z_km"": 0 } ] }"));

        /// <summary>The button that ends the wait beside a disabled ship, by the table that the web and the terminal read.</summary>
        [Test]
        public void GoOnHasTheSecondsOfTheWaitAndNoOthers()
        {
            var coord = Bridge(out var sent);
            var space = coord.SpaceStage;
            foreach (var row in Fixture("voyage_waits.json")["cases"].AsArray())
            {
                var frame = Fixture("space_cockpit_waiting.json");
                foreach (string key in new[] { "goes_on_in_s", "hold" }) frame.RemoveKey(key);
                foreach (var key in row["frame"].AsObject()) frame[key.Key] = key.Value;
                space.ApplyCockpitFeed(frame);
                int? left = space.GoesOnInS(space.GoesOnToldAt + row.Float("after_s", 0f));
                Assert.AreEqual(row["go_on_s"].IsNumber ? row.Int("go_on_s", 0) : (int?)null, left, row.Str("name"));
                coord.Hud.Overlays.CountGoOn(space.GoesOnToldAt + row.Float("after_s", 0f));
                Assert.AreEqual(left > 0 ? $"GO ON\n({left} s)" : "GO ON", GoOn(coord).GetComponentInChildren<Text>().text, row.Str("name"));
            }

            space.ApplyCockpitFeed(Fixture("space_cockpit_waiting.json"));
            Assert.AreEqual(24, space.GoesOnInS(space.GoesOnToldAt));
            Assert.IsTrue(space.IsFlownByHand);
            GoOn(coord).onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+helm/resume" }, sent, "one press");
            space.ApplyCockpitFeed(Fixture("space_cockpit_approach.json"));
            Assert.IsTrue(space.ApproachFlies && space.CanCutThrust && !space.IsFlownByHand);
            space.EndFlight();
            Assert.IsFalse(space.ApproachFlies);
        }

        [Test]
        public void GoOnIsOffInTheCollarAndNotThereWhenNothingWaits()
        {
            var coord = Bridge(out var sent);
            const string why = "Drifter is in the collar. Tow it or let it go first.";
            JsonNode Frame(string reason)
            {
                var frame = JsonNode.Parse(Fight().ToJson());
                return frame.WithOrders(("+helm/resume", reason));
            }
            coord.SpaceStage.ApplyCockpitFeed(Frame(why));
            Assert.IsTrue(GoOn(coord).gameObject.activeSelf);
            Assert.IsFalse(GoOn(coord).interactable);
            Assert.AreEqual(why, GoOn(coord).GetComponent<TacSimOrderButton>().Reason);
            // An older server has neither the row nor the keys.
            coord.SpaceStage.ApplyCockpitFeed(Frame(null));
            Assert.IsFalse(GoOn(coord).gameObject.activeSelf);
            Assert.IsNull(coord.SpaceStage.GoesOnInS(0f));
            Assert.IsTrue(coord.SpaceStage.IsFlownByHand);
            Assert.IsEmpty(sent);
        }

        [TestCase("+tac/lock")]
        [TestCase("+helm/thrust")]
        public void HInAHailSendsNeitherLineWhenOneIsRefused(string order)
        {
            var coord = Bridge(out var sent);
            var frame = Fixture("bridge_keys.json")["frames"]["hailed"]["cockpit"];
            coord.SpaceStage.ApplyCockpitFeed(JsonNode.Parse(frame.ToJson()).WithOrders((order, Refusal)));
            coord.Hud.PressBridgeKey(KeyCode.H);
            Assert.IsEmpty(sent);
            Assert.AreEqual(Refusal, coord.Hud.FloatingCallouts.LastShownText);
        }

        private static Button GoOn(TacSimGameCoordinator coord) =>
            coord.Hud.GetComponentsInChildren<Button>(true).Single(button => button.name == "SpaceGoOn");

        [Test]
        public void CL8e_ALineIsAnsweredByTheRowThatTheOtherClientsAsk()
        {
            var table = Fixture("bridge_orders.json");
            Assert.Greater(table["cases"].Count, 20);
            foreach (var row in table["cases"].AsArray())
            {
                string name = row.Str("frame"), line = row.Str("line");
                var gate = TacSimSpaceOrders.Gate(name.EndsWith(".json") ? Fixture(name) : table["frames"][name], line);
                string state = !gate.Offered ? "none" : gate.Interactable ? "on" : "off";
                Assert.AreEqual(row.Str("state"), state, $"{name}: {line}");
                if (state == "off") Assert.AreEqual(row.Str("reason"), gate.Reason, $"{name}: {line}");
            }
        }

        [Test]
        public void CL8e_TheLogSaysWhatChangedAsTheOtherClientsDo()
        {
            foreach (var row in Fixture("bridge_changes.json")["cases"].AsArray())
            {
                var said = TacSimSpaceCombatTactics.CockpitChanges(row["before"], row["after"]).Select(e => $"{e.Tag}: {e.Summary}");
                CollectionAssert.AreEqual(row["lines"].AsArray().Select(l => $"{l[0].AsString()}: {l[1].AsString()}"), said, row.Str("name"));
            }
        }

        [Test]
        public void CL8e_TheSpaceLogTakesNoLineOfText()
        {
            var coord = Bridge(out _);
            foreach (string line in new[]
            {
                "PDC auto-intercept enabled.", "Target lock acquired on `raider`.", "EMCON posture set: ghost",
                "[PICKET] Republic Customs Corvette `customs_1` inspected `carrier_1` manifest: customs clearance granted.",
                "[RADIO +0.020s light-lag (6000 m)] Republic Customs Corvette: \"Heave-to under 10 m/s"
            })
            {
                coord.SimulateServerSystemLineForTests(line);
                coord.SimulateServerNarrativeForTests(new MushNarrativeEvent { Kind = "emit", Text = line });
            }
            Assert.AreEqual("ALL", coord.Hud.Overlays.GetSpaceLogFilterLabelForTests(0));
            coord.Hud.Overlays.TakeSpaceCombatRows(JsonNode.Parse(@"{ ""emcon"": ""STD"" }"));
            coord.Hud.Overlays.TakeSpaceCombatRows(JsonNode.Parse(@"{ ""emcon"": ""GHOST"" }"));
            StringAssert.Contains("EMCON is ghost.", coord.Hud.Overlays.SpaceCombatLogSnapshot);
        }

        [Test]
        public void CL8e_AKeyWhoseOrderIsOffSaysWhyAndSendsNothing()
        {
            var coord = Bridge(out var sent);
            ShowContacts(coord.SpaceStage);
            var callouts = coord.Hud.FloatingCallouts;
            string[] keys = { "beam", "torp", "railgun", "scan", "pdc" };
            coord.SpaceStage.ApplyCockpitFeed(Fight().WithNoOrders(Refusal));
            sent.Clear();
            foreach (string key in keys)
            {
                callouts.ShowCallout("-", Color.white);
                coord.TriggerSpaceCombatHotkeyForTests(key);
                Assert.AreEqual(Refusal, callouts.LastShownText, key);
            }
            callouts.ShowCallout("-", Color.white);
            coord.TriggerSpaceQuickFireForTests();
            Assert.AreEqual(Refusal, callouts.LastShownText);
            callouts.ShowCallout("-", Color.white);
            coord.CycleTargetForTest(1);
            Assert.AreEqual(Refusal, callouts.LastShownText);
            Assert.IsEmpty(sent);

            // What the player types is for the server to answer.
            coord.DispatchCommandForTests("+tac/scan");
            CollectionAssert.AreEqual(new[] { "+tac/scan" }, sent);
            sent.Clear();

            coord.SpaceStage.ApplyCockpitFeed(Fight().WithOrders());
            foreach (string key in keys) coord.TriggerSpaceCombatHotkeyForTests(key);
            Assert.AreEqual(keys.Length, sent.Count);
        }

        [Test]
        public void CL8e_AContactAndTheTargetCardFollowTheRows()
        {
            var coord = Bridge(out var sent);
            var overview = coord.Hud.TacticalOverview;
            var card = coord.Hud.UnitFrames;
            ShowContacts(coord.SpaceStage);
            void Draw()
            {
                overview.SyncOverview(TacSimActiveStage.ShipHelmSeated, forceImmediate: true);
                coord.SyncMmorpgHudFramesForTests(TacSimActiveStage.ShipHelmSeated);
                sent.Clear();
            }

            coord.SpaceStage.ApplyCockpitFeed(Fight().WithNoOrders(Refusal));
            Draw();
            Assert.IsFalse(overview.GetRowPrimaryInteractableForTests(0) || overview.GetRowSecondaryInteractableForTests(0));
            Assert.IsFalse(card.TargetAction1Interactable || card.TargetAction2Interactable || card.TargetAction3Interactable);
            overview.ClickRowByIndex(0);
            overview.ClickRowSecondaryByIndex(0);
            Assert.IsFalse(coord.SpaceStage.TryHandleOrbital3DClick("raider"));
            Assert.IsEmpty(sent);

            coord.SpaceStage.ApplyCockpitFeed(Fight().WithOrders(("+tac/beam", Refusal)));
            Draw();
            Assert.IsTrue(overview.GetRowPrimaryInteractableForTests(0));
            Assert.IsFalse(overview.GetRowSecondaryInteractableForTests(0) || card.TargetAction1Interactable);
            Assert.IsTrue(card.TargetAction2Interactable && card.TargetAction3Interactable);
            overview.ClickRowByIndex(0);
            CollectionAssert.AreEqual(new[] { "+tac/lock raider" }, sent);
        }

        [Test]
        public void CL8e_AnEnemyThatIsNotTheLockIsLockedAndNotJudgedByTheRowOfTheBeam()
        {
            var coord = Bridge(out var sent);
            var overview = coord.Hud.TacticalOverview;
            const string NoLock = "Specify a target contact or acquire a +tac/lock first.", Friend = "Cannot fire on a friendly contact.";
            void Draw(string lockId, string beam)
            {
                string Contact(string id, string relation, int km) => @"{ ""id"": """ + id + @""", ""kind"": ""ship"", ""relation"": """ + relation +
                    @""", ""locked"": " + (id == lockId ? "true" : "false") + @", ""x_km"": " + km + @", ""y_km"": 0, ""z_km"": 0 }";
                coord.SpaceStage.ApplyHolotankFeed(JsonNode.Parse(@"{ ""range_km"": 100, ""contacts"": [
                    { ""id"": ""self"", ""you"": true, ""x_km"": 0, ""y_km"": 0, ""z_km"": 0 }, " +
                    Contact("near", "hostile", 5) + ", " + Contact("far", "hostile", 9) + ", " + Contact("ally", "friendly", 20) + " ] }"));
                var frame = JsonNode.Parse(@"{ ""seated"": true, ""mode"": ""bubble"", ""hull_pct"": 90, ""delta_v_mps"": 500,
                    ""fire"": { ""lock_id"": " + (lockId == null ? "null" : "\"" + lockId + "\"") + @", ""lock"": null, ""mounts"": [] } }");
                coord.SpaceStage.ApplyCockpitFeed(beam == null ? frame.WithOrders() : frame.WithOrders(("+tac/beam", beam)));
                overview.SyncOverview(TacSimActiveStage.ShipHelmSeated, forceImmediate: true);
                sent.Clear();
            }
            int Row(string id) => Enumerable.Range(0, overview.VisibleRowCount).First(i => overview.GetRowLabelSnapshotForTests(i).Contains(id));
            void Presses(string id, string label, string line)
            {
                Assert.AreEqual(label, overview.GetRowActionLabelForTests(Row(id)), id);
                Assert.AreEqual(line != null, overview.GetRowSecondaryInteractableForTests(Row(id)), id);
                overview.ClickRowSecondaryByIndex(Row(id));
                CollectionAssert.AreEqual(line == null ? new string[0] : new[] { line }, sent, id);
            }

            Draw(null, NoLock);
            Presses("near", "LOCK", "+tac/lock near");
            Draw("ally", Friend);
            Presses("far", "LOCK", "+tac/lock far");
            Draw("near", null);
            Presses("far", "LOCK", "+tac/lock far");
            Draw("near", null);
            Presses("near", "BEAM", "+tac/beam near");
            Draw("near", "No laser fired: cycling, ready in 4 s.");
            Presses("near", "BEAM", null);
        }

        [Test]
        public void CL8e_AClickOnAButtonThatIsOffGivesTheReason()
        {
            var coord = Bridge(out _);
            coord.SpaceStage.ApplyCockpitFeed(Fight().WithOrders(("+tac/decoy", "A decoy is up."), ("+helm/tow release", null)));
            coord.Hud.Overlays.RefreshSpaceFireCard();
            Button Of(string field) => (Button)typeof(TacSimMissionOverlays)
                .GetField(field, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(coord.Hud.Overlays);

            var decoy = Of("_spaceDecoyBtn");
            Assert.IsFalse(decoy.interactable);
            decoy.GetComponent<TacSimOrderButton>().OnPointerClick(null);
            Assert.AreEqual("A decoy is up.", coord.Hud.FloatingCallouts.LastShownText);

            Assert.IsFalse(Of("_spaceRelTowBtn").gameObject.activeSelf, "An order that is not there has no button");
            var scan = Of("_spaceScanSlotBtn");
            Assert.IsTrue(scan.interactable);
            Assert.IsNull(scan.GetComponent<TacSimOrderButton>().Reason);
        }

        /// <summary>A ship of which nobody has said how its hull is has no whole hull, and no standard emissions.</summary>
        [Test]
        public void WhatTheLastFrameSaid_IsKnownForEachByItself()
        {
            var space = _root.AddComponent<SpaceFlightController>();
            (bool, bool, bool) Has() => (space.HasHullPct, space.HasHeat, space.HasEmcon);
            Assert.AreEqual((false, false, false), Has());
            space.ApplyCockpitFeed(JsonNode.Parse(@"{""mode"":""docked"",""hull_pct"":91,""heat_permille"":0,""emcon"":""standard""}"));
            Assert.AreEqual((true, true, true), Has());
            space.ApplyCockpitFeed(JsonNode.Parse(@"{""mode"":""docked"",""hull_pct"":null,""decoys_remaining"":4}"));
            Assert.AreEqual((false, false, false), Has());
            space.ApplyCockpitFeed(JsonNode.Parse(@"{""mode"":""docked"",""hull_pct"":0,""emcon"":""""}"));
            Assert.AreEqual((true, false, false), Has());
            space.ApplyCockpitFeed(JsonNode.Parse(@"{""active"":false}"));
            Assert.AreEqual((false, false, false), Has());
        }

        [Test]
        public void CL8e_TheHelmBarAndTheSheetFollowTheRows()
        {
            var coord = Bridge(out _);
            var space = coord.SpaceStage;
            string[] all = { "35%", "ghost", "std", "prograde", "autopilot", "run_picket", "dock" };
            foreach (bool on in new[] { true, false })
            {
                space.ApplyCockpitFeed(on ? Fight().WithOrders() : Fight().WithNoOrders(Refusal));
                coord.Hud.UpdateHelmStatus(space.ThrottlePermille, space.EmconPosture, space);
                foreach (string key in all) Assert.AreEqual(on, coord.Hud.GetHelmOpsButtonInteractableForTests(key), key);
                Assert.AreEqual(on, coord.Hud.CharacterSheet.ClickSpaceFitActionForTests("scan"));
            }
        }
    }
}
