using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TacSim.Character;
using TacSim.Core;
using TacSim.Net;
using TacSim.Space;
using UnityEngine;
using UnityEngine.EventSystems;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>
    /// The keys of the bridge, by the table that the web client (`bridgeKeys.test.ts`) and the terminal
    /// (`tui/pixel/bridge_keys.rs`) read too.
    /// </summary>
    [TestFixture]
    public sealed class TacSimBridgeKeyTests
    {
        private GameObject _root;

        [SetUp]
        public void SetUp() => _root = new GameObject("BridgeKeyTests");

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(_root);
            var es = Object.FindAnyObjectByType<EventSystem>();
            if (es != null) Object.DestroyImmediate(es.gameObject);
        }

        private static JsonNode Table()
        {
            for (string dir = TestContext.CurrentContext.TestDirectory; !string.IsNullOrEmpty(dir); dir = Path.GetDirectoryName(dir))
            {
                string path = Path.Combine(dir, "web", "src", "lib", "fixtures", "space", "bridge_keys.json");
                if (File.Exists(path)) return JsonNode.Parse(File.ReadAllText(path));
            }
            Assert.Fail("No table of the keys");
            return null;
        }

        private static KeyCode Named(string name)
        {
            switch (name)
            {
                case ",": return KeyCode.Comma;
                case ".": return KeyCode.Period;
                case "=": return KeyCode.Equals;
                case "-": return KeyCode.Minus;
                case "Left": return KeyCode.LeftArrow;
                case "Right": return KeyCode.RightArrow;
                case "Up": return KeyCode.UpArrow;
                case "Down": return KeyCode.DownArrow;
                default: return (KeyCode)System.Enum.Parse(typeof(KeyCode), name);
            }
        }

        private static IEnumerable<string> Words(JsonNode list) => list.AsArray().Select(word => word.AsString());

        /// <summary>A new helm for each key, so that none goes on from the one before.</summary>
        private List<string> Press(JsonNode frame, string name) => Press(frame, name, out _);

        private List<string> Press(JsonNode frame, string name, out string said)
        {
            var go = new GameObject("Helm");
            go.transform.SetParent(_root.transform);
            var coord = go.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            coord.Hud.ShowLoginOverlay(false);
            coord.Player.IsSeatedAtHelm = true;
            coord.SyncStageDirectorForTests(isAboardShip: true);
            coord.Hud.Overlays.SetHelmSeatedVisible(true);
            coord.SpaceStage.ApplyHolotankFeed(JsonNode.Parse(frame["holotank"].ToJson()));
            coord.SpaceStage.ApplyCockpitWithOrders(JsonNode.Parse(frame["cockpit"].ToJson()));
            var sent = new List<string>();
            coord.OnCommandDispatched += sent.Add;
            if (name.EndsWith("Tab")) coord.CycleTargetForTest(name == "Tab" ? 1 : -1);
            else coord.Hud.PressBridgeKey(Named(name));
            // U would take the ship off her passage, so it alone asks for a second press.
            if (name == "U" && coord.Hud.FloatingCallouts.LastShownText.StartsWith("Press again"))
            {
                Assert.IsEmpty(sent, "the first press of U sends nothing");
                coord.Hud.PressBridgeKey(Named(name));
            }
            said = coord.Hud.FloatingCallouts.LastShownText;
            Object.DestroyImmediate(go);
            string lockId = frame["cockpit"]["fire"].Str("lock_id", string.Empty);
            return sent.Select(line => lockId.Length > 0 && !line.StartsWith("+tac/lock") && line.StartsWith("+tac/")
                ? line.Replace(" " + lockId, string.Empty) : line).ToList();
        }

        [Test]
        public void EveryOrderKeyGivesTheLinesOfTheTable()
        {
            var table = Table();
            foreach (var row in table["orders"].AsArray())
                foreach (var press in row["cases"].AsArray())
                    foreach (string key in Words(row["keys"]))
                    {
                        CollectionAssert.AreEqual(Words(press["gives"]).ToList(), Press(table["frames"][press.Str("frame")], key, out string said),
                            $"{key} in {press.Str("frame")}");
                        if (press.ContainsKey("says")) Assert.AreEqual(press.Str("says"), said, key);
                    }
            foreach (string key in Words(table["no_order"]))
                Assert.IsEmpty(Press(table["frames"]["fight"], key), key);
        }

        [Test]
        public void TheViewKeysMoveTheHoloTank()
        {
            var rig = _root.AddComponent<TacSimCameraRig>();
            var turns = new Dictionary<string, int> { ["turn_left"] = -15, ["turn_right"] = 15 };
            foreach (var row in Table()["view"].AsArray())
            {
                string view = row.Str("view");
                // The HUD has V and Z, and asks the coordinator for the view.
                if (view == "next" || view == "zoom_cycle") continue;
                foreach (string key in Words(row["keys"]))
                {
                    rig.ResetBridgeHoloView();
                    rig.AdjustBridgeHoloZoom(-0.8f);
                    float yaw = rig.BridgeHoloYawDeg, zoom = rig.BridgeHoloZoomFactor;
                    rig.PressBridgeViewKey(Named(key));
                    Assert.AreEqual(turns.TryGetValue(view, out int turn) ? turn : 0, rig.BridgeHoloYawDeg - yaw, 0.01f, key);
                    Assert.AreEqual(view == "zoom_in" ? 1 : view == "zoom_out" ? -1 : 0, System.Math.Sign(rig.BridgeHoloZoomFactor - zoom), key);
                }
            }
        }

        [Test]
        public void TheDockingKeysThrustAsTheTableSays()
        {
            var table = Table();
            DockingControlInput Held(string name) => SpaceFlightController.DockingInputOf(key => key == Named(name));
            foreach (var row in table["docking"].AsArray())
            {
                var thrust = row["thrust"];
                // These two act once for each press, and not while they are held.
                if (thrust.ContainsKey("dampeners") || thrust.ContainsKey("abort")) continue;
                foreach (string key in Words(row["keys"]))
                {
                    var input = Held(key);
                    Assert.AreEqual(thrust.Int("trans_x", 0), input.TransX, key);
                    Assert.AreEqual(thrust.Int("trans_y", 0), input.TransY, key);
                    Assert.AreEqual(thrust.Int("closure", 0), input.ClosurePulse, key);
                    Assert.AreEqual(thrust.Int("pitch", 0), input.PitchTrim, key);
                    Assert.AreEqual(thrust.Int("yaw", 0), input.YawTrim, key);
                    Assert.AreEqual(thrust.Int("roll", 0), input.RollTrim, key);
                }
            }
            foreach (string key in Words(table["no_thrust"]).Append("LeftControl"))
                Assert.AreEqual(default(DockingControlInput), Held(key), key);
        }

        [Test]
        public void F1FiresAtTheHelmAndShowsTheKeysElsewhere()
        {
            var coord = _root.AddComponent<TacSimGameCoordinator>();
            coord.EnsureSubsystems();
            coord.Hud.ShowLoginOverlay(false);
            Assert.IsTrue(coord.Hud.F1ShowsTheKeys);
            coord.Hud.Overlays.SetHelmSeatedVisible(true);
            Assert.IsFalse(coord.Hud.F1ShowsTheKeys);
            coord.Hud.KeybindHelp.SetOpen(true);
            Assert.IsTrue(coord.Hud.F1ShowsTheKeys, "it closes them");
        }
    }
}
