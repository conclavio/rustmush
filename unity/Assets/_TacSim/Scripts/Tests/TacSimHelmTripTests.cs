using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The trip of the panel at the helm: the one that somebody picked, or the next departure of the filed plan, and never that of a quest.</summary>
    [TestFixture]
    internal sealed class TacSimHelmTripTests
    {
        [Test]
        public void WithoutAPick_ThereIsNone()
        {
            using var rig = new DepartureRig();
            Assert.IsNull(rig.Hud.HelmTrip);
            // What a quest puts on the sailing desk is no pick, and neither is the only place of a berth.
            rig.Trade.PickForQuest("stickney");
            Assert.AreEqual("stickney", rig.Trade.SelectedDestinationPort);
            Assert.IsNull(rig.Hud.HelmTrip);
        }

        [Test]
        public void ThePickOfThePlayer_WithItsFigures()
        {
            using var rig = new DepartureRig();
            rig.Hud.PickTripTo("stickney");
            var trip = rig.Hud.HelmTrip;
            Assert.AreEqual(("stickney", "Stickney Yards", TacSimHelmTrip.From.Picked), (trip.Venue, trip.Name, trip.Source));
            var same = rig.Trade.Passages.To("stickney");
            Assert.AreEqual((same.BurnT, same.IcSecs, same.Reason), (trip.Passage.BurnT, trip.Passage.IcSecs, trip.Passage.Reason));
            Assert.IsNotNull(trip.Passage.BurnT);
        }

        [Test]
        public void ThePickGoesBeforeTheFiledPlan()
        {
            using var rig = new DepartureRig();
            rig.Hud.ReadHulls(HullsFeed.With(HullsFeed.Plan("running", 0, HullsFeed.Step(3, "buy", HullsFeed.Buy("provisions", 5)), HullsFeed.Step(4, "depart for Stickney Yards", HullsFeed.Depart("stickney")))));
            var trip = rig.Hud.HelmTrip;
            Assert.AreEqual(("stickney", TacSimHelmTrip.From.Plan), (trip.Venue, trip.Source));
            rig.Hud.PickTripTo("stickney");
            Assert.AreEqual(TacSimHelmTrip.From.Picked, rig.Hud.HelmTrip.Source);
        }

        /// <summary>A passenger gets the server's line, and not that no destination is picked.</summary>
        [Test]
        public void WhereNobodyLetsThePlayerFly_TheServerSaysWhy()
        {
            using var rig = new DepartureRig();
            const string why = "Your +ship commands go to the Long Haul.";
            (rig.Frame["destinations"], rig.Frame["refused_text"]) = (JsonNode.NewArray(), JsonNode.FromString(why));
            rig.Frame["passage"] = JsonNode.Null;
            rig.Hud.PickTripTo("stickney");
            Assert.AreEqual(why, rig.Trade.Passages.WhyNoPlaces);
            Assert.AreEqual(why, rig.Hud.HelmTrip.Passage.Reason);
        }

        [Test]
        public void APlaceWithoutAPassageFromHere_IsNotAskedFor()
        {
            using var rig = new DepartureRig();
            Assert.IsNull(rig.Trade.Passages.WhyNoPlaces);
            var asked = new System.Collections.Generic.List<string>();
            var answers = TacSimPassages.AnswersForTests;
            TacSimPassages.AnswersForTests = (trade, query) =>
            {
                asked.Add(query.Str("to") ?? string.Empty);
                return answers(trade, query);
            };
            rig.Hud.PickTripTo("nowhere");
            Assert.AreEqual((TacSimChartActs.NoPassage, PortSectionState.Data), (rig.Hud.HelmTrip.Passage.Reason, rig.Hud.HelmTrip.Passage.State));
            CollectionAssert.DoesNotContain(asked, "nowhere");
        }

        [Test]
        public void OfferedCommands_AreThoseOfTheGameAlone()
        {
            var line = JsonNode.Parse(@"[{""text"":""The tank is short for it. ""},{""text"":""+helm/decouple go"",""tag"":""offer""},{""text"":"" +ship/order clear"",""tag"":""player_text""},{""text"":"" flies on dry."",""tag"":""system""}]");
            CollectionAssert.AreEqual(new[] { "+helm/decouple go" }, MushProtocol.OfferedCommands(line));
            CollectionAssert.IsEmpty(MushProtocol.OfferedCommands(JsonNode.Null));
            CollectionAssert.IsEmpty(MushProtocol.OfferedCommands(null));
        }
    }
}
