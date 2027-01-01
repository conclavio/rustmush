#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// The parts of the kit that the ground brought, in all their states: the slots of the foot with every name and every second line, the line over them,
    /// the map in three frames of the server, the marks, the chips of the rigs, and choices with the diamond of the quest.
    /// </summary>
    internal static class KitGroundBoard
    {
        internal const string Title = "The ground: slots, what goes on, the map, marks and chips";

        private static void Caption(Transform on, string words, float x, float y)
        {
            var text = TacSimBarParts.Word(on, TacSimFonts.Base, words.ToUpperInvariant(), 11, FontStyle.Bold, TextAnchor.UpperLeft, TacSimPalette.TextOff);
            TacSimFonts.Wear(text, TacSimFace.Label);
            TacSimKitWords.Stand(text.rectTransform, x, y, 700f, 14f);
        }

        internal static void Ground(ScreenStage stage)
        {
            var board = KitBoard.Screen(stage, Title);
            Slots(board, 32f, 74f);
            Lines(board, 32f, 404f);
            Maps(board, 784f, 74f);
            Marks(board, 784f, 486f);
            Chips(board, 784f, 620f);
            Choices(board, 32f, 800f);
        }

        // ---- The slots ---------------------------------------------------------------------------------------

        private static TacSimSlot Slot(float share, string name, string second, string why = null, bool isOfQuest = false, string names = null, TacSimAct beside = null, bool isOut = false) => new TacSimSlot
        {
            Share = share, Second = second, Beside = beside,
            Act = new TacSimAct { Id = $"kit:{name}", Label = name, Command = why == null ? "example" : null, Reason = why, IsOfQuest = isOfQuest, Names = names, GoesOnce = true, IsOut = isOut },
        };

        private static TacSimAct Quietly(bool on) => new TacSimAct { Id = "kit:quietly", Label = "quietly", Command = on ? "example" : null, Reason = on ? null : "It waits.", GoesOnce = true };

        /// <summary>The widths of the six of a rig: each name and each second line that it ever has stands whole.</summary>
        internal static readonly float[] Shares = { 84f, 112f, 156f, 90f, 98f, 150f };

        private static void Slots(RectTransform board, float x, float y)
        {
            var desk = new TacSimKitDesk(_ => { }, () => null);
            void Row(string caption, params TacSimSlot[] slots)
            {
                Caption(board, caption, x, y);
                var bar = new TacSimSlotBar(board, TacSimFonts.Base, desk);
                bar.Show(slots);
                TacSimKitWords.Stand(bar.Root, x, y + 18f, TacSimSlotBar.Width, TacSimSlotBar.Height);
                y += 18f + TacSimSlotBar.Height + 8f;
            }
            const string waits = "It waits.";
            Row("A rig at rest on a pocket, and the next step of the quest", Slot(84f, "Scan", "25 s"), Slot(112f, "Sound", "50 s", beside: Quietly(true)), Slot(156f, "Mine strategic ore", "as many as fit", isOfQuest: false), Slot(90f, "Claims", "the chart"),
                Slot(98f, "Unload", "in the bay", waits), Slot(150f, "Bring the rig in", "the drive and 13 s", isOfQuest: true));
            Row("All of them off, one on its way", Slot(84f, "Scan", "25 s", isOut: true), Slot(112f, "Sound", "50 s", waits, beside: Quietly(false)), Slot(156f, "Mine carbon ore", "the plan mines", waits), Slot(90f, "Claims", "the chart"),
                Slot(98f, "Unload", "12 t · 25 s", waits), Slot(150f, "Bring the rig in", "0:20 left", waits));
            Row("At the hole, and in the bay", Slot(84f, "Scan", "38 s"), Slot(112f, "Sound", "1:03", beside: Quietly(true)), Slot(156f, "Go deeper", "up to 82%"), Slot(90f, "Claims", "the chart"), Slot(98f, "Unload", "5 t · 25 s"), Slot(150f, "Launch", "13 s"));
            Row("Eight of a fight, seven of a replay", Enumerable.Range(1, 8).Select(n => Slot(1f, n == 8 ? "Exit" : $"Slot {n}", n == 1 ? "ready" : n == 2 ? "5.1 s" : string.Empty)).ToArray());
        }

        // ---- The line of what goes on -----------------------------------------------------------------------

        private static void Lines(RectTransform board, float x, float y)
        {
            Caption(board, "What goes on: two rigs, a refusal, and one with a button", x, y);
            var line = new TacSimGoesOnLine(board, TacSimFonts.Base, new TacSimKitDesk(_ => { }, () => null));
            line.Show(new[]
            {
                new TacSimGoesOnRow { Words = "Rig 1: Mining metal ore at J45, cycle 1 of 4", Time = "2:00 left", Sentence = TacSimGroundWords.RunHolds, Done01 = 0.2f },
                new TacSimGoesOnRow { Words = "Rig 2: Driving", Time = "1:10 left", Done01 = 0.6f },
                new TacSimGoesOnRow { Words = "That hole has changed; look again.", IsRed = true },
                new TacSimGoesOnRow { Words = "The heat holds the cannon back", IsRed = true, Act = new TacSimAct { Id = "kit:hold", Label = "Hold fire", Command = "example" } },
                new TacSimGoesOnRow { Words = "Rig 1", Sentence = TacSimGroundWords.PlanHolds },
            });
            TacSimKitWords.Stand(line.Root, x, y + 18f, TacSimGoesOnLine.Width, line.Height);
        }

        // ---- The map -----------------------------------------------------------------------------------------

        private static JsonNode Of512(string view) => RecordedPortServer.InRepository($"unity/Assets/_TacSim/Scripts/Tests/Fixtures~/site_map_512_{view}.json");

        /// <summary>The things of a frame as the map of a rig has them, with every kind of mark that it has.</summary>
        internal static List<TacSimMapThing> Things(JsonNode frame, string quest = null)
        {
            var (view, data) = (TacSimSiteView.Read(frame), TacSimGroundMapData.Read(frame));
            var things = new List<TacSimMapThing>();
            var rig = view.Rigs.FirstOrDefault(one => one.Cell != null);
            if (rig?.Cell is { } cell) things.Add(new TacSimMapThing { Key = "rig:1", Meters = TacSimGroundMapData.OfSiteCell(cell.X, cell.Y), Heading = 140f, Rank = 0 });
            if (data.Ship is { } ship) things.Add(new TacSimMapThing { Key = "ship", Meters = ship, Mark = new TacSimGroundMark(TacSimGroundSign.Ship), Name = "ship", Rank = 1, Keeps = true });
            foreach (var row in view.Rows.Where(row => row.Cell != null))
                things.Add(new TacSimMapThing
                {
                    Key = row.Target, Meters = TacSimGroundMapData.OfSiteCell(row.Cell.Value.X, row.Cell.Value.Y), Mark = row.IsField ? default : TacSimGroundMarks.Of(row), Name = row.Target,
                    Rank = row.Target == quest ? 2 : 4, Keeps = row.Target == quest, IsOfQuest = row.Target == quest, Square = row.IsField ? 320f : (float?)null,
                });
            foreach (var pit in data.Pits) things.Add(new TacSimMapThing { Key = "pit", Meters = pit.At, Mark = TacSimGroundMarks.Of(pit), Rank = 6, StaysAtEdge = false });
            foreach (var other in data.Others) things.Add(new TacSimMapThing { Key = "other", Meters = other.At, Mark = new TacSimGroundMark(TacSimGroundSign.OtherRig), Rank = 5, StaysAtEdge = false });
            return things;
        }

        private static void Maps(RectTransform board, float x, float y)
        {
            void Map(string caption, float at, float width, float height, JsonNode frame, string quest, string pointed, float bar)
            {
                Caption(board, caption, at, y);
                var map = new TacSimGroundMap(board, TacSimFonts.Base);
                map.LayOut(at, y + 18f, width, height);
                map.Show(TacSimGroundMapData.Read(frame), Things(frame, quest), bar, pointed);
            }
            var trial = ScreenStage.Fixture("site/ground_trial.json")["ask"];
            Map("Around the rig, trial site", x, 300f, 372f, trial, "N195", null, 100f);
            Map("The same, 512 cells", x + 312f, 236f, 300f, Of512("drive"), null, null, 100f);
            Map("The whole site, N-NE pointed at", x + 560f, 224f, 288f, ScreenStage.Fixture("site/ground_site.json")["whole"], null, "N-NE", 500f);
        }

        // ---- The marks --------------------------------------------------------------------------------------

        private static void Marks(RectTransform board, float x, float y)
        {
            Caption(board, "Marks: at rest, a hole in it, worked out, named by the quest. Ground: as in the legend", x, y);
            var layer = TacSimChartLines.Make(board, "KitGroundMarks");
            TacSimBarParts.Place((RectTransform)layer.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var lines = new List<TacSimChartLines.Line>();
            int at = 0;
            foreach (TacSimGroundSign sign in System.Enum.GetValues(typeof(TacSimGroundSign)))
            {
                if (sign == TacSimGroundSign.None) continue;
                float left = x + 10f + at % 6 * 128f, top = y + 32f + at / 6 * 28f;
                TacSimGroundMarks.Draw(lines, new Vector2(left, top), new TacSimGroundMark(sign), TacSimGroundMarks.InkOf(new TacSimGroundMark(sign)));
                float after = left;
                if (sign == TacSimGroundSign.Strong || sign == TacSimGroundSign.Faint || sign == TacSimGroundSign.Odd || sign == TacSimGroundSign.Pocket)
                {
                    TacSimGroundMarks.Draw(lines, new Vector2(left + 17f, top), new TacSimGroundMark(sign, isHole: true), TacSimPalette.Text);
                    TacSimGroundMarks.Draw(lines, new Vector2(left + 34f, top), new TacSimGroundMark(sign, isWorkedOut: true), TacSimGroundMarks.InkOf(new TacSimGroundMark(sign, isWorkedOut: true)));
                    TacSimGroundMarks.Draw(lines, new Vector2(left + 51f, top), new TacSimGroundMark(sign), TacSimGroundMarks.InkOf(new TacSimGroundMark(sign), isOfQuest: true));
                    after += 51f;
                }
                Word(board, TacSimGroundMarks.WordOf(sign), after + 12f, top - 8f);
                at++;
            }
            layer.Show(lines);
            at = 0;
            foreach (TacSimGroundClass ground in System.Enum.GetValues(typeof(TacSimGroundClass)))
            {
                var swatch = TacSimBarParts.Box(board, "Swatch").gameObject.AddComponent<UnityEngine.UI.Image>();
                swatch.color = TacSimGroundMap.ColorOf(ground);
                TacSimKitWords.Stand(swatch.rectTransform, x + at * 108f, y + 92f, 16f, 16f);
                Word(board, TacSimGroundMapData.WordOf(ground) ?? "not told", x + at * 108f + 22f, y + 92f);
                at++;
            }
        }

        private static void Word(Transform on, string words, float x, float y)
        {
            var text = TacSimBarParts.Word(on, TacSimFonts.Base, words, 12, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextSecondary);
            TacSimKitWords.Stand(text.rectTransform, x, y, 120f, 16f);
        }

        // ---- The chips of the rigs, and choices with a diamond -----------------------------------------------

        private static void Chips(RectTransform board, float x, float y)
        {
            Caption(board, "Chips: picked, one that asks, low, unknown, away, and one over the whole width", x, y);
            void Chip(int column, int row, string name, TacSimGroundWords.Said does, int? charge, bool picked = false, bool off = false, float width = TacSimRigChip.Width)
            {
                var chip = new TacSimRigChip(board, $"KitChip_{name}", TacSimFonts.Base, null);
                chip.Show(name, does, charge, picked, off, width);
                chip.Root.anchoredPosition = new Vector2(x + column * (TacSimRigChip.Width + 6f), -(y + 18f + row * (TacSimRigChip.Height + 6f)));
            }
            Chip(0, 0, "Rig 1", new TacSimGroundWords.Said("out, mining"), 90, picked: true);
            Chip(1, 0, "Rig 2", new TacSimGroundWords.Said("asks: hole N241", true), 64);
            Chip(2, 0, "Rig 3", new TacSimGroundWords.Said("full, waits", true), 22);
            Chip(3, 0, "Rig 4", new TacSimGroundWords.Said("in the bay, 5 of 12 t"), null);
            Chip(0, 1, "Rig 2", new TacSimGroundWords.Said("away"), null, off: true);
            Chip(1, 1, "Rig 1", new TacSimGroundWords.Said("on plan 1"), 100, width: TacSimRigChip.Whole);
        }

        private static void Choices(RectTransform board, float x, float y)
        {
            Caption(board, "Choices where the quest goes on: one of them, and the picked one", x, y);
            TacSimKitChoice[] Ores() => new[]
            {
                new TacSimKitChoice("metals", "Metals"), new TacSimKitChoice("volatiles", "Volatiles"), new TacSimKitChoice("carbon", "Carbon", isOfQuest: true), new TacSimKitChoice("strategic", "Strategic"),
            };
            void Tabs(float left, string on)
            {
                var tabs = new TacSimKitSegments(board, $"KitOres_{on}", TacSimFonts.Base, null, shares: true);
                tabs.Show(Ores(), on);
                tabs.LayOut(left, y + 20f, 340f, 32f);
            }
            Tabs(x, "metals");
            Tabs(x + 360f, "carbon");
            var pills = new TacSimKitPills(board, "KitOrePills", TacSimFonts.Base, null);
            pills.Show(Ores(), "carbon");
            pills.LayOut(x, y + 60f);
        }
    }
}
#endif
