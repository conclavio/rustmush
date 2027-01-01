using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using Time = TacSim.Time;

namespace TacSim.Tests
{
    /// <summary>1 to 9 at the helm press what stands there, and nothing for a second after it has changed by itself.</summary>
    [TestFixture]
    internal sealed class TacSimHelmKeysTests
    {
        private GameObject _root;
        private TacSimGameCoordinator _game;
        private readonly List<string> _sent = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _sent.Clear();
            _root = new GameObject("HelmKeys");
            _game = _root.AddComponent<TacSimGameCoordinator>();
            _game.EnsureSubsystems();
            _game.Hud.ShowLoginOverlay(false);
            _game.Hud.OnCommandSubmitted += _sent.Add;
            _game.Hud.Overlays.OnCommandRequested += _sent.Add;
            _game.TradeState.ApplyPortTradeFeed(JsonNode.Parse(@"{""enabled"":true,""ship"":{""hull_id"":""#200"",""docked"":false,""berth_state"":""under_way"",
                ""voyage"":{""status"":""under_way"",""destination"":""Stickney Yards"",""eta_real_seconds"":7500,""progress_permille"":300}}}"));
        }

        [TearDown]
        public void TearDown() => Object.DestroyImmediate(_root);

        private void Flies(string mode, string more = "")
        {
            _game.SpaceStage.ApplyCockpitWithOrders(JsonNode.Parse($@"{{""mode"":""{mode}"",""bridge"":{{""seat"":""command"",""assigned"":true}}{more}}}"));
            _game.SyncMmorpgHudFramesForTests(TacSimActiveStage.ShipHelmSeated);
        }

        private const string Fight = @",""bubble_active"":true,""hull_pct"":90,""fire"":{""lock_id"":""raider"",""mounts"":[{""id"":""l1"",""family"":""laser"",""state"":""ready""}]}";

        /// <summary>The bar of an encounter stands empty on a passage, and it took the numbers all the same.</summary>
        [Test]
        public void OnAPassage_ANumberDoesWhatItsEntrySays()
        {
            Flies("passage");
            var hud = _game.Hud;
            var inSight = hud.GetComponentsInChildren<UnityEngine.UI.Button>(false).Where(one => one.transform.parent != null && one.transform.parent.name == "QuickActionSlots").ToList();
            Assert.GreaterOrEqual(inSight.Count, 4);
            StringAssert.Contains("Sailing plan", inSight[2].GetComponentInChildren<UnityEngine.UI.Text>().text);
            Assert.IsTrue(hud.TriggerContextActionSlot(2));
            CollectionAssert.AreEqual(new[] { "ui:open_sailing" }, _sent);
        }

        [Test]
        public void WhenAnEncounterBegins_TheNumbersRestForASecond_AndWhenItEnds()
        {
            Flies("passage");
            Time.unscaledTime += 5f;
            Flies("bubble", Fight);
            var hud = _game.Hud;
            Assert.IsTrue(hud.Overlays.IsSpaceHelmActionBarActive);
            int at = Enumerable.Range(0, 8).First(slot => hud.Overlays.TriggerSpaceHelmActionSlot(slot));
            _sent.Clear();
            Time.unscaledTime += 0.9f;
            Assert.IsFalse(hud.TriggerContextActionSlot(at));
            CollectionAssert.IsEmpty(_sent);
            Time.unscaledTime += 0.2f;
            Assert.IsTrue(hud.TriggerContextActionSlot(at));

            Time.unscaledTime += 5f;
            _sent.Clear();
            Flies("passage");
            Assert.IsFalse(hud.TriggerContextActionSlot(2));
            Time.unscaledTime += 1.1f;
            Assert.IsTrue(hud.TriggerContextActionSlot(2));
            CollectionAssert.AreEqual(new[] { "ui:open_sailing" }, _sent);
        }

        /// <summary>A frame that says the same again holds no key back.</summary>
        [Test]
        public void TheSameFrameAgain_ChangesNothing()
        {
            Flies("bubble", Fight);
            Time.unscaledTime += 2f;
            Flies("bubble", Fight);
            Assert.Less(_game.Hud.HelmKeysRestUntil, Time.unscaledTime);
        }
    }
}
