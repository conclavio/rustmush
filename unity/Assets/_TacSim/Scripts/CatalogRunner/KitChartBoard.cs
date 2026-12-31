#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// The parts that the ports, the sites and the belts of the solar chart share: the frame of a card with all that it can hold, the table over
    /// it with a row that is picked, the bar of a landing site, and the list of a dot. All of it is a sample, in the size of the smallest window.
    /// </summary>
    internal static class KitChartBoard
    {
        internal const string Title = "Cards of the solar chart";
        private const float Left = 32f, Wide = 482f, Step = 527f, Top = 96f, Room = 657f;
        private static readonly Action Nowhere = () => { };

        private static TacSimAct Act(string id, string label, string price = null, string names = null, TacSimKitKind kind = TacSimKitKind.Normal) => new TacSimAct
        {
            Id = id, Label = label, Price = price, Names = names, Kind = kind, Command = names == null ? null : "example", Local = names == null ? Nowhere : null,
        };

        internal static void Cards(ScreenStage stage)
        {
            var board = KitBoard.Screen(stage, Title);
            var font = TacSimFonts.Base;
            var desk = new TacSimKitDesk(_ => { }, () => null);
            RectTransform Column(int at)
            {
                var box = TacSimBarParts.Box(board, $"KitCardColumn_{at}");
                TacSimPanelColumn.Stand(box, Left + at * Step, Top, Wide, 780f);
                return box;
            }

            // A table with a picked row, and the card of that port under it: both in the room that they have at the smallest screen.
            var one = Column(0);
            var list = new TacSimKitList(TacSimBarParts.Box(one, "KitPlaces"), font, desk, Nowhere, new[]
            {
                new TacSimKitColumn { Head = "Ports, by flight time", Least = 156f, Grows = true }, new TacSimKitColumn { Head = "Load now", Least = 116f, IsRight = true }, new TacSimKitColumn { Head = "Full hold", Least = 116f, IsRight = true },
                new TacSimKitColumn { Head = "Trade there", Least = 94f }, new TacSimKitColumn(),
            }, TacSimKitTable.Low);
            TacSimKitCell Load(string time, string fuel) => new TacSimKitCell { Words = time, IsFigure = true, Second = fuel, SecondIsFigure = true };
            TacSimKitTableRow Row(string key, string name, string what, TacSimKitCell now, TacSimKitCell full, TacSimKitCell trade) => new TacSimKitTableRow
            {
                Key = key, Open = Nowhere, Cells = new[] { new TacSimKitCell { Words = name, IsStrong = true, Second = what }, now, full, trade },
            };
            TacSimKitCell Gains(int goods) => new TacSimKitCell { Parts = new[] { (TacSimChartWords.Gains(goods), Nowhere) } };
            var picked = Row("stickney", "Stickney Yards", "Shipyard on Phobos, Mars", Load("4 h 08 min", "50 t"), Load("5 h 21 min", "56 t"), Gains(2));
            picked.IsPicked = true;
            var quest = Row("ahuna", "Ahuna Flank", null, Load("3 min · 1 t", null), Load("4 min · 1 t", null), new TacSimKitCell { Words = "no market", Ink = TacSimKitInk.Quiet });
            quest.IsOfQuest = true;
            var rows = new[]
            {
                Row("luna", "Aitken Highport", "Orbital port over the Moon", Load("3 h 35 min", "44 t"), Load("4 h 35 min", "49 t"), new TacSimKitCell { First = "about", Words = "4,340 cr", IsFigure = true }), picked,
                new TacSimKitTableRow
                {
                    Key = "isidis", Open = Nowhere,
                    Cells = new[] { new TacSimKitCell { Words = "Isidis Concession", IsStrong = true }, new TacSimKitCell { Words = "No route from here", Ink = TacSimKitInk.Quiet, Span = 2 }, null, new TacSimKitCell { Words = "–", Ink = TacSimKitInk.Quiet } },
                },
                new TacSimKitTableRow { Key = "group:ceres", Group = "Landing sites on Ceres", Aside = "by name · the way out alone" }, quest,
            };
            var (high, under) = TacSimChartCard.Share(Room, 700f);
            list.Place(0f, 0f, Wide, high);
            list.Draw(new PortSectionView(PortSectionState.Data, JsonNode.Parse("[]"), JsonNode.Parse("{}")), rows, string.Empty);

            var port = new TacSimChartCard(one, "KitPortCard", font, desk);
            void DrawPort()
            {
                port.Begin("stickney");
                port.Head("Shipyard on Phobos, Mars", TacSimKitInk.Plain, "Stickney Yards", "3.70 AU · signal 1 min 17 s one way (30 min 46 s of game time)", false);
                port.Figure("Fuel", "5 of 50 t · 45 t short", isShort: true);
                port.Figure("Provisions", "60 of 5 crew-days", right: ("Hold", "67/100 t"));
                port.Figure("Your cargo there", "about 21,400 cr", aside: "+5,300 cr", asideInk: TacSimKitInk.Gain);
                port.Label("Launch window, with a full hold");
                port.Rows(("Now", "5 h 21 min · 56 t", null), ("Fastest", "3 h 16 min · 36 t", TacSimChartWords.OnDay(270)), ("Slowest", "today", null));
                port.Words("The text of the place stands here, and scrolls with all that is in the middle of the card.");
                port.Foot(new[] { ("A sample of a reason: the server says it, and it stands whole over the buttons.", TacSimKitLine.Tone.Refused) }, _ => "5 h 21 min (5.4 game days), there about 14:05 (21:05 UTC) today.",
                    new[] { Act("kit:departure", "Open the departure"), Act("kit:depart", "Queue depart", names: "leaves for Stickney Yards at once") }, new[] { Act("kit:supplies", "Top up", "1,800 cr") });
                port.End(0f, high + TacSimChartCard.Gap, Wide, under);
            }
            desk.OnChanged += DrawPort;
            DrawPort();

            // A far landing site: the bar, a second row of buttons, and two reasons.
            var two = Column(1);
            var site = new TacSimChartCard(two, "KitSiteCard", font, desk);
            site.Begin("rheasilvia");
            site.Head("Mining ground, Vesta", TacSimKitInk.Plain, "Rheasilvia Commons", "4.72 AU · signal 1 min 38 s one way (39 min 15 s of game time)", false);
            site.Figure("Fuel", "80 of 108 t · 28 t short", isShort: true, atRight: true);
            site.Bar(66, 40, 108, 80, isShort: true);
            site.Figure("Provisions", "120 of 14 crew-days", right: ("Hold", "0/86 t"));
            site.Small("7 of them held back for the way home");
            site.Label("Launch window, with a full hold");
            site.Rows(("Now", "6 h 08 min · 75 t", null), ("Fastest", "5 h 11 min · 64 t", TacSimChartWords.OnDay(365)), ("Slowest", "today", null));
            site.Label("Ground");
            site.Words("metals fair, volatiles rich, carbon feedstock lean, strategic elements barren");
            site.Foot(new[]
                {
                    ("A sample of the first reason, which is long enough to go on a second line of the card.", TacSimKitLine.Tone.Refused), ("A sample of the second one.", TacSimKitLine.Tone.Reason),
                }, null, new[] { Act("kit:far", "Open the departure"), TacSimAct.Off("Recover rig first", null) }, new[] { Act("kit:ashore", "Step ashore to restock"), Act("kit:ground", "Ground chart") });
            site.End(0f, 0f, Wide, 520f);

            var near = new TacSimChartCard(two, "KitQuestCard", font, desk);
            near.Begin("ahuna");
            near.Head("Mining ground, ice volcano · the quest's place", TacSimKitInk.Plain, "Ahuna Flank", null, true);
            near.Figure("Fuel", "5 of 2 t", atRight: true);
            near.Bar(1, 1, 2, 5, isShort: false);
            near.Quest("The quest goes on here.");
            near.Foot(null, null, new[] { Act("kit:way", "Open the departure", kind: TacSimKitKind.Way) }, null, "A pad has no market.", ("Open the plan", Nowhere));
            near.End(0f, 532f, Wide, 236f);

            // A body with its places, one without a port, and the list of a dot.
            var three = Column(2);
            var body = new TacSimChartCard(three, "KitBodyCard", font, desk);
            body.Begin("mars");
            body.Head("A body with 3 places", TacSimKitInk.Quiet, "Mars", "3.70 AU · signal 1 min 17 s one way (30 min 46 s of game time)", false);
            body.Links(("Isidis Concession", "port · no route", Nowhere), ("Stickney Yards", "port", Nowhere), ("Voltaire Anchorage", "port · no route", Nowhere));
            body.Small(TacSimChartWords.Orbit(687), underFigure: false);
            body.Line("No route from here.", TacSimKitLine.Tone.Reason);
            body.End(0f, 0f, Wide, 230f);
            var menu = new TacSimKitMenu(three, "KitDot", font, _ => { }, countsAside: true);
            menu.Open(new Vector2(0f, 250f), new Rect(0f, 0f, Wide, 780f), "3 bodies share this dot",
                new[] { new TacSimKitChoice("ceres", "Ceres", "you are here"), new TacSimKitChoice("kirkwood", "Kirkwood", "no port"), new TacSimKitChoice("pallas", "Pallas", "no port") }.ToList(), "ceres");
        }
    }
}
#endif
