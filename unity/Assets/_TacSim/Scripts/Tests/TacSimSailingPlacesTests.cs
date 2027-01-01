using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Space;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>The rows of every list of places: their order, their figures, and that nobody is told a figure that is not for this ship and this berth.</summary>
    [TestFixture]
    internal sealed class TacSimSailingPlacesTests
    {
        private static void With(Action<TradeCallStage> check)
        {
            using var stage = new TradeCallStage();
            stage.Feed();
            check(stage);
        }

        private static List<(string Venue, string Name)> All => TacSimReference.PortIds.Where(id => id != "ceres").Select(id => (id, TacSimReference.PortName(id))).ToList();

        /// <summary>The chart with flights of so many seconds and tonnes: at the load aboard, and with a full hold. Null where nobody can plan one.</summary>
        private static TacSimSolarChartFrame Chart(string from, bool isAboard, params (string To, (int Seconds, int Tonnes)? Loaded, (int Seconds, int Tonnes)? Full)[] flights)
        {
            string Of((int Seconds, int Tonnes)? flight) => flight is { } it ? $@"{{""total_s"":{it.Seconds},""burn_t"":{it.Tonnes},""crew_days"":1}}" : "null";
            return TacSimSolarChartFrame.FromJson(JsonNode.Parse($@"{{""vantage"":{{""port"":""{from}"",""body"":""ceres"",""load"":""{(isAboard ? "aboard" : "full")}""}},
                ""routes"":[{string.Join(",", flights.Select(flight => $@"{{""to"":""{TacSimReference.PortName(flight.To)}"",""venue"":""{flight.To}"",""body"":""{TacSimReference.BodyOfPort(flight.To)}"",""loaded"":{Of(flight.Loaded)},""full"":{Of(flight.Full)}}}"))}]}}"));
        }

        private static string[] Read(TradeCallStage stage, bool withFigures = true) => TacSimSailingPlaces.Of(stage.Hud, All, withFigures).SelectMany(group => group.Rows
            .Select(row => $"{(row.IsOfQuest ? "◆ " : string.Empty)}{string.Join(" | ", new[] { row.Words, row.Aside, row.Figure ?? row.Word }.Where(word => word != null))}").Prepend($"{group.Head} · {group.Aside}".TrimEnd(' ', '·'))).ToArray();

        private const int Hour = 86_400;

        [Test]
        public void PortsGoByFlightTimeThenName_AndWhatNobodyCanPlanComesLast() => With(stage =>
        {
            stage.Hud.SolarMap.ApplyChartFrame(Chart("ceres", true, ("stickney", (5 * Hour, 56), (6 * Hour, 60)), ("luna", (4 * Hour, 49), (3 * Hour, 50)), ("titan", null, (2 * Hour, 9)), ("isidis", (5 * Hour, 50), null), ("rheasilvia", (6 * Hour, 75), null), ("ahuna", (Hour / 15, 1), null)));
            var rows = Read(stage);
            Assert.AreEqual("Ports, by flight time · with the load aboard", rows[0]);
            CollectionAssert.AreEqual(new[] { "Aitken Highport | 4 h 00 min · 49 t", "Isidis Concession | 5 h 00 min · 50 t", "Stickney Yards | 5 h 00 min · 56 t" }, rows.Skip(1).Take(3));
            CollectionAssert.Contains(rows, $"{TacSimReference.PortName("titan")} | not plannable");
            int ceres = Array.IndexOf(rows, "Landing sites on Ceres · by name"), vesta = Array.IndexOf(rows, "Landing sites on Vesta · by name");
            Assert.Less(3, ceres);
            Assert.Less(ceres, vesta, "the body where the ship lies comes first");
            CollectionAssert.Contains(rows, $"{TacSimReference.PortName("ahuna")} | 4 min · 1 t");
            Assert.AreEqual(All.Count, rows.Count(row => !row.Contains("Ports, by") && !row.Contains("Landing sites on")), "each place once");
        });

        [Test]
        public void WithoutTheOwnLoadTheFiguresAreOfAFullHold() => With(stage =>
        {
            stage.Hud.SolarMap.ApplyChartFrame(Chart("ceres", false, ("stickney", null, (6 * Hour, 60)), ("luna", null, (3 * Hour, 50))));
            CollectionAssert.AreEqual(new[] { "Ports, by flight time · with a full hold", "Aitken Highport | 3 h 00 min · 50 t", "Stickney Yards | 6 h 00 min · 60 t" }, Read(stage).Take(3));
        });

        [Test]
        public void AChartOfAnotherPort_AndADepartureFromElsewhere_HaveNoFigures() => With(stage =>
        {
            var frames = new[] { null, Chart("stickney", true, ("luna", (4 * Hour, 49), null)), Chart("ceres", true, ("luna", (4 * Hour, 49), null)) };
            for (int i = 0; i < frames.Length; i++)
            {
                if (frames[i] != null) stage.Hud.SolarMap.ApplyChartFrame(frames[i]);
                var rows = Read(stage, withFigures: i < 2);
                Assert.AreEqual("Ports, by name", rows[0]);
                Assert.IsFalse(rows.Any(row => row.Contains(" t") && row.Contains(" min") || row.Contains("plannable")), string.Join("\n", rows));
                var ports = TacSimSailingPlaces.Of(stage.Hud, All, false)[0].Rows.Select(row => row.Words).ToList();
                CollectionAssert.AreEqual(ports.OrderBy(name => name, StringComparer.OrdinalIgnoreCase), ports);
            }
        });

        [Test]
        public void AKindIsTheWordOfTheServer_AndThePlaceOfTheQuestIsMarked() => With(stage =>
        {
            PassageFeed.Tell(JsonNode.Parse(@"{""stickney"":{""kind"":""Shipyard on Phobos, Mars"",""about"":""A yard."",""why"":""It sells.""}}"));
            stage.Trade.Passages.Refresh();
            stage.Quests(TradeCallStage.Quest(TradeCallStage.Step("trade", "metals", 60, @"""origin"":""ceres"",""destination"":""stickney""", @"{""have"":0,""need"":60,""stage"":""sell""}").Replace(@"""instructions"":""""", @"""instructions"":""+ship/plan stickney""")));
            CollectionAssert.Contains(Read(stage), "◆ Stickney Yards | Shipyard on Phobos, Mars");
            Assert.IsEmpty(TacSimSailingPlaces.Of(stage.Hud, null, true));
        });

        /// <summary>The recorded chart of Ceres, with the ship of the recording.</summary>
        [Test]
        public void TheRecordedChartHasAFigureForEachPortWithAFlight() => With(stage =>
        {
            var chart = TacSimChartDataTests.Recorded();
            stage.Hud.SolarMap.ApplyChartFrame(chart);
            Assert.AreEqual("ceres", TacSimTradeAndShipState.VenueNamed(chart.Vantage.Port, out _));
            var ports = TacSimSailingPlaces.Of(stage.Hud, All, true)[0].Rows;
            foreach (var row in ports)
            {
                var route = chart.FindPlace(row.Id).Route;
                var flight = chart.Vantage.IsAboard ? route?.Loaded : route?.Full;
                Assert.AreEqual(flight == null ? "not plannable" : TacSimChartRows.Figures(flight.TotalSeconds, flight.BurnTonnes), row.Figure ?? row.Word, row.Words);
            }
            Assert.IsNotNull(ports[0].Figure);
        });
    }
}
