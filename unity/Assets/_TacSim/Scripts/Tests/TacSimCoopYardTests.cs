using System;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using static TacSim.Tests.WorksFrames;

namespace TacSim.Tests
{
    /// <summary>The Co-op yard: the two fits of a Dray, the button for the one that the ship does not have, and the one sentence of the server that is in the way.</summary>
    [TestFixture]
    internal sealed class TacSimCoopYardTests
    {
        private const string Rig = "Rig 1 is still in the Salt Moth's bay; return it to Occator first.", Desk = "Refits are signed at the Registry & Co-op Desk in Ceres Freeport.", Already = "The Salt Moth is already a standard Dray.";
        private const string StandardCard = "Standard Dray\nThe bay is sealed, and the hold has its full size.\nHold 100 t and 120 m³\nVehicle bay sealed", ProspectorCard = "Dray-P, prospector\nA bay for 2 rigs aft of the hold, which is smaller then.\nHold 86 t and 103.2 m³\nVehicle bay 2 rigs";

        private static void With(Action<WorksOrdersStage> check, Action<RecordedPortServer> before)
        {
            using var stage = new WorksOrdersStage(before);
            check(stage.Open(TacSimWorksSection.CoopYard));
        }

        private static Action<RecordedPortServer> Dray(string why) => server => Refit(server, "tacsim.unit.dray", "Dray", why, Already);
        private static string Now(string card) => card.Insert(card.IndexOf('\n'), "\nFitted now");

        [Test]
        public void AStandardDray_BecomesAProspector_OnTheSecondPress() => With(stage =>
        {
            Assert.AreEqual(("Co-op yard", "Salt Moth · Dray · FPC-D-0401"), (stage.Yard.Title, stage.Yard.Line));
            Assert.AreEqual($"{Now(StandardCard)}\n{ProspectorCard}\nRefit to Dray-P", stage.Yard.Words, "the card of today has neither a button nor the reason that the server sends for it");
            float y = stage.Yard.ButtonOf("prospector").Root.anchoredPosition.y;
            stage.Press("refit:prospector");
            StringAssert.Contains("Press again to send: refits the Salt Moth as a Dray-P, with a bay for 2 rigs. The hold then takes 86\u00a0t and 103.2\u00a0m³, now 100\u00a0t and 120\u00a0m³. It takes no money and no time.", stage.Yard.Words);
            Assert.AreEqual(y, stage.Yard.ButtonOf("prospector").Root.anchoredPosition.y, "the button stays under the mouse");
            CollectionAssert.IsEmpty(stage.Sent);
            stage.Server.Asked.Clear();
            stage.Press("refit:prospector");
            stage.Press("refit:prospector");
            CollectionAssert.AreEqual(new[] { "+coop/refit prospector" }, stage.Sent);
            Assert.AreEqual(TacSimKitState.Sent, stage.Yard.ButtonOf("prospector").State);
            stage.Settle();
            Assert.AreEqual(1, stage.Server.Asked.Count(ask => ask.StartsWith("port.fleet")), "the ship is read again");
            stage.Works.Acts.Tick();
            Assert.AreEqual(TacSimKitState.Rest, stage.Yard.ButtonOf("prospector").State, "it is no other ship, so the server refused it, and the player can try again");
            WorksOrdersStage.KeepsTheRules(stage.Yard.Words);
        }, Dray(null));

        [Test]
        public void BesideARun_NoRefitGoesOut() => With(stage =>
        {
            stage.Game().CoordinatorBatchQueueForTests.Enqueue(new[] { "+market/buy 1=1", "+market/buy 2=1" }, _ => { });
            stage.Works.Draw();
            Assert.AreEqual((TacSimKitState.Off, TacSimWorksOrdersView.RunIsOut), (stage.Yard.ButtonOf("prospector").State, stage.Yard.ButtonOf("prospector").Line));
        }, Dray(null));

        /// <summary>The cards change roles. What the server says against the fit that the ship has is not shown.</summary>
        [Test]
        public void AProspector_BecomesAStandardDrayAgain() => With(stage =>
        {
            Assert.AreEqual($"{StandardCard}\nRefit to standard Dray\nWalk to the Registry & Co-op Desk\n{Rig}\n{Now(ProspectorCard)}", stage.Yard.Words);
            Refit(stage.Server, "tacsim.unit.dray_p", "Dray-P", "The Salt Moth is already a Dray-P.", null);
            stage.Yard.Ask();
            stage.Settle();
            stage.Press("refit:standard");
            StringAssert.Contains("Press again to send: refits the Salt Moth as a standard Dray, without a bay. The hold then takes 100\u00a0t and 120\u00a0m³, now 86\u00a0t and 103.2\u00a0m³. It takes no money and no time.", stage.Yard.Words);
            stage.Press("refit:standard");
            CollectionAssert.AreEqual(new[] { "+coop/refit standard" }, stage.Sent);
        }, server => Refit(server, "tacsim.unit.dray_p", "Dray-P", Rig, Rig));

