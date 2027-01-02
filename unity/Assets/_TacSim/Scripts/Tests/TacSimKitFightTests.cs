using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>The parts of the kit that a fight brought.</summary>
    public sealed class TacSimKitFightTests
    {
        private GameObject _root;
        private Transform _board;
        private readonly List<string> _sent = new List<string>();
        private TacSimKitDesk _desk;

        [SetUp]
        public void SetUp()
        {
            Time.unscaledTime = 100f;
            _root = new GameObject("Board", typeof(RectTransform));
            _board = _root.transform;
            _sent.Clear();
            _desk = new TacSimKitDesk(_sent.Add, () => null);
        }

        [TearDown]
        public void TearDown()
        {
            Time.unscaledTime = 0f;
            TacSimSecondPress.DropWaiting();
            Object.DestroyImmediate(_root);
        }

        private TacSimKitButton Button() => new TacSimKitButton(_board, "One", TacSimFonts.Base, _desk, ownLine: false, listens: false);
        private static TacSimAct Act(string id, string command = null, string names = null) => new TacSimAct { Id = id, Label = id, Command = command ?? id, Names = names, Cap = "G" };

        [Test]
        public void AnActThatItsOwnerCountsLooksArmedAndGoesWithOnePress()
        {
            var act = Act("fire");
            act.Waits = 0.5f;
            var button = Button();
            button.Show(act, 200f);
            Assert.AreEqual((TacSimKitState.Armed, "Confirm", string.Empty), (button.State, button.Says, button.Line), "its owner says what the press does");
            Assert.IsFalse(button.Button.transform.Find("Cap") is { } cap && cap.gameObject.activeSelf, "its key goes");
            button.Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "fire" }, _sent, "the desk asks nothing of its own");
            Assert.IsFalse(act.ReadsAs(Act("fire")));
            var later = act.Copy();
            later.Waits = 0.4f;
            Assert.IsTrue(act.ReadsAs(later), "the time runs by itself");
        }

        [Test]
        public void WithoutAConnectionAWaitIsOff()
        {
            var act = Act("fire");
            act.Waits = 0.5f;
            var button = new TacSimKitButton(_board, "Two", TacSimFonts.Base, new TacSimKitDesk(_sent.Add, () => "The connection was lost."), ownLine: false, listens: false);
            button.Show(act, 200f);
            Assert.AreEqual(TacSimKitState.Off, button.State);
        }

        [Test]
        public void TheBrightOneIsFilledAtRestAndHasNoWait()
        {
            var (skin, words, dashed) = TacSimKitLook.Of(TacSimKitKind.Bright, TacSimKitState.Rest, false, false);
            Assert.AreEqual((TacSimPalette.Text, TacSimPalette.OnLight, false), (skin.Fill, words, dashed));
            Assert.AreNotEqual(skin.Fill, TacSimKitLook.Of(TacSimKitKind.Bright, TacSimKitState.Off, false, false).Skin.Fill);
        }

        /// <summary>The first press of an act that asks holds every other act of a list for half a second. In a fight nothing moves, and no shot is lost.</summary>
        [Test]
        public void ADeskWhoseRowsStandHoldsNothingBack([Values] bool stands)
        {
            _desk.RowsStand = stands;
            _desk.Press(Act("exit", names: "the match ends."));
            Assert.IsTrue(_desk.IsArmed(Act("exit", names: "the match ends.")));
            Time.unscaledTime = 100.1f;
            _desk.Press(Act("fire"));
            CollectionAssert.AreEqual(stands ? new[] { "fire" } : new string[0], _sent);
            _desk.RowsMoved();
            Assert.AreEqual(!stands, _desk.IsHeld);
        }

        [Test]
        public void EightSlotsStandInTheWidthOfSix()
        {
            var bar = new TacSimSlotBar(_board, TacSimFonts.Base, _desk, isTight: true);
            bar.Show(Enumerable.Range(0, 8).Select(i => KitFightBoard.Slot(i, $"s{i}", "ready")).ToArray());
            var boxes = bar.Root.GetComponentsInChildren<RectTransform>().Where(one => one.name.EndsWith("_Box")).ToList();
            Assert.AreEqual(8, boxes.Count);
            Assert.AreEqual(TacSimSlotBar.Width, boxes.Max(one => one.offsetMax.x), 0.5f);
            for (int i = 1; i < 8; i++) Assert.AreEqual(TacSimSlotBar.TightGap, boxes[i].offsetMin.x - boxes[i - 1].offsetMax.x, 0.5f);
            Assert.AreEqual(12, bar.ButtonOf("kit:s0").Button.GetComponentInChildren<UnityEngine.UI.Text>().fontSize);
            Assert.AreEqual(13, Six().ButtonOf("kit:s0").Button.GetComponentInChildren<UnityEngine.UI.Text>().fontSize, "six are as they were");
        }

        private TacSimSlotBar Six()
        {
            var bar = new TacSimSlotBar(_board, TacSimFonts.Base, _desk);
            bar.Show(Enumerable.Range(0, 6).Select(i => KitFightBoard.Slot(i, $"s{i}", "ready")).ToArray());
            return bar;
        }

        [Test]
        public void AGunThatFiredHasABrightLineForAMoment()
        {
            var bar = Six();
            bar.Flash("kit:s1");
            Assert.IsTrue(bar.ButtonOf("kit:s1").IsBright);
            Assert.IsFalse(bar.ButtonOf("kit:s0").IsBright);
            Assert.AreEqual(TacSimKitState.Rest, bar.ButtonOf("kit:s1").State, "a filled one would wait for a press");
            Time.unscaledTime = 100.3f;
            Assert.IsFalse(bar.ButtonOf("kit:s1").IsBright);
            bar.Flash("nobody");
        }

        [Test]
        public void TheLineSaysHowMuchMoreThereIsAndKeepsToItsWidth()
        {
            var line = new TacSimGoesOnLine(_board, TacSimFonts.Base, _desk);
            line.Show(new[] { new TacSimGoesOnRow { Words = "Too hot for the laser", IsRed = true, More = "2 more", MoreSays = "a\nb", Act = Act("Hold fire") } }, 400f);
            Assert.AreEqual(400f, line.Root.sizeDelta.x);
            Assert.AreEqual("! Too hot for the laser | 2 more | Hold fire", line.Words);
            Assert.IsTrue(line.Root.GetComponentsInChildren<UnityEngine.UI.Text>().Where(one => one.gameObject.activeInHierarchy).All(one => one.rectTransform.offsetMax.x <= 400f));
            line.Show(new[] { new TacSimGoesOnRow { Words = "Rig 1" } });
            Assert.AreEqual(TacSimGoesOnLine.Width, line.Root.sizeDelta.x);
            Assert.AreEqual("Rig 1", line.Words);
        }

        // ---- The map -----------------------------------------------------------------------------------------

        private TacSimGroundMap Map(TacSimFightMapData ground, TacSimMapMore more, params TacSimMapThing[] things)
        {
            var map = new TacSimGroundMap(_board, TacSimFonts.Base);
            map.LayOut(0f, 0f, 420f, 357f);
            map.Show(ground, things, 200f, more: more);
            return map;
        }

        [Test]
        public void AWindowOfTheGroundGoesAlongAndIsNotPaintedAgain()
        {
            var ground = TacSimFightMapDataTests.Ground;
            var map = Map(ground, new TacSimMapMore { View = new Rect(700f, 400f, 1_000f, 1_000f) });
            Assert.AreEqual(1, map.Painted);
            Vector2 middle = new Vector2(1_295f, 975f), at = map.PlaceOf(middle);
            Assert.Less(Vector2.Distance(middle, map.MetersAt(at)), 0.01f);
            (int, int)? pressed = null;
            map.OnCell += (x, y) => pressed = (x, y);
            map.Press(at);
            Assert.AreEqual((129, 97), pressed);
            map.Show(TacSimFightMapDataTests.Ground, Array.Empty<TacSimMapThing>(), 200f, more: new TacSimMapMore { View = new Rect(800f, 400f, 1_000f, 1_000f) });
            Assert.AreEqual(1, map.Painted, "the machine drove, and the ground is the same");
            Assert.AreEqual(new Rect(800f, 400f, 1_000f, 1_000f), map.View);
            Assert.AreEqual(100f / 1_000f * map.Picture.sizeDelta.x, at.x - map.PlaceOf(middle).x, 0.01f);
        }

        [Test]
        public void APressOnAMarkIsForTheMarkAndOneBesideItForTheGround()
        {
            var map = Map(TacSimFightMapDataTests.Ground, null, new TacSimMapThing { Key = "ba", Meters = new Vector2(1_300f, 1_300f), Contact = TacSimContactSign.Hostile, Name = "BA", Keeps = true },
                new TacSimMapThing { Key = "B", Meters = new Vector2(600f, 600f), Pill = "B" });
            var (things, cells) = (new List<string>(), 0);
            map.OnCell += (_, _) => cells++;
            map.PressThing = key =>
            {
                things.Add(key);
                return key != "B";
            };
            map.Press(map.PlaceOf(new Vector2(1_300f, 1_300f)));
            map.Press(map.PlaceOf(new Vector2(600f, 600f)));
            map.Press(map.PlaceOf(new Vector2(2_000f, 300f)));
            CollectionAssert.AreEqual(new[] { "ba", "B" }, things);
            Assert.AreEqual(2, cells, "the owner did not take the press on B");
        }

        [Test]
        public void WhatLiesOutsideStandsAtTheEdgeWithItsDistance()
        {
            var view = new TacSimMapMore { View = new Rect(0f, 0f, 500f, 500f) };
            var map = Map(TacSimFightMapDataTests.Ground, view, new TacSimMapThing { Key = "ba", Meters = new Vector2(900f, 250f), Contact = TacSimContactSign.Hostile, Name = "BA", NameAtEdge = "BA · 650 m", Keeps = true });
            Assert.AreEqual("BA · 650 m", map.Words);
            map.Show(TacSimFightMapDataTests.Ground, new[] { new TacSimMapThing { Key = "ba", Meters = new Vector2(400f, 250f), Contact = TacSimContactSign.Hostile, Name = "BA", NameAtEdge = "BA · 650 m", Keeps = true } }, 200f, more: view);
            Assert.AreEqual("BA", map.Words);
        }

        [Test]
        public void EachKindOfGroundIsToldFromEveryOther()
        {
            var tones = ((TacSimFightGround[])Enum.GetValues(typeof(TacSimFightGround))).ToDictionary(one => one, TacSimFightMapData.ToneOf);
            float Apart(Color a, Color b) => Mathf.Max(Mathf.Abs((a.r - a.b) - (b.r - b.b)), Mathf.Abs((a.g - a.b) - (b.g - b.b)));
            foreach (var one in tones)
            {
                // What is not loaded has stripes, and no other ground has.
                foreach (var other in tones.Where(other => one.Key != TacSimFightGround.Untold && other.Key > one.Key))
                    Assert.IsTrue(TacSimPalette.Contrast(one.Value, other.Value) >= 1.3f || Apart(one.Value, other.Value) >= 0.06f, $"{one.Key} and {other.Key}: {TacSimPalette.Contrast(one.Value, other.Value)}, {Apart(one.Value, other.Value)}");
                Assert.GreaterOrEqual(TacSimPalette.Contrast(TacSimPalette.Text, one.Value), 3f, $"a name on {one.Key}");
                foreach (var state in new[] { TacSimPalette.Red, TacSimPalette.Green, TacSimPalette.Amber }) Assert.GreaterOrEqual(TacSimPalette.Contrast(state, one.Value), 1.8f, $"{one.Key} beside a color of a state");
            }
        }

        [Test]
        public void HillsAreLitFromTheNorthWest()
        {
            string Relief(int[] cm) => TacSimTerrainDecoder.EncodeZigzagLeb128DeltaElevCm(cm);
            // A slope that falls toward the east: its cells are in the shade.
            TacSimFightMapData Slope(int way) => TacSimFightMapData.Read(JsonNode.Parse($@"{{ ""match"": 1, ""width"": 5, ""height"": 5, ""legend"": [["","", ""ground""]], ""rows"": [{string.Join(",", Enumerable.Repeat(@"[["","", 5]]", 5))}],
                ""elev"": {{ ""data"": ""{Relief(Enumerable.Range(0, 25).Select(i => way * (i % 5) * 300 + 2_000).ToArray())}"", ""unit_cm"": 1 }} }}"));
            float Light(int way) => ((ITacSimMapGround)Slope(way)).ColorOf(2, 2, 0, 0).g;
            Assert.Greater(Light(1), Light(0));
            Assert.Less(Light(-1), Light(0));
        }

        // ---- Marks, pills, steps and chips -------------------------------------------------------------------

        [Test]
        public void EachContactHasAShapeOfItsOwnAndNoneIsAmber()
        {
            string Shape(TacSimContactSign sign)
            {
                var lines = new List<TacSimChartLines.Line>();
                TacSimContactMarks.Draw(lines, Vector2.zero, sign, Color.white);
                return string.Join("|", lines.Select(line => $"{line.Width}/{line.Dash}:{string.Join(",", line.Points)}"));
            }
            var signs = ((TacSimContactSign[])Enum.GetValues(typeof(TacSimContactSign))).Where(sign => sign != TacSimContactSign.None).ToList();
            CollectionAssert.AllItemsAreUnique(signs.Select(Shape));
            CollectionAssert.AllItemsAreUnique(signs.Select(TacSimContactMarks.WordOf));
            Assert.IsTrue(signs.All(sign => !TacSimContactMarks.InkOf(sign).Equals(TacSimPalette.Amber)));
            CollectionAssert.AreEqual(new[] { TacSimContactSign.Hostile }, signs.Where(sign => TacSimContactMarks.InkOf(sign).Equals(TacSimPalette.Red)));
            var frame = TacSimContactsTests.Frame("BA", TacSimContactsTests.Row("BW", "hostile", 15, @", ""reads_dead"": true"), TacSimContactsTests.Row("RB", "own", 20));
            CollectionAssert.AreEqual(new[] { TacSimContactSign.Wreck, TacSimContactSign.Friend }, frame.Contacts.Select(TacSimContactMarks.Of));
        }

        [Test]
        public void APillSendsItsActAndIsLitWhileTheMachineDrivesThere()
        {
            var pill = new TacSimKitPlacePill(_board, TacSimFonts.Base, _desk, "B");
            pill.Show(new TacSimAct { Id = "fight:to:B", Label = "B", Command = "drive B" }, true);
            Assert.AreEqual("B (drives there)", pill.Says);
            pill.Press();
            CollectionAssert.AreEqual(new[] { "drive B" }, _sent);
            pill.Show(new TacSimAct { Id = "fight:to:B", Label = "B", Reason = "Power is off." }, false);
            Assert.AreEqual("B (off)", pill.Says);
            pill.Press();
            Assert.AreEqual(1, _sent.Count);
        }

        [Test]
        public void StepsNeverClaimMoreThanThree()
        {
            var steps = new TacSimKitSteps(_board);
            foreach (var (told, left) in new[] { (3, 3), (0, 0), (9, 3), (-1, 0) })
            {
                steps.Show(told);
                Assert.AreEqual(left, steps.Left);
            }
        }

        [Test]
        public void AChipIsCutAndSaysSoAndOneThatCannotOrderIsNoButton()
        {
            int presses = 0;
            var chip = new TacSimSquadChip(_board, TacSimFonts.Base, "2", () => presses++);
            chip.Show("RT", "Alexandria Montgomery", true, false, 121f);
            Assert.IsTrue(chip.IsCut);
            Assert.AreEqual("RT Alexandria Montgomery (picked)", chip.Says, "the whole name for who reads it");
            chip.Press();
            chip.Show("RT", "you", false, true, 121f);
            Assert.IsFalse(chip.IsCut);
            Assert.IsFalse(chip.Root.GetComponent<UnityEngine.UI.Button>().interactable);
            Assert.AreEqual(1, presses);
        }
    }
}
