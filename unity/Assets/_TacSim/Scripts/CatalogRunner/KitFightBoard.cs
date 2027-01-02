#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The parts of the kit that a fight brought, in all their states and with the longest words that each ever has: eight slots, the line of alerts, the map of any
    /// ground, the marks of contacts, pills, steps, chips, and the act that waits for its owner.
    /// </summary>
    internal static class KitFightBoard
    {
        internal const string Title = "A fight: eight slots, alerts, the map of any ground, marks, pills, steps and chips";

        /// <summary>The widths of eight slots on 720, measured with the real letters by the longest words of each. They fill it to the pixel.</summary>
        internal static readonly float[] Shares = { 92f, 92f, 112f, 71f, 91f, 88f, 77f, 62f };

        private static void Caption(Transform on, string words, float x, float y)
        {
            var text = TacSimBarParts.Word(on, TacSimFonts.Base, words.ToUpperInvariant(), 11, FontStyle.Bold, TextAnchor.UpperLeft, TacSimPalette.TextOff);
            TacSimFonts.Wear(text, TacSimFace.Label);
            TacSimKitWords.Stand(text.rectTransform, x, y, 700f, 14f);
        }

        private static void Word(Transform on, string words, float x, float y, float width = 120f)
        {
            var text = TacSimBarParts.Word(on, TacSimFonts.Base, words, 12, FontStyle.Normal, TextAnchor.MiddleLeft, TacSimPalette.TextSecondary);
            TacSimKitWords.Stand(text.rectTransform, x, y, width, 16f);
        }

        internal static void Fight(ScreenStage stage)
        {
            var board = KitBoard.Screen(stage, Title);
            Slots(board, 32f, 74f);
            Lines(board, 32f, 496f);
            Pills(board, 32f, 744f);
            Maps(board, 784f, 74f);
            Marks(board, 784f, 508f);
            Buttons(board, 784f, 660f);
        }

        // ---- The slots ---------------------------------------------------------------------------------------

        internal static TacSimSlot Slot(int at, string name, string second, string why = null, float? waits = null, string names = null) => new TacSimSlot
        {
            Share = Shares[at], Second = second,
            Act = new TacSimAct { Id = $"kit:{name}", Label = name, Command = why == null ? "example" : null, Reason = why, Waits = waits, Names = names, Kind = name == "Exit" ? TacSimKitKind.Destructive : TacSimKitKind.Normal },
        };

        private static void Slots(RectTransform board, float x, float y)
        {
            void Row(string caption, string flash, params TacSimSlot[] slots)
            {
                Caption(board, caption, x, y);
                var bar = new TacSimSlotBar(board, TacSimFonts.Base, new TacSimKitDesk(_ => { }, () => null) { RowsStand = true }, isTight: true);
                bar.Show(slots);
                if (flash != null) bar.Flash(flash);
                TacSimKitWords.Stand(bar.Root, x, y + 18f, TacSimSlotBar.Width, TacSimSlotBar.Height);
                y += 18f + TacSimSlotBar.Height + 8f;
            }
            const string off = "Power is off.";
            TacSimSlot[] Rest(string gate = "Hold fire") => new[] { Slot(3, "Scan", "in the log"), Slot(4, gate, gate == "Hold fire" ? "fires now" : "holds now"), Slot(5, "Camera", "overhead"), Slot(6, "Optics", "2.5x"), Slot(7, "Exit", "for good") };
            Row("Three guns: ready, loading, and out of reach. The laser has just fired", "kit:Laser", new[] { Slot(0, "Cannon", "22 · Space"), Slot(1, "Laser", "ready"), Slot(2, "Machine gun", "540 · out of reach") }.Concat(Rest()).ToArray());
            Row("Lost, too hot, empty, fire held", null, new[] { Slot(0, "Cannon", "lost", "The cannon is lost."), Slot(1, "Laser", "too hot · Space", "Too hot for the laser: 52 of 60."), Slot(2, "Machine gun", "0 · empty", "The machine gun is empty.") }.Concat(Rest("Free fire")).ToArray());
            Row("Power off", null, new[] { Slot(0, "Cannon", "22 · 15.0 s", off), Slot(1, "Laser", "ready", off), Slot(2, "Machine gun", "600 · ready", off), Slot(3, "Scan", "in the log", off) }.Concat(Rest().Skip(1)).ToArray());
            Row("A neutral is asked about: slot 1 was pressed", null, new[] { Slot(0, "Cannon", "22 · Space", waits: 0.6f), Slot(1, "Laser", "ready"), Slot(2, "Machine gun", "600 · ready") }.Concat(Rest()).ToArray());
            Row("Two guns: the rest moves up and grows", null, new[] { Slot(0, "Cannon", "22 · Space"), Slot(2, "Machine gun", "600 · ready") }.Concat(Rest()).ToArray());
        }

        // ---- The line of alerts ------------------------------------------------------------------------------

        private static void Lines(RectTransform board, float x, float y)
        {
            Caption(board, "Alerts: the worst one, how many more, and a button. The last is cut beside a side panel", x, y);
            void Line(float top, float width, TacSimGoesOnRow row)
            {
                var line = new TacSimGoesOnLine(board, TacSimFonts.Base, new TacSimKitDesk(_ => { }, () => null));
                line.Show(new[] { row }, width);
                TacSimKitWords.Stand(line.Root, x, y + 18f + top, width, line.Height);
            }
            TacSimAct Act(string label, TacSimKitKind kind = TacSimKitKind.Normal) => new TacSimAct { Id = $"kit:{label}", Label = label, Command = "example", Kind = kind };
            Line(0f, 720f, new TacSimGoesOnRow { Words = "Power is off. A thermal sight finds a cold machine only from close by.", Act = Act("Startup", TacSimKitKind.Bright) });
            Line(56f, 720f, new TacSimGoesOnRow { Words = "Too hot for the laser: 52 of 60.", IsRed = true, More = "2 more", MoreSays = "Sight jammed, 40% of its reach left.\nThe cannon is empty.", Act = Act("Hold fire") });
            Line(112f, 720f, new TacSimGoesOnRow { Words = "FIRE refused. The cannon is still cycling: 5 s left before the next round is in.", IsRed = true, More = "3 more" });
            Line(168f, 460f, new TacSimGoesOnRow { Words = "Left arm, right arm, left leg nearly gone.", IsRed = true, More = "2 more" });
        }

        // ---- Pills, steps and chips --------------------------------------------------------------------------

        private static void Pills(RectTransform board, float x, float y)
        {
            Caption(board, "Places: the machine drives to B, and F cannot be reached. Steps: whole, damaged, badly damaged, destroyed", x, y);
            var desk = new TacSimKitDesk(_ => { }, () => null);
            int at = 0;
            foreach (string letter in new[] { "A", "B", "C", "E", "F" })
            {
                var pill = new TacSimKitPlacePill(board, TacSimFonts.Base, desk, letter);
                pill.Show(new TacSimAct { Id = $"kit:to:{letter}", Label = letter, Command = letter == "F" ? null : "example" }, letter == "B");
                pill.Root.anchoredPosition = new Vector2(x + at++ * 32f, -(y + 20f));
            }
            at = 0;
            foreach (string word in new[] { "destroyed", "badly damaged", "damaged", "mostly whole" })
            {
                var steps = new TacSimKitSteps(board);
                steps.Show(at);
                TacSimKitWords.Stand(steps.Root, x + 200f + at * 130f, y + 24f, TacSimKitSteps.Width, TacSimKitSteps.Height);
                Word(board, word, x + 200f + at * 130f, y + 32f);
                at++;
            }
            y += 62f;
            Caption(board, "Chips: picked, a name that is cut, a machine with its order, the player. And the same for who cannot order", x, y);
            void Chip(int column, int row, string call, string words, bool picked = false, bool off = false)
            {
                var chip = new TacSimSquadChip(board, TacSimFonts.Base, $"{call}{row}", null);
                chip.Show(call, words, picked, off, 121f);
                chip.Root.anchoredPosition = new Vector2(x + column * 127f, -(y + 18f + row * 34f));
            }
            Chip(0, 0, "RD", "a machine", picked: true);
            Chip(1, 0, "RT", "Alexandria Montgomery");
            Chip(2, 0, "RV", "ordered: withdraw");
            Chip(3, 0, "RA", "you, leader");
            Chip(4, 0, "RK", "a machine");
            Chip(0, 1, "RD", "leader", off: true);
            Chip(1, 1, "RT", "Alexandria Montgomery", off: true);
            Chip(2, 1, "RA", "you", off: true);
        }

        // ---- The map -----------------------------------------------------------------------------------------

        /// <summary>The things of a frame as the map of a fight has them, with every kind of mark.</summary>
        internal static List<TacSimMapThing> Things(TacSimFightFrame frame, TacSimFightMapData ground, string litPlace = null)
        {
            var things = new List<TacSimMapThing> { new TacSimMapThing { Key = "own", Meters = frame.At.Value, Heading = frame.HeadingDeg, Rank = 0 } };
            things.AddRange(ground.Places.Select(place => new TacSimMapThing { Key = place.Letter, Meters = place.At, Pill = place.Letter, IsLit = place.Letter == litPlace, Name = string.Empty, NameAtEdge = $"{place.Letter} · {Vector2.Distance(place.At, frame.At.Value) / 1_000f:0.0} km", Rank = 3 }));
            things.AddRange(frame.Contacts.Where(one => one.At != null).Select(one => new TacSimMapThing
            {
                Key = one.Id, Meters = one.At.Value, Contact = TacSimContactMarks.Of(one), Name = one.Name, NameAtEdge = $"{one.Name} · {one.RangeM} m", Rank = one.Id == frame.LockId ? 1 : 4, Keeps = one.Id == frame.LockId, StaysAtEdge = one.Side != TacSimFightSide.Friend && !one.IsWreck,
            }));
            return things;
        }

        private static void Maps(RectTransform board, float x, float y)
        {
            var frame = TacSimFightFrame.Read(ScreenStage.Fixture("cockpit/cockpit_hold.json"));
            var ground = TacSimFightMapData.Read(ScreenStage.Fixture("cockpit/arena_map_ground.json"));
            void Map(string caption, float at, float width, float height, TacSimFightMapData of, IReadOnlyList<TacSimMapThing> things, float bar, TacSimMapMore more)
            {
                Caption(board, caption, at, y);
                var map = new TacSimGroundMap(board, TacSimFonts.Base);
                map.LayOut(at, y + 18f, width, height);
                map.Show(of, things, bar, more: more);
            }
            Vector2 own = frame.At.Value, zone = TacSimFightMapData.Middle(frame.Objective.Cell);
            Rect Around(Vector2 middle, float side) => new Rect(middle.x - side / 2f, middle.y - side / 2f, side, side);
            TacSimMapMore More(Rect? view) => new TacSimMapMore
            {
                View = view, Zone = Around(zone, frame.Objective.Side), Ring = (own, frame.SightM.Value, $"sight {frame.SightM} m"),
                Ways = new[] { (own, zone, TacSimPalette.Cyan), (own, frame.Lock.At.Value, TacSimPalette.Red) },
            };
            Map("1 km around the machine, a hold", x, 392f, 400f, ground, Things(frame, ground, "B"), 200f, More(Around(own, 1_000f)));
            Map("The whole ground", x + 408f, 210f, 250f, ground, Things(frame, ground), 1_000f, More(ground.Whole));
            var yard = TacSimFightMapData.Read(ScreenStage.Fixture("cockpit/arena_map.json"));
            Map("Near the end of it", x + 632f, 152f, 190f, yard, new List<TacSimMapThing>(), 200f, new TacSimMapMore { View = Around(new Vector2(100f, 100f), 500f) });
        }

        private static void Marks(RectTransform board, float x, float y)
        {
            Caption(board, "Marks of contacts, as in the list and twice as large. Ground, and ground that is not loaded", x, y);
            var layer = TacSimChartLines.Make(board, "KitFightMarks");
            TacSimBarParts.Place((RectTransform)layer.transform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var lines = new List<TacSimChartLines.Line>();
            int at = 0;
            foreach (TacSimContactSign sign in Enum.GetValues(typeof(TacSimContactSign)))
            {
                if (sign == TacSimContactSign.None) continue;
                float left = x + 10f + at++ * 150f, top = y + 34f;
                TacSimContactMarks.Draw(lines, new Vector2(left, top), sign, TacSimContactMarks.InkOf(sign));
                TacSimContactMarks.Draw(lines, new Vector2(left + 24f, top), sign, TacSimContactMarks.InkOf(sign), 2f * TacSimContactMarks.Radius);
                Word(board, TacSimContactMarks.WordOf(sign), left + 42f, top - 8f);
            }
            layer.Show(lines);
            at = 0;
            foreach (TacSimFightGround ground in Enum.GetValues(typeof(TacSimFightGround)))
            {
                var swatch = TacSimBarParts.Box(board, "Swatch").gameObject.AddComponent<Image>();
                swatch.color = TacSimFightMapData.ToneOf(ground);
                TacSimKitWords.Stand(swatch.rectTransform, x + at % 5 * 150f, y + 66f + at / 5 * 26f, 16f, 16f);
                Word(board, ground == TacSimFightGround.Untold ? "not loaded" : ground.ToString(), x + at % 5 * 150f + 22f, y + 66f + at / 5 * 26f);
                at++;
            }
        }

        // ---- One act that waits for its owner ----------------------------------------------------------------

        private static void Buttons(RectTransform board, float x, float y)
        {
            Caption(board, "Waiting by its owner, and bright at rest, beside the same acts at rest and armed", x, y);
            var desk = new TacSimKitDesk(_ => { }, () => null);
            void Button(float left, TacSimAct act, float width, TacSimKitState? state = null)
            {
                var button = new TacSimKitButton(board, $"Kit_{left}", TacSimFonts.Base, desk, TacSimKitButton.InCard, ownLine: false, half: true, listens: false);
                button.Show(act, width);
                if (state is { } posed) button.Pose(act, posed, timeLeft: 0.6f);
                button.Root.anchoredPosition = new Vector2(x + left, -(y + 18f));
            }
            TacSimAct Fire(float? waits = null) => new TacSimAct { Id = "kit:fire", Label = "Fire", Cap = "Space", Command = "example", Waits = waits };
            Button(0f, Fire(), 120f);
            Button(130f, Fire(0.6f), 120f);
            Button(260f, Fire(), 120f, TacSimKitState.Armed);
            Button(400f, new TacSimAct { Id = "kit:startup", Label = "Startup", Cap = "Z", Command = "example", Kind = TacSimKitKind.Bright }, 120f);
            Button(530f, new TacSimAct { Id = "kit:startup", Label = "Startup", Cap = "Z", Reason = "No.", Kind = TacSimKitKind.Bright }, 120f);
        }
    }
}
#endif
