using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>Every new order of the client waits under "To file", whichever button it comes from (ruled on 2026-12-31). What the player types goes out.</summary>
    [TestFixture]
    internal sealed class TacSimNewOrderGuardTests
    {
        private const string Fuel = "+ship/order buy propellant fill", Leave = "+ship/order depart stickney";

        private static ScreenStage Started()
        {
            var stage = new ScreenStage(new ScreenPicture());
            stage.Pass(ScreenStage.SettleMs);
            stage.Server.Commands.Clear();
            return stage;
        }

        private static string[] Orders(ScreenStage stage) => stage.Hud.PlanDraft.Orders.Select(order => order.Text).ToArray();

        [Test]
        public void TheLineOfAQuestOrAButton_GoesUnderToFile_AndNotToTheServer()
        {
            using var stage = Started();
            stage.Hud.SolarMap.SetOpen(true);
            stage.Hud.SolarMap.Desk.Press(new TacSimAct { Id = "quest:next", Label = "Refuel", Command = Fuel });
            stage.Hud.SendCommand("+ship/order await tv all until=2h");
            stage.Game.ExecutePlayerCommand(Leave);
            stage.Pass(10);
            CollectionAssert.IsEmpty(stage.Server.Commands);
            CollectionAssert.AreEqual(new[] { "buy propellant fill", "await tv all until=2h", "depart stickney" }, Orders(stage));
            Assert.AreEqual((true, TacSimSailingPage.Plan, "stickney"), (stage.Hud.Terminal.IsSeen, stage.Hud.Sailing.Page, stage.Hud.Trade.PickedTrip));
            // What is about the plan, and no new order, goes out as before.
            stage.Game.ExecutePlayerCommand("+ship/orders");
            stage.Pass(10);
            CollectionAssert.AreEqual(new[] { "+ship/orders" }, stage.Server.Commands);
        }

        [Test]
        public void WhatThePlayerTypes_AndAMacro_GoOutAsTheyAre()
        {
            using var stage = Started();
            stage.Hud.SendTyped(Fuel);
            stage.Hud.CommandPalette.SetOpen(true);
            stage.Hud.CommandPalette.SetQuery("+ship/order stop");
            Assert.AreEqual("Send as typed: +ship/order stop", stage.Hud.CommandPalette.SelectedEntryTitle);
            Assert.IsTrue(stage.Hud.CommandPalette.ExecuteSelected());
            Assert.IsTrue(stage.Game.DispatchQuickMacroForTests("Sell it", "+ship/order sell metals all"));
            stage.Pass(10);
            CollectionAssert.AreEqual(new[] { Fuel, "+ship/order stop", "+ship/order sell metals all" }, stage.Server.Commands);
            CollectionAssert.IsEmpty(Orders(stage));
            Assert.IsFalse(stage.Hud.SendsTypedLine);
            stage.Game.ExecutePlayerCommand(Fuel);
            CollectionAssert.AreEqual(new[] { "buy propellant fill" }, Orders(stage), "the next button is no macro");
        }

        /// <summary>A literal line that makes an order stands only where its owner gives it to <see cref="TacSimHudController.AddToPlan(string, System.Collections.Generic.IReadOnlyList{string}, string)"/>.</summary>
        [Test]
        public void NoOtherFileWritesSuchALine()
        {
            string runtime = Path.GetDirectoryName(Path.GetDirectoryName(TacSimDeadControlTests.RepoPath("unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimHudController.cs")));
            var makes = new[] { "TacSimEconomyParsers.cs", "TacSimPassage.cs", "TacSimChartActs.cs", "TacSimGroundChartModal.cs", "TacSimDepartureActs.cs", "TacSimPlanActs.cs", "TacSimWayBack.cs" };
            // These only read a line: where the quest sails, and whether a wreck shuts it.
            var reads = new[] { "TacSimQuestJournal.cs", "TacSimCharacterSheet.cs", "TacSimCommandPalette.cs" };
            var others = Directory.GetFiles(runtime, "*.cs", SearchOption.AllDirectories).Where(file => !makes.Concat(reads).Contains(Path.GetFileName(file)))
                .SelectMany(file => File.ReadAllLines(file).Where(line => !line.TrimStart().StartsWith("//") && Regex.IsMatch(line, @"""\+ship/order (buy|sell|depart|await|stop)")).Select(line => $"{Path.GetFileName(file)}: {line.Trim()}"));
            CollectionAssert.IsEmpty(others);
        }
    }
}