        /// <summary>The server names the room only in the last of its checks, so the way there goes by where the player is, whatever else is in the way.</summary>
        [Test]
        public void TheWayToTheDesk_StandsBesideAButtonThatIsOff_UnlessThePlayerIsThere() => With(stage =>
        {
            const string hold = "The Salt Moth's hold must be empty but for her tank and stores before the yard refits her.";
            StringAssert.Contains(hold, stage.Yard.Words);
            Assert.AreEqual("Walk to the Registry & Co-op Desk", stage.Yard.WalkOf("prospector").Says);
            stage.Stage.StandIn("neighborhood.ceres_freeport", TacSimCoopYard.OfficeEntry);
            stage.Settle();
            Assert.IsNull(stage.Yard.WalkOf("prospector"));
            StringAssert.Contains(hold, stage.Yard.Words);
            stage.Stage.StandIn("neighborhood.stickney_yards", "room.p02_pressure");
            stage.Settle();
            Assert.IsNull(stage.Yard.WalkOf("prospector"), "nobody walks to another port");
            CollectionAssert.IsEmpty(stage.Sent);
        }, Dray("The Salt Moth's hold must be empty but for her tank and stores before the yard refits her."));

        [Test]
        public void TheWayToTheDesk_WalksThere_AndClosesTheWindow() => With(stage =>
        {
            stage.Press($"walk:{TacSimCoopYard.OfficeEntry}");
            Assert.IsFalse(stage.Hud.IsTradePanelOpen);
        }, Dray(Desk));

        /// <summary>The one constant on the room is that of the programme at Ceres. That of Aitken is another one.</summary>
        [Test]
        public void TheRoomOfTheDesk_IsThatOfTheLane()
        {
            var ceres = JsonNode.Parse(ShippedLane.Rust("tacsim/content/lane/ceres_phobos.json"))["entries"]["ceres_port"]["def"];
            StringAssert.EndsWith($".{TacSimCoopYard.OfficeEntry}", ceres["programme"].Str("office"));
        }

        // ---- What nobody can refit --------------------------------------------------------------------------------------

        private static string Over(Action<JsonNode, JsonNode> change)
        {
            string over = null;
            With(stage =>
            {
                over = stage.Yard.Yard.Over;
                StringAssert.Contains("Hold 100 t and 120 m³", stage.Yard.Words, "the figures stand all the same");
                CollectionAssert.IsEmpty(stage.KitButtons.Where(button => button.Id.StartsWith("refit:") || button.Id.StartsWith("walk:")));
            }, server =>
            {
                Dray(null)(server);
                var fleet = server.Frames["port.fleet"];
                change(fleet, fleet["hulls"]["rows"][0]);
            });
            return over;
        }

        [Test]
        public void WhereThereIsNothingToRefit_OneLineOverBothCardsSaysWhy()
        {
            Assert.AreEqual(TacSimCoopYard.NotTold, Over((_, hull) => hull["refit"] = JsonNode.Null));
            Assert.AreEqual(TacSimCoopYard.NoYard, Over((_, hull) => hull["refit"] = JsonNode.NewArray()));
            Assert.AreEqual(TacSimCoopYard.Unknown, Over((_, hull) => hull.RemoveKey("refit")));
            Assert.AreEqual("Your ship was lost.", Over((fleet, _) => (fleet["commanded_hull_id"], fleet["no_ship_text"]) = (JsonNode.Null, Text("Your ship was lost."))));
            const string other = "The Co-op refits only a Dray of its own programme.";
            Assert.AreEqual(other, Over((_, hull) =>
            {
                hull["unit"] = Text("tacsim.unit.tycho_lifter");
                foreach (var choice in hull["refit"].AsArray()) (choice["can_refit"], choice["refit_blocked_text"]) = (JsonNode.FromBool(false), Text(other));
            }));
        }

        [Test]
        public void WhileTheYardIsAsked_AndWithoutAnAnswer_TheFiguresStand()
        {
            using var stage = new WorksOrdersStage(Dray(null));
            stage.Server.Silent = true;
            stage.Open(TacSimWorksSection.CoopYard);
            StringAssert.StartsWith($"{TacSimCoopYard.Asking}\n{StandardCard}\n{ProspectorCard}", stage.Yard.Words, "which one the ship has is not known");
            stage.Server.Silent = false;
            stage.Server.Refusal = "You ask too fast.";
            stage.Settle(20_000);
            StringAssert.StartsWith("You ask too fast.", stage.Yard.Words);
            Assert.IsTrue(stage.Yard.Yard.IsRefused);
        }

        // ---- What it asks for -------------------------------------------------------------------------------------------

        /// <summary>No hint of the ships tells of the hold, of the bay, of the rigs or of the room, and the yard goes by all four.</summary>
        [Test]
        public void ItAsksAgain_WhenWhatTheYardGoesByHasChanged() => With(stage =>
        {
            int Asks() => stage.Server.Asked.Count(ask => ask.StartsWith("port.fleet"));
            void Goes()
            {
                for (int i = 0; i < 3; i++)
                {
                    stage.Works.Follow();
                    stage.Settle();
                }
            }
            Goes();
            foreach (string section in new[] { "port.trade/ship", "port.industry/bay", "port.operations/rigs" })
            {
                stage.Server.Asked.Clear();
                stage.Server.Change(section);
                Goes();
                Assert.AreEqual(1, Asks(), section);
            }
            stage.Server.Asked.Clear();
            stage.Stage.StandIn("neighborhood.ceres_freeport", TacSimCoopYard.OfficeEntry);
            Goes();
            Assert.GreaterOrEqual(Asks(), 1, "another room");
            stage.Server.Asked.Clear();
            stage.Hud.OpenWorks(TacSimWorksSection.Parts);
            stage.Settle();
            stage.Server.Change("port.fleet/hulls", "port.operations/rigs", "port.industry/bay");
            Goes();
            Assert.IsFalse(stage.Server.Asked.Any(ask => ask.StartsWith("port.fleet") || ask.StartsWith("port.operations") || ask.Contains("bay")), "another section asks for none of it");
        }, Dray(null));
    }
}
