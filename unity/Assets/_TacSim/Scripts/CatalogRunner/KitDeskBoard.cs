#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// The parts of the kit that the desks with a sidebar brought, in all their states: the sidebar, a row with a tick box, the amount box, rows of a form,
    /// bars with their figure over them, a card with a place under its head and a small table, and the foot of a page. All of it is a sample.
    /// </summary>
    internal static class KitDeskBoard
    {
        internal const string Title = "Parts of a desk with a sidebar";
        private static readonly Action Nowhere = () => { };

        private static void Caption(Transform on, string words, float x, float y, float width = 400f)
        {
            var text = TacSimBarParts.Word(on, TacSimFonts.Base, words.ToUpperInvariant(), 11, FontStyle.Bold, TextAnchor.UpperLeft, TacSimPalette.TextOff);
            TacSimFonts.Wear(text, TacSimFace.Label);
            TacSimKitWords.Stand(text.rectTransform, x, y, width, 14f);
        }

        internal static void Desk(ScreenStage stage)
        {
            var board = KitBoard.Screen(stage, Title);
            Sidebars(board);
            Ticks(board, 432f, 96f);
            Amounts(board, 432f, 372f);
            Meters(board, 432f, 660f);
            Cards(board, 826f, 96f);
            Feet(board, 826f, 690f);
        }

        private static void Sidebars(RectTransform board)
        {
            void Side(string caption, float x, int? count, bool quest, string on)
            {
                Caption(board, caption, x, 96f);
                var side = new TacSimKitSidebar(board, $"KitDeskSide_{x:0}", TacSimFonts.Base, _ => { });
                side.Show(new[]
                {
                    new TacSimKitSideGroup("Orders", new TacSimKitSideRow("orders", "Your orders", count == null ? (int?)null : 1)),
                    new TacSimKitSideGroup("Works", new TacSimKitSideRow("refining", "Refining", count, quest), new TacSimKitSideRow("munitions", "Munitions", count == null ? (int?)null : 8),
                        new TacSimKitSideRow("parts", "Parts", count == null ? (int?)null : 13), new TacSimKitSideRow("modules", "Modules", count == null ? (int?)null : 3)),
                    new TacSimKitSideGroup("Shipyard", new TacSimKitSideRow("light", "Light yard", count == null ? (int?)null : 6), new TacSimKitSideRow("heavy", "Heavy yard", count == null ? (int?)null : 11), new TacSimKitSideRow("coop", "Co-op yard")),
                    new TacSimKitSideGroup("Your ship", new TacSimKitSideRow("bay", "Ship bay"), new TacSimKitSideRow("core", "Core shop"), new TacSimKitSideRow("posture", "Posture and captives")),
                    new TacSimKitSideGroup("Other", new TacSimKitSideRow("operations", "Operations"), new TacSimKitSideRow("minds", "Minds", isLink: true)),
                }, on);
                side.Root.anchoredPosition = new Vector2(x, -120f);
            }
            Side("Counted, one of the quest", 32f, 128, true, "parts");
            Side("Nobody has said yet", 228f, null, false, "refining");
        }

        private static void Ticks(RectTransform board, float x, float y)
        {
            Caption(board, "Rows that can be picked beside each other", x, y);
            var desk = new TacSimKitDesk(_ => { }, () => null);
            var box = TacSimKitChoices.Root(board, "KitDeskTicks");
            TacSimPanelColumn.Stand(box, x, y + 24f, 374f, 240f);
            var head = TacSimKitChoices.Root(box, "Head");
            var rows = TacSimKitChoices.Root(box, "Rows");
            rows.anchoredPosition = new Vector2(0f, -TacSimKitTable.HeadHeight);
            var table = new TacSimKitTable(head, rows, TacSimFonts.Base, desk, TacSimKitTable.Low)
            {
                Columns = new[] { new TacSimKitColumn { Least = 26f }, new TacSimKitColumn { Head = "Work", Grows = true }, new TacSimKitColumn { Head = "Price", IsRight = true, Least = 90f }, new TacSimKitColumn() },
            };
            TacSimKitTableRow Row(string key, TacSimTick tick, string name, string price, string why = null) => new TacSimKitTableRow
            {
                Key = key, Tick = tick, IsPicked = tick == TacSimTick.On, Open = tick == TacSimTick.Cannot || tick == TacSimTick.Sent ? null : Nowhere, Under = why, LineFrom = 1,
                Cells = new[] { null, new TacSimKitCell { Words = name }, new TacSimKitCell { Words = price, IsFigure = true } },
            };
            table.Draw(new[]
            {
                Row("rest", TacSimTick.Off, "Armor, hull", "1,380 cr"), Row("on", TacSimTick.On, "Unjam the cannon", "240 cr"),
                Row("cannot", TacSimTick.Cannot, "Replace the machine gun", "480 cr", "The workshop has no coaxial machine gun in its stores."), Row("sent", TacSimTick.Sent, "Rearm the cannon, 24 rounds", "7.20 cr"),
            }, 374f, false);
        }

        private static void Amounts(RectTransform board, float x, float y)
        {
            Caption(board, "An amount, at rest, at its ends, and typed", x, y);
            void Amount(float at, int value, int most, string typed = null)
            {
                var box = new TacSimKitAmount(board, $"KitDeskAmount_{at:0}", TacSimFonts.Base, (_, _) => { });
                box.Show("sample", value, most);
                box.Root.anchoredPosition = new Vector2(x + at, -y - 24f);
                if (typed == null) return;
                box.Box.Number.onClick.Invoke();
                box.Input.text = typed;
            }
            Amount(0f, 5, 100);
            Amount(94f, 1, 100);
            Amount(188f, 100, 100);
            Amount(282f, 5, 100, "12");

            Caption(board, "Rows of a form", x, y + 76f);
            float row = y + 100f;
            void Form(string label, string hint, float width, float control)
            {
                var form = new TacSimKitFormRow(board, $"KitDeskForm_{label}_{width:0}", TacSimFonts.Base);
                var box = new TacSimKitBox(form.Root, "KitDeskBox", TacSimFonts.Base, Nowhere);
                box.Show(new TacSimKitBoxLook { Words = "Larkline" });
                box.LayOut(0f, 0f, control);
                row += form.LayOut(label, box.Root, control, hint, x, row, width) + 12f;
            }
            Form("For", "You pay, and it gets what is made.", 374f, 136f);
            Form("For", "With less room the hint stands under the control, whole.", 336f, 180f);
        }

        private static void Meters(RectTransform board, float x, float y)
        {
            Caption(board, "Bars with their figure over them", x, y);
            void Meter(int column, int line, string name, string figure, float? share, float? more = null, string moreWords = null, string word = null)
            {
                var meter = new TacSimKitMeter(board, TacSimFonts.Base);
                meter.Show(name, figure, share, more, moreWords, 177f, word);
                meter.Root.anchoredPosition = new Vector2(x + column * 197f, -y - 24f - line * 62f);
            }
            Meter(0, 0, "Hull", "200 of 1,350", 0.15f, 1f, "with the ticked work 1,350");
            Meter(1, 0, "Engine", "120 of 120", 1f);
            Meter(0, 1, "Turret", "0 of 1,080", 0f, word: "destroyed");
            Meter(1, 1, "Left track", null, null);
        }

        private static void Cards(RectTransform board, float x, float y)
        {
            void Card(int at, string title, string key, params TacSimKitGridRow[] rows)
            {
                var desk = new TacSimKitDesk(_ => { }, () => null);
                var card = new TacSimKitCard(board, $"KitDeskCard_{at}", TacSimFonts.Base, desk, TacSimKitCardLook.Page);
                var runs = new TacSimKitAmount(card.Root, $"KitDeskRuns_{at}", TacSimFonts.Base, (_, _) => { });
                TacSimKitFormRow row = null;
                card.Begin(key);
                card.Head("Quote", TacSimKitInk.Plain, title, null, false);
                card.Under(48f, (into, width) =>
                {
                    row ??= new TacSimKitFormRow(into, $"KitDeskRow_{at}", TacSimFonts.Base);
                    if (runs.Root.parent != row.Root) runs.Root.SetParent(row.Root, false);
                    runs.Show(key, 5, 100);
                    row.LayOut("Runs", runs.Root, TacSimKitAmount.Wide, "1 to 100 in one order", card.SidePad, 11f, width - 2f * card.SidePad, TacSimKitAmount.High);
                });
                card.Grid(new[] { "It takes", "Needed", "In hold", "Missing" }, rows, lossColumn: 2);
                card.Values(new TacSimKitValue("It makes", "4 t of structural alloy stock", isWords: true), new TacSimKitValue("Fee of the work", "397 cr when the work starts", isWords: true));
                card.FootOfPage(null, new TacSimAct { Id = $"kit:book:{at}", Label = "Book 5 runs", Price = "847 cr", Command = "example", Names = "books 5 runs of alloy refining" }, null, null, null);
                card.End(x + at * 382f, y, 370f, 560f);
            }
            Card(0, "Alloy refining", "kit-alloys", new TacSimKitGridRow("metal concentrate", "25 t", "3 t", "22 t"));
            Card(1, "Dray hull kit", "kit-dray",
                new TacSimKitGridRow("structural alloy stock", "163 t", "163 t", null), new TacSimKitGridRow("yard fittings, crated", "55 t", "12 t", "43 t"),
                new TacSimKitGridRow("hauler power plant", "1", null, "1"), new TacSimKitGridRow("civil reactor core, sealed, with its papers", "1", "1", null),
                new TacSimKitGridRow("carbon ore, run-of-mine", "1,250 t", "1,250 t", null), new TacSimKitGridRow("water ice", "8 t", "8 t", null), new TacSimKitGridRow("volatiles", "8 t", "8 t", null));
        }

        private static void Feet(RectTransform board, float x, float y)
        {
            Caption(board, "The foot of a page, while an act waits", x, y);
            var desk = new TacSimKitDesk(_ => { }, () => null);
            var foot = new TacSimKitFoot(board, "KitDeskFoot_", TacSimFonts.Base, desk);
            void Draw()
            {
                foot.Begin();
                foot.Button(new TacSimAct { Id = "kit:order", Label = "Order 2 jobs", Price = "247.20 cr", Command = "example", Names = "orders unjam cannon and rearm cannon for 247.20 cr, about 6 min" }, "The rig is held until it is done.");
                foot.Button(new TacSimAct { Id = "kit:all", Label = "Order all", Reason = "The workshop has no coaxial machine gun in its stores." });
                foot.High(740f);
                foot.Lay(x, y + 24f);
            }
            desk.OnChanged += Draw;
            Draw();
        }
    }
}
#endif
