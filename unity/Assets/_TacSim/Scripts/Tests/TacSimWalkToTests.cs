using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The act `Walk to ...`, which goes by the entry of a room: rooms of two stations can have one name.</summary>
    [TestFixture]
    internal sealed class TacSimWalkToTests
    {
        private const string Exchange = "room.c07_exchange", CeresGallery = "room.c01_berth_gallery";
        private GameObject _root;
        private TacSimGameCoordinator _game;
        private readonly List<string> _sent = new List<string>();

        [SetUp]
        public void SetUp()
        {
            _sent.Clear();
            _root = new GameObject("WalkTo");
            _game = _root.AddComponent<TacSimGameCoordinator>();
            _game.EnsureSubsystems();
            _game.Hud.ShowLoginOverlay(false);
            _game.Hud.OnCommandSubmitted += _sent.Add;
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            Object.DestroyImmediate(_root);
        }

        private void StandIn(string pack, string room)
        {
            _game.StationWorld.BuildStation(null, pack);
            _game.SimulateServerRoomViewForTests(MushProtocol.ParseRoomView(JsonNode.Parse($@"{{""id"":""#1"",""name"":""{room}"",""contents"":[],
                ""ambient"":{{""occupants"":{{""npcs"":[],""players"":[]}},""atlas"":{{""entry"":""{room}"",""neighborhood_pack"":""{pack}""}}}}}}")));
        }

        /// <summary>The Visiting Berth Gallery is a room of five stations.</summary>
        [Test]
        public void TheCoreShop_CanBeWalkedToOnCeres_AndFromStickneyThereIsNoButton()
        {
            StandIn("neighborhood.ceres_freeport", Exchange);
            var act = _game.Hud.WalkTo(CeresGallery, "Visiting Berth Gallery");
            Assert.AreEqual(("Walk to Visiting Berth Gallery", (string)null, true, TacSimKitKind.Leads), (act?.Label, act?.Names, act?.IsOn, act?.Kind));
            _game.Hud.OpenTerminal(TradeTerminalTab.Industry);
            _sent.Clear();
            act.Local();
            CollectionAssert.AreEqual(new[] { $"ui:walk_to {CeresGallery}" }, _sent);
            Assert.IsFalse(_game.Hud.IsTradePanelOpen, "the way on the floor begins outside of the window");

            StandIn("neighborhood.stickney_yards", "room.p08_exchange");
            Assert.IsNotNull(_game.Hud.WalkTo("room.p01_berth_gallery", "Visiting Berth Gallery"));
            Assert.IsNull(_game.Hud.WalkTo(CeresGallery, "Visiting Berth Gallery"), "the room of that name here is another one");
        }

        [Test]
        public void ThereIsNoButton_InTheRoomItself_AndWithoutAnEntry()
        {
            StandIn("neighborhood.ceres_freeport", CeresGallery);
            Assert.IsNull(_game.Hud.WalkTo(CeresGallery, "Visiting Berth Gallery"));
            Assert.IsNull(_game.Hud.WalkTo(null, "Visiting Berth Gallery"), "a carrier's bay has none");
            Assert.IsNull(_game.Hud.WalkTo("room.nowhere", "Nowhere"));
        }
    }
}
