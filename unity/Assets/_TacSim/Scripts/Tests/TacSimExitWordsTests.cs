using System.Collections.Generic;
using System.IO;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The ways out of a room: how the log names them, and where a press on one leads.</summary>
    [TestFixture]
    internal sealed class TacSimExitWordsTests
    {
        /// <summary>As a pack writes it. The server sends the first part as the name, and the others beside it.</summary>
        private static MushExitRef Exit(string written)
        {
            var parts = written.Split(';').Select(part => part.Trim()).ToList();
            return new MushExitRef { Name = parts[0], Aliases = parts.Skip(1).ToList() };
        }

        [TestCase("Registry <N>;n;north;registry;desk", "Registry", "north")]
        [TestCase("Dockmaster <D>;d;dockmaster;down;stair", "Dockmaster", "stair down")]
        [TestCase("Registry <D>;d;registry;down;ladder", "Registry", "ladder down")]
        [TestCase("Production Office <U>;u;office;up;stairs", "Production Office", "stair up")]
        [TestCase("Engineering <E>;e;engineering;eng;down;d", "Engineering", "down")]
        [TestCase("Passage <O>;o;passage;out;forward", "Passage", "forward")]
        [TestCase("Inner Hatch <IN>;in;inner;passage", "Inner Hatch", "")]
        [TestCase("Exchange Stair <ES>;es;exchange;up;u", "Exchange Stair", "up")]
        [TestCase("Maintenance <MS>;ms;maintenance;hatch", "Maintenance", "hatch")]
        [TestCase("West <W>;w;west", "West", "")]
        [TestCase("Green <G>;g", "Green", "")]
        [TestCase("Concourse;w", "Concourse", "west")]
        [TestCase("Companionway;d", "Companionway", "down")]
        [TestCase("Welcome Hall;o", "Welcome Hall", "")]
        [TestCase("Bay 3", "Bay 3", "")]
        [TestCase("<X>;x", "<X>", "")]
        [TestCase("", "", "")]
        public void AnExitHasItsNameAndItsWay(string written, string name, string way) => Assert.AreEqual((name, way), TacSimExitWords.Of(Exit(written)));

        [Test]
        public void NothingIsNoExit() => Assert.AreEqual((string.Empty, string.Empty), TacSimExitWords.Of(null));

        /// <summary>All exits that the packs of the repository write.</summary>
        private static IEnumerable<string> Written()
        {
            string folder = Path.Combine(RecordedPortServer.Root("crates/tacsim/content/atlas/neighborhood.ceres_freeport.json"), "crates/tacsim/content/atlas");
            foreach (string file in Directory.GetFiles(folder, "neighborhood.*.json"))
                foreach (var entry in JsonNode.Parse(File.ReadAllText(file))["entries"].AsObject())
                    if (entry.Key.StartsWith("exit.", System.StringComparison.Ordinal) && entry.Value["def"]["names"].AsArray() is { } names)
                        foreach (var name in names) yield return name.AsString();
        }

        [Test]
        public void NoExitOfAPackShowsItsLetters()
        {
            var all = Written().ToList();
            Assert.Greater(all.Count, 50);
            foreach (string written in all)
            {
                var (name, way) = TacSimExitWords.Of(Exit(written));
                StringAssert.DoesNotContain("<", name);
                Assert.Greater(name.Length, 0, written);
                StringAssert.IsMatch("^((stair|ladder|lift|hatch) ?)?(north|south|east|west|northeast|northwest|southeast|southwest|forward|aft|up|down|in|out)?$", way, written);
            }
        }

        // ---- A press ------------------------------------------------------------------------------------------

        private static void With(string id, System.Action<ScreenStage, List<string>> check)
        {
            using var stage = new ScreenStage(ScreenPictures.All.First(one => one.Id == id));
            stage.Pass(ScreenStage.SettleMs);
            var sent = new List<string>();
            stage.Game.OnCommandDispatched += sent.Add;
            check(stage, sent);
        }

        [Test]
        public void ThePlayerWalksThroughAnExitThatThePlanHas() => With("main-log", (stage, sent) =>
        {
            var pack = stage.Game.StationWorld.Pack;
            string here = stage.Game.StationWorld.ActiveRoomEntryId;
            var way = pack.Exits.First(one => one.FromRoom == here && !one.Hidden && !one.Locked);
            stage.Hud.ExitPressed(new MushExitRef { Name = way.ForwardLabel });
            CollectionAssert.IsEmpty(sent, "the figure walks, and the exit goes out at the door");
            Assert.AreEqual(way.ToRoom, stage.Game.Wayfinder.TargetId);
        });

        [Test]
        public void AnExitWithAnotherNameIsFoundByWhatOneTypesForIt() => With("main-log", (stage, sent) =>
        {
            var pack = stage.Game.StationWorld.Pack;
            string here = stage.Game.StationWorld.ActiveRoomEntryId;
            var way = pack.Exits.First(one => one.FromRoom == here && !one.Hidden && !one.Locked);
            stage.Hud.ExitPressed(new MushExitRef { Name = "The old gate", Aliases = { "gate", way.ForwardCommand.ToUpperInvariant() } });
            CollectionAssert.IsEmpty(sent);
            Assert.AreEqual(way.ToRoom, stage.Game.Wayfinder.TargetId);
        });

        [Test]
        public void AnExitThatNoPlanHasGoesToTheServerByItsShortName() => With("main-log", (stage, sent) =>
        {
            stage.Hud.ExitPressed(new MushExitRef { Name = "A Hole in the Wall <HW>", Aliases = { "hw", "hole" } });
            stage.Hud.ExitPressed(new MushExitRef { Name = "Side Door" });
            CollectionAssert.AreEqual(new[] { "goto hw", "goto Side Door" }, sent);
        });
    }
}
