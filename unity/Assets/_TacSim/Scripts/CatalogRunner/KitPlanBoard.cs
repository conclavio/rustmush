#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The parts of the kit that the tab Sailing plan brought, in all their states on two boards: orders with their pills and their limits, a form,
    /// a list with a search, the cards beside a page, arrivals with radios, and bars. All of it is a sample.
    /// </summary>
    internal static class KitPlanBoard
    {
        internal const string Title = "Orders, forms and long lists", CardsTitle = "Cards of a page, radios and bars";
        private static readonly Action Nowhere = () => { };

        private static PortSectionView Data => new PortSectionView(PortSectionState.Data, JsonNode.Parse("[]"), JsonNode.Parse("{}"));
        private static Font Letters => TacSimFonts.Base;

        private static void Caption(Transform on, string words, float x, float y)
        {
            var text = TacSimBarParts.Word(on, Letters, words, 11, FontStyle.Bold, TextAnchor.UpperLeft, TacSimPalette.TextOff);
            TacSimFonts.Wear(text, TacSimFace.Label);
            TacSimKitWords.Stand(text.rectTransform, x, y, 600f, 14f);
        }

        private static TacSimAct Act(string id, string label, string names = null, string price = null, TacSimKitKind kind = TacSimKitKind.Normal) => new TacSimAct
        {
            Id = id, Label = label, Price = price, Names = names, Kind = kind, Command = names == null ? null : "example", Local = names == null ? Nowhere : null,
        };

        private static TacSimAct Off(TacSimAct act, string why = null)
        {
            (act.Command, act.Local, act.Reason) = (null, null, why);
            return act;
        }

        // ---- The orders, the form and the lists -----------------------------------------------------------------

        private const float Order = 712f, Number = 37f;

        private static TacSimKitColumn[] OrderColumns(float pill) => new[]
        {
            new TacSimKitColumn { Least = Number, IsRight = true, Air = 5f }, new TacSimKitColumn { Grows = true, Air = 5f }, new TacSimKitColumn { Least = pill + 10f, Air = 5f }, new TacSimKitColumn { Air = 5f },
        };

        private static TacSimAct Arrow(string id, bool up, bool isOn = true, string names = null)
        {
            var act = Act(id, up ? "Up" : "Down", names);
            act.Shape = up ? TacSimPanelShape.ChevronUp : TacSimPanelShape.ChevronDown;
            return isOn ? act : Off(act);
        }

        private static TacSimKitTableRow OrderRow(string key, int set, string number, string says, string where, string forecast, string pill, TacSimKitTone tone, params TacSimAct[] acts) => new TacSimKitTableRow
        {
            Key = key, Set = set, FromTop = true, LineFrom = 1, IsNew = set > 0, Acts = acts,
            Cells = new[]
            {
                new TacSimKitCell { Words = number, IsFigure = true, Ink = TacSimKitInk.Quiet }, new TacSimKitCell { Words = says, IsStrong = true, Second = where, Third = forecast }, new TacSimKitCell { Tag = (pill, tone) },
            },
        };

        private static TacSimKitTableRow Filed(string id, string says, string where, string pill, TacSimKitTone tone, string forecast = null, bool isFirst = false)
        {
            return OrderRow(id, 0, id, says, where, forecast, pill, tone, Arrow($"{id}:up", true, !isFirst, id == "4" ? "puts \"await every rig\" first, and the plan runs again" : null), Arrow($"{id}:down", false),
                Act($"{id}:skip", "Skip", "passes over the step for good, and the one after it runs"), Act($"{id}:strike", "Strike", $"strikes \"{says}\"", kind: TacSimKitKind.Destructive));
        }

        private static TacSimKitTableRow New(string id, string says, string where, string pill, TacSimKitTone tone, TacSimKitFieldWords? limit, string under = null, bool isRefused = false)
        {
            var row = OrderRow($"new{id}", limit == null ? 1 : 2, id, says, where, null, pill, tone, Arrow($"new{id}:up", true, id != "8"), Arrow($"new{id}:down", false, id != "10"), Act($"new{id}:remove", "Remove"));
            (row.Part, row.Under, row.IsRefused) = (limit, under, isRefused);
            return row;
        }

        internal static void Orders(ScreenStage stage)
        {
            var board = KitBoard.Screen(stage, Title);
            var desk = new TacSimKitDesk(_ => { }, () => null);
            Caption(board, "ORDERS: PILLS, ARROWS, LIMITS, SENTENCES UNDER A ROW", 32f, 74f);
            var list = new TacSimKitList(TacSimBarParts.Box(board, "KitOrders"), Letters, desk, Nowhere, OrderColumns(112f), TacSimKitTable.Low);
            list.Table.MoreColumns = new IReadOnlyList<TacSimKitColumn>[] { OrderColumns(93f), OrderColumns(93f) };
            list.Table.MakePart = into => new TacSimKitFieldPart(into, "KitLimit", Letters, 126f, TacSimKitField.LowHeight, (_, _) => { });
            list.Place(32f, 94f, Order, 780f);
            TacSimKitFieldWords Limit(string id, string before, string words, bool isWrong = false) => new TacSimKitFieldWords { Id = id, Before = before, Unit = "cr", Words = words, IsWrong = isWrong };
            var counter = Filed("1", "sell instrument boards, crated, all", "at Stickney Yards · is being carried out", "at the counter", TacSimKitTone.Live, "As things stand, it would be passed over: no house here buys instrument boards, crated.");
            foreach (var act in counter.Acts) Off(act);
            (counter.Under, counter.IsRefused) = ("Order 1 is being carried out at the counter; it cannot be changed now.", false);
            var held = Filed("2", "buy reaction mass, fill", "at Ceres Freeport · held", "held", TacSimKitTone.Bad);
            var next = Filed("3", "buy voyage provisions, fill", "at Ceres Freeport · waits for order 2", "next", TacSimKitTone.Live, "As things stand, it buys 12 crew-days for about 120 cr.");
            var long_ = Filed("5", "depart for Ceres Freeport daily at 19:30 UTC, until 1 h 0 min after, via Kirkwood Depot, throttle 800‰", "at Stickney Yards · waits for order 4, and for its hour of departure", "pending", TacSimKitTone.Plain);
            var toFile = new TacSimKitTableRow { Key = "group:new", Group = "To file", Aside = "3 orders", Acts = new[] { Act("plan:fills", "Fuel and provisions for the departure"), Off(Act("plan:back", "Under way")) } };
            list.Draw(Data, new[]
            {
                counter, held, next, Filed("4", "await every rig, at most 288 IC h", "at Stickney Yards · waits for order 3", "pending", TacSimKitTone.Plain), long_, toFile,
                new TacSimKitTableRow
                {
                    Key = "says", Says = "New orders go behind the filed ones, all or none. A plan runs from its first order as soon as it is filed. Orders before the next departure run at this port, those after it at the next one. A ship leaves by itself only with its captain aboard, awake or not.",
                },
                New("8", "buy structural alloy stock, 2 t, not over 500.5cr/t", "at Stickney Yards · waits for order 5", "refused", TacSimKitTone.Bad, Limit("8", "not over", "500.5", isWrong: true), "A price limit is a whole number of credits, or nothing.", isRefused: true),
                New("9", "sell instrument boards, crated, all", "at Stickney Yards · waits for order 8", "checked", TacSimKitTone.Good, Limit("9", "not under", string.Empty)),
                New("10", "depart for Aitken Highport now", "at Stickney Yards · waits for order 9", "not checked", TacSimKitTone.Open, null),
            }, string.Empty);

            Form(board, 776f, 94f);
            Lists(board, 1138f);
        }

        private static TacSimKitChoice[] Choices(params string[] words) => words.Select(one => new TacSimKitChoice(one, one)).ToArray();

        private static TacSimKitSegments Segments(Transform on, string name, string picked, params string[] words)
        {
            var segments = new TacSimKitSegments(on, name, Letters, _ => { }, shares: true);
            segments.Show(Choices(words), picked);
            return segments;
        }

        private static void Form(Transform board, float x, float top)
        {
            const float Wide = 330f;
            Caption(board, "A FORM", x, 74f);
            Segments(board, "KitForm", "Buy", "Buy", "Sell", "Wait for rigs", "Depart").LayOut(x, top, Wide);
            float y = top + 48f;
            void Field(string label, string hint, Action<RectTransform> fill, bool isWrong = false)
            {
                var field = new TacSimKitFormField(board, $"KitField_{label}", Letters);
                y += field.LayOut(label, hint, x, y, Wide, isWrong: isWrong) + TacSimKitFormField.Between;
                fill(field.Root);
            }
            TacSimKitBox Box(Transform on, string name, TacSimKitBoxLook look, float at, float down, float width)
            {
                var box = new TacSimKitBox(on, name, Letters, Nowhere);
                box.Show(look);
                box.LayOut(at, down, width);
                return box;
            }
            void Typed(Transform on, TacSimKitFieldLook look, float at, float down, float width)
            {
                var field = new TacSimKitField(on, "KitTyped", Letters, () => null);
                look.IsInForm = true;
                field.LayOut(look, width);
                field.Root.anchoredPosition = new Vector2(at, -down);
            }
            Field("Good", null, on => Box(on, "KitGood", new TacSimKitBoxLook { Words = "structural alloy stock", Aside = "450 cr a tonne here" }, 0f, TacSimKitFormField.ControlTop, Wide));
            Field("Amount", "Fill: only for reaction mass and provisions.", on =>
            {
                Typed(on, new TacSimKitFieldLook { Height = 36f, Words = "55", Unit = "t" }, 0f, TacSimKitFormField.ControlTop, 120f);
                var fill = new TacSimKitButton(on, "KitFill", Letters, new TacSimKitDesk(_ => { }, () => null), TacSimKitButton.Wide, ownLine: false);
                fill.Show(Off(Act("fill", "Fill")), 48f);
                fill.Root.anchoredPosition = new Vector2(128f, -TacSimKitFormField.ControlTop);
            });
            Field("Not over", "Whole credits for each tonne, or empty for no limit.", on => Typed(on, new TacSimKitFieldLook { Height = 36f, Words = string.Empty, Hint = "no limit", Unit = "cr a tonne" }, 0f, TacSimKitFormField.ControlTop, Wide));
            Field("If only a part can be had", null, on => Segments(on, "KitShort", "Hold the plan", "Take the part", "Skip the order", "Hold the plan").LayOut(0f, TacSimKitFormField.ControlTop, Wide));
            Field("None is picked, and one is off", null, on =>
            {
                var which = new TacSimKitSegments(on, "KitWhich", Letters, _ => { }, shares: true);
                which.Show(new[] { new TacSimKitChoice("all", "Every rig"), new TacSimKitChoice("1", "Rig 1"), new TacSimKitChoice("2", "Rig 2", whyOff: "no second place in the bay") }, null);
                which.LayOut(0f, TacSimKitFormField.ControlTop, Wide);
            });
            Field("An hour that is wrong", "An hour reads like 07:10.", on =>
            {
                Typed(on, new TacSimKitFieldLook { Height = 36f, Words = "7.10", IsWrong = true }, 0f, TacSimKitFormField.ControlTop, 84f);
                Typed(on, new TacSimKitFieldLook { Height = 32f, Words = string.Empty, Hint = "07:10, your time" }, 92f, TacSimKitFormField.ControlTop + 2f, 150f);
            }, isWrong: true);
            Field("Boxes: empty, of the quest, off, without room", null, on =>
            {
                Box(on, "KitEmpty", new TacSimKitBoxLook { Hint = "Pick a place" }, 0f, TacSimKitFormField.ControlTop, 161f);
                Box(on, "KitQuest", new TacSimKitBoxLook { Words = "Ahuna Flank", Aside = "Mining ground, ice volcano", IsOfQuest = true }, 169f, TacSimKitFormField.ControlTop, 161f);
            });
            Box(board, "KitOff", new TacSimKitBoxLook { Words = "Ceres Freeport", WhyOff = "not read yet" }, x, y, Wide);
            y += 44f;
            Segments(board, "KitLow", "8 h", "Soonest", "6 h", "8 h", "10 h").LayOut(x, y, Wide, TacSimKitSegments.Low);
            y += 34f;
            var add = new TacSimKitButton(board, "KitAdd", Letters, new TacSimKitDesk(_ => { }, () => null), TacSimKitButton.Primary, ownLine: false) { Fills = true };
            add.Show(Act("plan:add", "Add to the plan"), Wide);
            add.Root.anchoredPosition = new Vector2(x, -y);
        }

        private static TacSimKitPick Port(string id, string name, string kind, string figure, string off = null) => new TacSimKitPick { Id = id, Words = name, Aside = kind, Figure = figure, WhyOff = off };

        /// <summary>The boxes and the lists beside each other, each list open where its box is.</summary>
        private static void Lists(RectTransform board, float x)
        {
            Caption(board, "A BOX THAT IS OPEN, AND ITS LIST", x, 74f);
            var box = new TacSimKitBox(board, "KitTo", Letters, Nowhere);
            box.Show(new TacSimKitBoxLook { Words = "Stickney Yards", Aside = "Shipyard on Phobos, Mars", IsOpen = true });
            box.LayOut(x, 94f, 440f);
            var all = new Rect(0f, 0f, 1600f, 900f);
            var places = new TacSimKitPicker(board, "KitPlaces", Letters, _ => { });
            var ahuna = Port("ahuna", "Ahuna Flank", null, "4 min · 1 t");
            ahuna.IsOfQuest = true;
            places.Open(new Vector2(x, 94f + TacSimKitBox.Height + TacSimKitBox.UnderBox), 440f, new Rect(0f, 134f, 1600f, 330f), new List<TacSimKitPickGroup>
            {
                new TacSimKitPickGroup
                {
                    Head = "Ports, by flight time", Aside = "with the load aboard",
                    Rows = { Port("luna", "Aitken Highport", "Orbital port over the Moon", "4 h 35 min · 49 t"), Port("stickney", "Stickney Yards", "Shipyard on Phobos, Mars", "5 h 21 min · 56 t"), Port("isidis", "Isidis Concession", "Mars", null, "not plannable") },
                },
                new TacSimKitPickGroup { Head = "Landing sites on Ceres", Aside = "by name", Rows = { ahuna, Port("commons", "Freeport Commons", null, "4 min · 1 t"), Port("juling", "Juling Shadow", null, "4 min · 1 t"), Port("kerwan", "Kerwan Floor", null, "4 min · 1 t") } },
                new TacSimKitPickGroup { Head = "Landing sites on Vesta", Rows = { Port("rhea", "Rheasilvia Commons", null, "6 h 08 min · 75 t") } },
            }, "stickney");

            Caption(board, "QUIET WORDS WITHOUT ROOM GO UNDER THE NAMES", x, 474f);
            var tall = new TacSimKitPicker(board, "KitTall", Letters, _ => { });
            tall.Open(new Vector2(x, 494f), 356f, all, new List<TacSimKitPickGroup>
            {
                new TacSimKitPickGroup { Head = "Ports, by flight time", Rows = { Port("voltaire", "Voltaire Anchorage", "Bonded anchorage on Deimos, Mars", "4 h 35 min · 49 t"), new TacSimKitPick { Id = "ceres", Words = "Ceres Freeport", Aside = "Belt trading port, Ceres", Word = "the ship lies here" } } },
                new TacSimKitPickGroup { Head = "Landing sites on Ceres", Aside = "by name", Rows = { Port("occator", "Occator Rim", null, "4 min · 1 t") } },
            }, null);

            Caption(board, "A SHORT LIST WHOSE ROWS ARE ACTS", x, 736f);
            var back = new TacSimKitPicker(board, "KitBack", Letters, _ => { }, hint: null);
            TacSimKitPick Good(string id, string name, string prices, string gain) => new TacSimKitPick { Id = id, Words = name, Second = prices, Figure = gain, Ink = TacSimKitInk.Gain };
            back.Open(new Vector2(x, 756f), 356f, all, new List<TacSimKitPickGroup>
            {
                new TacSimKitPickGroup { Head = "From Stickney Yards to Ceres Freeport, by name", Rows = { Good("alloy", "structural alloy stock", "450 cr there, 520 cr at home", "+70 cr a tonne"), Good("fittings", "yard fittings, crated", "520 cr there, 600 cr at home", "+80 cr a tonne") } },
            }, null);

            // At the foot of a window a list opens upward, with its right edge at that of its button.
            Caption(board, "IT OPENS UPWARD", 986f, 860f);
            var ops = new TacSimKitButton(board, "KitOps", Letters, new TacSimKitDesk(_ => { }, () => null), TacSimKitButton.InCard, ownLine: false);
            ops.Show(Act("ops", "Ops"), 60f);
            ops.Root.anchoredPosition = new Vector2(916f, -852f);
            var menu = new TacSimKitMenu(board, "KitUp", Letters, _ => { });
            menu.Open(new Vector2(976f, 848f), all, null, new[] { new TacSimKitChoice("fire", "Dock"), new TacSimKitChoice("hail", "Hail") }, null, upward: true);
        }

        // ---- The cards, the arrivals and the bars ---------------------------------------------------------------

        internal static void Cards(ScreenStage stage)
        {
            var board = KitBoard.Screen(stage, CardsTitle);
            var desk = new TacSimKitDesk(_ => { }, () => null);
            const float Wide = 400f, Top = 94f;
            TacSimKitCard Card(string name) => new TacSimKitCard(board, name, Letters, desk, TacSimKitCardLook.Page);

            Caption(board, "THE CARD OF A PLACE", 32f, 74f);
            var place = Card("KitDeparture");
            void DrawPlace()
            {
                place.Begin("stickney");
                place.Head("Shipyard on Phobos, Mars", TacSimKitInk.Plain, "Stickney Yards", null, false);
                place.Words("The Republic of Mars builds its ships here, in the rim of the largest crater on Phobos. Down is only a painted line: the moon holds almost nothing to the floor.");
                place.Words("Kasei Metals buys water ice and metal concentrate and sells structural alloy. The yard sells fittings.");
                place.FootOfPage("Ready to leave", Act("kit:undock", "Clear and undock", "takes her out now, and nobody can call her back."), null, Act("kit:add", "Add to the plan"), null,
                    _ => "Stickney Yards: 8 h 00 min (8.0 game days), there about 11:29 (18:29 UTC) today. Takes 9 of 30 t of fuel and 8 of 60 crew-days of provisions. 1 t of fuel stays aboard for maneuvers.");
                place.End(32f, Top, Wide, 430f);
            }
            desk.OnChanged += DrawPlace;
            DrawPlace();

            Caption(board, "ASHORE: OFF, WITH A WAY TO THE BERTH", 32f, 536f);
            var ashore = Card("KitAshore");
            ashore.Begin("ashore");
            ashore.Head("Mining ground, ice volcano · the quest's place", TacSimKitInk.Quest, "Ahuna Flank", null, true);
            ashore.FootOfPage(null, Off(Act("kit:undock2", "Clear and undock")), new[] { ("You undock from aboard the Salt Moth.", TacSimKitLine.Tone.Reason) }, Act("kit:supplies", "Top up", price: "160 cr"), Act("kit:add2", "Add to the plan"),
                under: "Figures as if aboard.", link: ("Walk to the berth", Nowhere));
            ashore.End(32f, 556f, Wide, 320f);

            Caption(board, "SHORT: EACH LINE OF THE SERVER WHOLE", 456f, 74f);
            var short_ = Card("KitShortCard");
            short_.Begin("short");
            short_.Head(null, TacSimKitInk.Plain, "A port with a long name that wraps and is never cut", null, false);
            short_.FootOfPage(null, Off(Act("kit:undock3", "Clear and undock")), new[]
            {
                ("To be at Stickney Yards by 18:29 UTC today takes 9 t and 1 t kept for maneuvers; the tank holds 5 t. Buy 5 t of reaction mass. Nothing was burned.", TacSimKitLine.Tone.Refused),
                ("The passage takes 10 crew-days; the locker holds 4. Buy 6 crew-days of provisions.", TacSimKitLine.Tone.Refused),
            }, Act("kit:ashore", "Step ashore to restock"), Act("kit:add3", "Add to the plan"));
            short_.End(456f, Top, Wide, 362f);

            Caption(board, "AN OPENED RUN: NAMES AND VALUES", 456f, 468f);
            var run = Card("KitRun");
            run.Begin("run");
            run.Head("Opened run · Orbital port over the Moon", TacSimKitInk.Plain, "Aitken Highport · water ice", null, false);
            run.Values(new TacSimKitValue("Buy here at", "100 cr a tonne"), new TacSimKitValue("Sells there at, the highest bid", "195 cr a tonne"), new TacSimKitValue("Load", "85 t, the hold limits it", isWords: true), new TacSimKitValue("The buyer takes", "4,100 t"),
                TacSimKitValue.Line, new TacSimKitValue("Flight, the soonest with a full hold", "4 h 35 min"), new TacSimKitValue("Fuel and provisions for it", "49 t · 5 crew-days"), new TacSimKitValue("They cost", "2,010 cr"),
                TacSimKitValue.Line, new TacSimKitValue("Is left", "+6,065 cr", TacSimKitInk.Gain), new TacSimKitValue("An hour of flight", "+1,322 cr", TacSimKitInk.Gain));
            run.FootOfPage(null, Act("kit:run", "Add to the plan", kind: TacSimKitKind.Quest), null, Act("kit:go", "Departure"), null);
            run.End(456f, 488f, 352f, 388f);

            Arrivals(board, desk, 880f, Top);
            Bars(board, 880f, 420f);
            Small(board, desk, 880f, 664f);
        }

        private static void Arrivals(RectTransform board, TacSimKitDesk desk, float x, float top)
        {
            Caption(board, "RADIOS, A SECOND LINE IN RED, AND A FIELD IN ITS COLUMN", x, 74f);
            TacSimKitColumn Column(string head, float least, bool isRight = false, bool grows = false) => new TacSimKitColumn { Head = head, Least = least, IsRight = isRight, Grows = grows };
            var list = new TacSimKitList(TacSimBarParts.Box(board, "KitArrivals"), Letters, desk, Nowhere, new[]
            {
                Column(null, 26f), Column("Arrival, by hour", 126f), Column("There", 210f, grows: true), Column("Fuel", 60f, true), Column("Crew-days", 76f, true), Column("Missing", 70f, true), Column("Drive off", 74f, true), new TacSimKitColumn(),
            }, TacSimKitTable.Low);
            list.Table.PartColumn = 2;
            list.Table.MakePart = into => new TacSimKitFieldPart(into, "KitHour", Letters, 74f, TacSimKitSegments.Height - 4f, (_, _) => { });
            list.Place(x, top, 642f, 290f);
            TacSimKitCell Figure(string words, TacSimKitInk ink = TacSimKitInk.Plain, string second = null) => new TacSimKitCell { Words = words, IsFigure = true, Ink = ink, Second = second, SecondInk = second == null ? (TacSimKitInk?)null : TacSimKitInk.Loss };
            TacSimKitTableRow Row(string key, string name, string there, string fuel, string days, TacSimKitCell missing, string off) => new TacSimKitTableRow
            {
                Key = key, Radio = false, Open = Nowhere, Cells = new[] { null, new TacSimKitCell { Words = name }, Figure(there), Figure(fuel), Figure(days), missing, Figure(off, TacSimKitInk.Quiet) },
            };
            var nothing = new TacSimKitCell { Words = "nothing", Ink = TacSimKitInk.Quiet };
            var hour = Row("hour", "At an hour", "(01:00 UTC)", "9 t", "8", Figure("4 t", TacSimKitInk.Loss), "92%");
            hour.Cells[2].Second = "tomorrow";
            (hour.Radio, hour.IsPicked, hour.LeastHeight) = (true, true, TacSimKitTable.Tall);
            hour.Part = new TacSimKitFieldWords { Id = "hour", Words = "18:00" };
            var later = Row("later", "At an hour", "(12:00 UTC)", null, null, null, null);
            (later.LeastHeight, later.Part) = (TacSimKitTable.Tall, new TacSimKitFieldWords { Id = "later", Words = "05:00", IsWrong = true });
            list.Draw(Data, new[]
            {
                Row("soonest", "Soonest", "06:45 (13:45 UTC)", "36 t", "4", Figure("32 t", TacSimKitInk.Loss, "6 crew-days"), "13%"), Row("4", "4 h", "07:29 (14:29 UTC)", "21 t", "4", Figure("17 t", TacSimKitInk.Loss), "61%"),
                Row("fits", "On the fuel aboard", "19:35 (02:35 UTC)", "4 t", "17", nothing, "98%"), hour, later,
                new TacSimKitTableRow { Key = "none", Radio = false, LeastHeight = TacSimKitTable.Tall, Cells = new[] { null, new TacSimKitCell { Words = "At an hour" }, new TacSimKitCell { Words = "an hour of your own time, 24 h ahead at most", Ink = TacSimKitInk.Quiet, Span = 6 }, null, null, null, null } },
            }, string.Empty);
        }

        private static void Bars(RectTransform board, float x, float top)
        {
            Caption(board, "BARS: ONE PART, THREE PARTS, AND NO MARK FOR AN UNKNOWN TANK", x, top);
            void Bar(float at, float down, float width, IReadOnlyList<TacSimKitBarPart> parts, (string, string, float)? mark, float whole)
            {
                var bar = new TacSimKitBar(board, Letters);
                bar.Show(parts, mark, whole, width);
                bar.Root.anchoredPosition = new Vector2(at, -down);
            }
            Bar(x, top + 30f, 298f, new[] { new TacSimKitBarPart("takes", "9", 9f) }, ("aboard", "5", 5f), 9f);
            Bar(x + 333f, top + 30f, 298f, new[] { new TacSimKitBarPart("takes", "8", 8f) }, ("aboard", "60", 60f), 60f);
            var site = new TacSimKitBar(board, Letters);
            site.Show(66, 40, 1, 108, 80, 631f);
            site.Root.anchoredPosition = new Vector2(x, -top - 86f);
            Bar(x, top + 142f, 298f, new[] { new TacSimKitBarPart("takes", "9", 9f) }, null, 9f);
            // The four hatches, of which the bar of a flight takes the others.
            for (int i = 0; i < 4; i++)
            {
                var image = TacSimBarParts.Box(board, "KitHatch").gameObject.AddComponent<Image>();
                (image.sprite, image.type) = (TacSimKitBar.Hatch(i % 2 == 1, i > 1), Image.Type.Tiled);
                TacSimKitWords.Stand(image.rectTransform, x + 333f + i * 76f, top + 142f, 70f, 14f);
            }
            var done = new TacSimKitVerdict(board, Letters);
            done.Show("Filed: orders 3 to 5 are on the plan.", 400f);
            done.Root.anchoredPosition = new Vector2(x, -top - 196f);
        }

        /// <summary>What has more states than a row shows: pills, arrows, and all that is off on a raised card.</summary>
        private static void Small(RectTransform board, TacSimKitDesk desk, float x, float top)
        {
            Caption(board, "PILLS AND ARROWS IN ALL STATES, AND OFF ON A RAISED CARD", x, top);
            float at = x;
            foreach (var (words, tone) in new[] { ("pending", TacSimKitTone.Plain), ("next", TacSimKitTone.Live), ("checked", TacSimKitTone.Good), ("refused", TacSimKitTone.Bad), ("not checked", TacSimKitTone.Open) })
            {
                var tag = new TacSimKitTag(board, Letters);
                float wide = tag.Show(words, tone);
                tag.Stand(at, top + 24f);
                at += wide + 10f;
            }
            at = x + 410f;
            foreach (var (state, over) in new[] { (TacSimKitState.Rest, false), (TacSimKitState.Rest, true), (TacSimKitState.Armed, false), (TacSimKitState.Sent, false), (TacSimKitState.Off, false) })
            {
                var arrow = new TacSimKitButton(board, "KitArrow", Letters, desk, TacSimKitButton.InTable, ownLine: false);
                arrow.Pose(Arrow("arrow", true), state, over, timeLeft: 5f / 8f);
                arrow.Root.anchoredPosition = new Vector2(at, -top - 21f);
                at += 32f;
            }
            var card = TacSimLogPanel.Framed(board, "KitRaised", 5f, TacSimPalette.Raised(0.07f), TacSimPalette.Hairline);
            TacSimPanelColumn.Stand(card, x, top + 62f, 642f, 140f);
            var off = new TacSimKitButton(card, "KitOffHere", Letters, desk, ownLine: false) { Fills = true, OnRaised = true };
            off.Show(Off(Act("off", "Save description")), 180f);
            off.Root.anchoredPosition = new Vector2(16f, -16f);
            var arrowOff = new TacSimKitButton(card, "KitArrowOff", Letters, desk, TacSimKitButton.InTable, ownLine: false) { OnRaised = true };
            arrowOff.Show(Arrow("arrow:off", false, isOn: false));
            arrowOff.Root.anchoredPosition = new Vector2(212f, -23f);
            var box = new TacSimKitBox(card, "KitBoxOff", Letters, Nowhere, onRaised: true);
            box.Show(new TacSimKitBoxLook { Words = "Ceres Freeport", WhyOff = "under way" });
            box.LayOut(254f, 18f, 372f);
            var segments = new TacSimKitSegments(card, "KitSegmentsOff", Letters, _ => { }, shares: true, onRaised: true);
            segments.Show(new[] { new TacSimKitChoice("a", "Every rig"), new TacSimKitChoice("b", "Rig 1", whyOff: "out"), new TacSimKitChoice("c", "Rig 2", whyOff: "out") }, "a");
            segments.LayOut(16f, 76f, 610f);
        }
    }
}
#endif
