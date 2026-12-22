using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Arena;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using TacSim.UI;
using UnityEngine;
using UnityEngine.EventSystems;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>Faults of the arena and space cockpit from docs/design/53a, by their B number.</summary>
    [TestFixture]
    public sealed class TacSimArenaAndSpaceCockpitFixTests
    {
        private GameObject _root;

        [SetUp]
        public void SetUp() => _root = new GameObject("CockpitFixTests");

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
            var es = Object.FindAnyObjectByType<EventSystem>();
            if (es != null) Object.DestroyImmediate(es.gameObject);
        }

        /// <summary>The frame a real server wrote, shared with the web client's tests.</summary>
        private static string ServerCockpitFrame()
        {
            string dir = TestContext.CurrentContext.TestDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                string path = Path.Combine(dir, "web", "src", "lib", "fixtures", "cockpit", "cockpit_frame.json");
                if (File.Exists(path)) return File.ReadAllText(path);
                dir = Path.GetDirectoryName(dir);
            }
            Assert.Fail("cockpit_frame.json was not found above the test directory");
            return string.Empty;
        }

        private TacSimHudController BuildHud(OocArenaController arena, SpaceFlightController space)
        {
            var hud = _root.AddComponent<TacSimHudController>();
            hud.BuildHud();
            hud.Overlays.BindControllers(null, arena, space);
            return hud;
        }

        [Test]
        public void B441_ThrottleKeysInTheArenaSendOneCommandEach()
        {
            var arena = _root.AddComponent<OocArenaController>();
            var hud = BuildHud(arena, null);
            arena.ApplyLiveCockpitFrame(JsonNode.Parse(ServerCockpitFrame()));
            hud.Overlays.RefreshArenaHud();
            Assert.IsTrue(hud.Overlays.IsArenaLiveCombatActive);

            var sent = new List<string>();
            arena.OnLiveCockpitVerbRequested += sent.Add;
            hud.Overlays.OnArenaCockpitVerbRequested += sent.Add;
            for (int slot = 0; slot < 4; slot++)
            {
                sent.Clear();
                KeyCode key = KeyCode.Alpha1 + slot;
                Assert.IsTrue(arena.HandleArenaCombatHotkey(key), $"{key} must still set the throttle");
                Assert.IsFalse(hud.TriggerContextActionSlot(slot), $"{key} must not also press the action bar");
                Assert.AreEqual(1, sent.Count, $"{key} sent: {string.Join(" | ", sent)}");
                StringAssert.StartsWith("SPEED", sent[0].ToUpperInvariant());
            }

            sent.Clear();
            Assert.IsFalse(arena.HandleArenaCombatHotkey(KeyCode.Alpha6));
            Assert.IsTrue(hud.TriggerContextActionSlot(5), "Key 6 is not a throttle key and keeps its slot");
            Assert.AreEqual(1, sent.Count);
        }

        [Test]
        public void B442_NoKeyPressesTheButtonThatWasClickedLast()
        {
            var ensure = typeof(TacSimHudController).GetMethod("EnsureEventSystem", BindingFlags.Static | BindingFlags.NonPublic);
            Assert.IsFalse(((EventSystem)ensure.Invoke(null, null)).sendNavigationEvents);
        }

        [Test]
        public void B134_RuleTermsAreReadWhereTheServerPutsThem()
        {
            var arena = _root.AddComponent<OocArenaController>();
            arena.ApplyLiveCockpitFrame(JsonNode.Parse(ServerCockpitFrame()));
            var rule = arena.State.Rules.First(r => r.Action == "fire");
            Assert.AreEqual("cannon", rule.Weapon);
            Assert.AreEqual("lock", rule.Target);
            Assert.AreEqual(60, rule.MinPercent);
        }

        [Test]
        public void B134_AutoFireOddsFollowTheRuleOnTheServer()
        {
            var arena = _root.AddComponent<OocArenaController>();
            var hud = BuildHud(arena, null);
            arena.ApplyLiveCockpitFrame(JsonNode.Parse(ServerCockpitFrame().Replace("\"min_permille\": 600", "\"min_permille\": 400")));
            hud.Overlays.RefreshArenaHud();
            Assert.AreEqual(40, hud.Overlays.AutoFireOddsThresholdPct);
        }

        [Test]
        public void B449_AContactWithNoReadingStaysUnknown()
        {
            var arena = _root.AddComponent<OocArenaController>();
            arena.ApplyLiveCockpitFrame(JsonNode.Parse(ServerCockpitFrame()));
            ArenaContactState Contact(string id) => arena.State.Contacts.First(c => c.Designator == id);

            Assert.AreEqual("unknown", Contact("X3").HealthWord);
            Assert.AreEqual("?", Contact("X3").Party);
            Assert.AreEqual("unknown", Contact("RB").HealthWord);
            Assert.AreEqual("R", Contact("RB").Party);
            Assert.AreEqual("crippled", Contact("BA").HealthWord);
            Assert.AreEqual(1, arena.State.BlueAliveCount, "Only BA is known to be blue");
        }

        [Test]
        public void B449_AContactIsPaintedAgainWhenItsSideBecomesKnown()
        {
            var arena = _root.AddComponent<OocArenaController>();
            string Frame(string party) => @"{ ""seated"": true, ""match"": 7, ""callsign"": ""R1"", ""party"": ""R"", ""contacts"": [
                { ""designator"": ""X3"", ""cell"": [14, 7], ""party"": " + party + @", ""health"": null } ] }";
            TacSim.World.SpawnedGroundVehicleRig Rig() =>
                ((Dictionary<string, TacSim.World.SpawnedGroundVehicleRig>)typeof(OocArenaController)
                    .GetField("_contactRigs", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(arena))["X3"];
            string Paint() => Rig().GroundIffRingRenderer.sharedMaterial.name;

            arena.ApplyLiveCockpitFrame(JsonNode.Parse(Frame("null")));
            string unknownPaint = Paint();
            Assert.IsFalse(Rig().HealthBarRoot.activeSelf, "No reading draws no health bar");
            StringAssert.DoesNotContain("Blue", unknownPaint);
            arena.ApplyLiveCockpitFrame(JsonNode.Parse(Frame("\"B\"")));
            Assert.AreNotEqual(unknownPaint, Paint());
        }

        [Test]
        public void B452_EachFacingCountsEverySection()
        {
            var arena = _root.AddComponent<OocArenaController>();
            string Frame(int hullFront) => @"{ ""seated"": true, ""match"": 7, ""callsign"": ""R1"", ""party"": ""R"", ""sections"": [
                { ""id"": ""hull"", ""internals"": 60, ""internals_max"": 60, ""facets"": [
                    { ""id"": ""front"", ""armor"": " + hullFront + @", ""armor_max"": 80 }, { ""id"": ""rear"", ""armor"": 15, ""armor_max"": 30 } ] },
                { ""id"": ""turret"", ""internals"": 30, ""internals_max"": 30, ""facets"": [
                    { ""id"": ""front"", ""armor"": 20, ""armor_max"": 20 }, { ""id"": ""rear"", ""armor"": 10, ""armor_max"": 10 } ] } ] }";
            string hit = string.Empty;
            arena.OnPlayerArmorDamaged += (facet, delta, inside) => hit = $"{facet} {delta}";

            arena.ApplyLiveCockpitFrame(JsonNode.Parse(Frame(80)));
            Assert.AreEqual(100, arena.State.ArmorFrontPct);
            Assert.AreEqual(63, arena.State.ArmorRearPct, 1);

            arena.ApplyLiveCockpitFrame(JsonNode.Parse(Frame(30)));
            Assert.AreEqual(50, arena.State.ArmorFrontPct, "30 of 80 on the hull and 20 of 20 on the turret");
            Assert.AreEqual("FRONT 50", hit, "A hit on the hull front must reach the alert although the turret front is whole");
        }
    }
}
