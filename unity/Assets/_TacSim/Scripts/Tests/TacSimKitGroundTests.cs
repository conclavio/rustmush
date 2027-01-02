using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The slots of a foot, the line over them, the map of the ground with its marks, the chips, and a choice with the diamond of the quest.</summary>
    public sealed class TacSimKitGroundTests
    {
        private GameObject _canvas;
        private RectTransform _board;
        private List<string> _sent;
        private string _why;
        private TacSimKitDesk _desk;

        [SetUp]
        public void Open()
        {
            _canvas = new GameObject("KitGround", typeof(RectTransform), typeof(Canvas));
            _board = (RectTransform)_canvas.transform;
            (_sent, _why) = (new List<string>(), null);
            _desk = new TacSimKitDesk(_sent.Add, () => _why);
        }

        [TearDown]
        public void Close()
        {
            TacSimSecondPress.DropWaiting();
            Object.DestroyImmediate(_canvas);
        }

        // ---- The slots ---------------------------------------------------------------------------------------

        private static TacSimSlot Slot(float share, string id, string second = "25 s", string why = null, string names = null, bool isOfQuest = false, TacSimAct beside = null) => new TacSimSlot
        {
            Share = share, Second = second, Beside = beside, Act = new TacSimAct { Id = id, Label = id, Command = why == null ? $"+{id}" : null, Reason = why, GoesOnce = true, Names = names, IsOfQuest = isOfQuest },
        };

        private (float X, float Width, float Cap, float Name, float Second) PlacesOf(TacSimSlotBar bar, int n)
        {
            var root = bar.Root.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == $"{TacSimSlotBar.SlotName}{n}_Box");
            var button = root.GetComponentInChildren<Button>(true).transform;
            var texts = button.GetComponentsInChildren<Text>(true);
            float cap = ((RectTransform)button.Find("Cap")).offsetMin.x;
            return (root.offsetMin.x, root.sizeDelta.x, cap, texts[0].rectTransform.offsetMin.x, texts[1].rectTransform.offsetMin.x);
        }

        /// <summary>On, off, armed, sent, with a diamond, with another second line: the eye and the hand find each slot where it was.</summary>
        [Test]
        public void NoStateOfASlot_MovesItOrAnotherOne()
        {
            var bar = new TacSimSlotBar(_board, TacSimFonts.Base, _desk);
            TacSimSlot[] Slots(string why = null, string names = null, bool quest = false, string second = "25 s") => new[] { Slot(84f, "scan"), Slot(156f, "mine", second, why, names, quest), Slot(150f, "home") };
            bar.Show(Slots());
            var was = new[] { 1, 2, 3 }.Select(n => PlacesOf(bar, n)).ToArray();
            Assert.AreEqual(TacSimSlotBar.Width, was[2].X + was[2].Width, "they fill the foot");
            void Same(string when) => CollectionAssert.AreEqual(was, new[] { 1, 2, 3 }.Select(n => PlacesOf(bar, n)), when);
            bar.Show(Slots(why: "It waits."));
            Same("off");
            bar.Show(Slots(quest: true));
            Same("of the quest");
            bar.Show(Slots(second: "the drive and 13 s"));
            Same("with other words under it");
            bar.Show(Slots(names: "dumps it"));
            Assert.IsTrue(bar.Press(2));
            Assert.AreEqual(TacSimKitState.Armed, bar.ButtonOf("mine").State);
            Same("armed");
            Assert.IsTrue(bar.Press(2));
            Assert.AreEqual(TacSimKitState.Sent, bar.ButtonOf("mine").State);
            Same("sent");
            CollectionAssert.AreEqual(new[] { "+mine" }, _sent);
        }

        [Test]
        public void AKey_DoesWhatItsSlotDoes_AndNothingWhileThatIsOff()
        {
            var bar = new TacSimSlotBar(_board, TacSimFonts.Base, _desk);
            var quiet = new TacSimAct { Id = "quiet", Label = "quietly", Command = "+quiet", GoesOnce = true };
            bar.Show(new[] { Slot(1f, "scan", beside: quiet), Slot(1f, "mine", why: "It waits.") });
            Assert.IsTrue(bar.Press(1));
            Assert.IsFalse(bar.Press(2) || bar.Press(3) || bar.Press(0));
            CollectionAssert.AreEqual(new[] { "+scan" }, _sent);
            bar.ButtonOf("quiet").Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+scan", "+quiet" }, _sent);
            Assert.AreEqual("1 Sent | 25 s [Sent]\n2 mine | 25 s (off)", bar.Words);
            _why = "The connection was lost.";
            _desk.Forget();
            bar.Show(bar.Slots);
            Assert.IsFalse(bar.Press(1));
            Assert.AreEqual(TacSimKitState.Off, bar.ButtonOf("scan").State);
        }

        [TestCase(1600f, 460f)]
        [TestCase(1920f, 620f)]
        [TestCase(2133f, 726f)]
        public void TheFoot_StandsInTheMiddleBetweenTheColumns(float screen, float left) => Assert.AreEqual(left, TacSimSlotBar.LeftOn(screen));

        [Test]
        public void FewerSlots_TakeTheRestOffTheScreen()
        {
            var bar = new TacSimSlotBar(_board, TacSimFonts.Base, _desk);
            bar.Show(Enumerable.Range(0, 8).Select(n => Slot(1f, $"s{n}")).ToArray());
            bar.Show(new[] { Slot(1f, "one") });
            Assert.AreEqual(1, bar.Root.GetComponentsInChildren<Button>().Count(button => button.gameObject.activeInHierarchy));
            Assert.AreEqual("1 one | 25 s", bar.Words);
        }

        // ---- The line over them -----------------------------------------------------------------------------

        [Test]
        public void TheLine_GrowsUpward_WithTheFirstRowLowest()
        {
            var line = new TacSimGoesOnLine(_board, TacSimFonts.Base, _desk);
            Assert.AreEqual(0f, line.Show(new TacSimGoesOnRow[0]));
            Assert.IsFalse(line.Root.gameObject.activeSelf);
            var run = new TacSimGoesOnRow { Words = "Rig 1: Mining", Time = "2:00 left", Done01 = 0.5f };
            Assert.AreEqual(TacSimGoesOnLine.Least, line.Show(new[] { run }));
            run.Sentence = "It waits.";
            Assert.AreEqual(TacSimGoesOnLine.WithSentence, line.Show(new[] { run }));
            run.Sentence = TacSimGroundWords.RunHolds;
            float two = line.Show(new[] { run });
            Assert.AreEqual(TacSimGoesOnLine.WithSentence + TacSimGoesOnLine.SentenceLine, two);
            var red = new TacSimGoesOnRow { Words = "That hole has changed; look again.", IsRed = true };
            Assert.AreEqual(two + TacSimGoesOnLine.Between + TacSimGoesOnLine.Least, line.Show(new[] { run, red }));
            var rows = line.Root.GetComponentsInChildren<RectTransform>().Where(one => one.name == TacSimGoesOnLine.RowName).ToList();
            Assert.Less(rows[0].offsetMax.y, rows[1].offsetMin.y + 0.5f, "the first is under the second");
            Assert.AreEqual($"Rig 1: Mining | 2:00 left | {TacSimGroundWords.RunHolds}\n! That hole has changed; look again.", line.Words);
            Assert.AreEqual(1, line.Root.GetComponentsInChildren<RectTransform>().Count(one => one.name == TacSimKitAlert.Name), "red has a sign");
        }

        // ---- The marks --------------------------------------------------------------------------------------

        private static string Drawn(TacSimGroundMark mark)
        {
            var lines = new List<TacSimChartLines.Line>();
            TacSimGroundMarks.Draw(lines, Vector2.zero, mark, Color.white);
            return string.Join("; ", lines.Select(line => $"{line.Width:0.0} {line.Dash:0} {string.Join(" ", line.Points.Select(point => $"{point.x:0.0},{point.y:0.0}"))}"));
        }

        /// <summary>Each thing has a shape of its own, a hole adds to it, and worked out is a shape too and no color alone.</summary>
        [Test]
        public void EachMark_IsToldByItsShape()
        {
            var signs = System.Enum.GetValues(typeof(TacSimGroundSign)).Cast<TacSimGroundSign>().Where(sign => sign != TacSimGroundSign.None && sign != TacSimGroundSign.Faint).ToList();
            CollectionAssert.AllItemsAreUnique(signs.Select(sign => Drawn(new TacSimGroundMark(sign))).ToList());
            foreach (var sign in new[] { TacSimGroundSign.Faint, TacSimGroundSign.Strong, TacSimGroundSign.Odd })
            {
                string plain = Drawn(new TacSimGroundMark(sign)), hole = Drawn(new TacSimGroundMark(sign, isHole: true)), none = Drawn(new TacSimGroundMark(sign, isWorkedOut: true));
                StringAssert.StartsWith(plain, hole, "the notch leaves the shape whole");
                StringAssert.StartsWith(plain, none);
                Assert.IsTrue(hole != plain && none != plain && none != hole);
            }
            Assert.AreNotEqual(Drawn(new TacSimGroundMark(TacSimGroundSign.Strong, isHole: true)), Drawn(new TacSimGroundMark(TacSimGroundSign.Faint, isHole: true)));
        }

        [Test]
        public void TheRowsOfTheServer_HaveTheirMarks()
        {
            var trial = TacSimSiteView.Read(TacSimGroundFrames.Trial("ask"));
            (TacSimGroundSign, bool, bool) Of(TacSimSiteView view, string target) { var mark = TacSimGroundMarks.Of(view.RowOf(target)); return (mark.Sign, mark.IsHole, mark.IsWorkedOut); }
            Assert.AreEqual((TacSimGroundSign.Strong, true, false), Of(trial, "N241"));
            Assert.AreEqual((TacSimGroundSign.Strong, false, false), Of(trial, "N195"));
            Assert.AreEqual((TacSimGroundSign.Faint, false, false), Of(trial, "N226"));
            Assert.AreEqual((TacSimGroundSign.Odd, false, false), Of(trial, "M21"));
            var ended = TacSimSiteView.Read(TacSimGroundFrames.Site("ended"));
            Assert.AreEqual((TacSimGroundSign.Pocket, false, true), Of(ended, "M165"));
            Assert.AreEqual((TacSimGroundSign.Field, false, false), Of(ended, "M-SE"));
            Assert.AreEqual((TacSimGroundSign.Crate, TacSimGroundSign.Remains, TacSimGroundSign.Remains),
                (TacSimGroundMarks.Of(new TacSimSiteView.Thing { What = "cargo" }).Sign, TacSimGroundMarks.Of(new TacSimSiteView.Thing { What = "remains" }).Sign, TacSimGroundMarks.Of(new TacSimSiteView.Thing { What = "wreck" }).Sign));
            Assert.AreEqual(TacSimPalette.Amber, TacSimGroundMarks.InkOf(default, isOfQuest: true));
            foreach (TacSimGroundSign sign in System.Enum.GetValues(typeof(TacSimGroundSign))) Assert.AreNotEqual(TacSimPalette.Amber, TacSimGroundMarks.InkOf(new TacSimGroundMark(sign)), "only the step of the quest is amber");
        }

        /// <summary>The tones of the ground are told apart, and a name on any of them can be read.</summary>
        [Test]
        public void TheTonesOfTheGround_AreToldApart()
        {
            var tones = new[] { TacSimPalette.GroundUntold, TacSimPalette.GroundLoose, TacSimPalette.GroundOther, TacSimPalette.GroundRock, TacSimPalette.GroundIce };
            for (int i = 1; i < tones.Length; i++) Assert.GreaterOrEqual(TacSimPalette.Contrast(tones[i], tones[i - 1]), 1.3f, $"{i}");
            foreach (var tone in tones) Assert.GreaterOrEqual(TacSimPalette.Contrast(TacSimPalette.Text, tone), 4.5f);
            Assert.GreaterOrEqual(TacSimPalette.Contrast(TacSimPalette.GroundUntoldDot, TacSimPalette.GroundUntold), 1.3f, "ground that nobody told has a dot");
            Assert.AreNotEqual(TacSimPalette.GroundShut, TacSimPalette.GroundUntold);
        }

        // ---- The map -----------------------------------------------------------------------------------------

        private TacSimGroundMap Map(JsonNode frame, List<TacSimMapThing> things, string pointed = null, float width = 420f, float height = 357f)
        {
            var map = new TacSimGroundMap(_board, TacSimFonts.Base);
            map.LayOut(0f, 0f, width, height);
            map.Show(TacSimGroundMapData.Read(frame), things, 100f, pointed);
            return map;
        }

        /// <summary>A press gives the cell of its place in both views, at both sizes of a site, and the place of a cell is under the press.</summary>
        [Test]
        public void APress_GivesTheCellOfItsPlace()
        {
            foreach (var (frame, rig) in new[]
            {
                (TacSimGroundFrames.Site("rest"), (X: 18, Y: 22)), (TacSimGroundFrames.Site("whole"), (X: 18, Y: 22)), (TacSimGroundFrames.Of512("drive"), (X: 256, Y: 252)), (TacSimGroundFrames.Of512("site"), (X: 256, Y: 252)),
            })
            {
                var map = Map(frame, new List<TacSimMapThing>());
                (int X, int Y) pressed = default;
                map.OnCell += (x, y) => pressed = (x, y);
                map.Press(map.PlaceOf(TacSimGroundMapData.OfSiteCell(rig.X, rig.Y)));
                Assert.AreEqual(rig, pressed);
                map.Press(new Vector2(0f, map.Picture.sizeDelta.y - 0.01f));
                Assert.AreEqual((map.Data.X0, map.Data.Y0), pressed, "the lower left corner is the south-west");
                Assert.AreEqual(map.Picture.sizeDelta.x, map.Picture.sizeDelta.y, "a cell is as wide as it is high");
            }
        }

        /// <summary>No name lies on the rig, on another mark, on another name or on the bar. Only what has to keep its name may, when there is no side.</summary>
        [Test]
        public void ANameLiesOnNothing()
        {
            foreach (var frame in new[] { TacSimGroundFrames.Trial("ask"), TacSimGroundFrames.Site("rest"), TacSimGroundFrames.Site("whole"), TacSimGroundFrames.Of512("drive"), TacSimGroundFrames.Of512("site") })
                foreach (float height in new[] { 357f, 221f })
                {
                    var things = KitGroundBoard.Things(frame, "N195");
                    var map = Map(frame, things, height: height);
                    Assert.IsTrue(map.Names.Count > 0);
                    var inside = new Rect(Vector2.zero, map.Picture.sizeDelta);
                    foreach (var name in map.Names)
                    {
                        Assert.IsTrue(inside.Contains(name.Box.min) && inside.xMax >= name.Box.xMax && inside.yMax >= name.Box.yMax, name.Mark.Name);
                        foreach (var other in map.Names.Where(other => other != name)) Assert.IsFalse(name.Box.Overlaps(other.Box), $"{name.Mark.Name} and {other.Mark.Name}");
                        Assert.IsFalse(name.Box.Overlaps(map.Bar), $"{name.Mark.Name} on the bar");
                        if (name.Mark.Keeps) continue;
                        foreach (var mark in map.Marks.Where(mark => mark != name.Mark && mark.Reach > 0f))
                            Assert.IsFalse(name.Box.Contains(mark.At), $"{name.Mark.Name} on {mark.Key}");
                    }
                }
        }

        [Test]
        public void WhatLiesOutside_StandsAtTheEdgeWithItsName_OrNotAtAll()
        {
            var frame = TacSimGroundFrames.Site("rest");
            var ship = new TacSimMapThing { Key = "ship", Meters = new Vector2(1_320f, 1_320f), Mark = new TacSimGroundMark(TacSimGroundSign.Ship), Name = "ship", Keeps = true };
            var pit = new TacSimMapThing { Key = "pit", Meters = new Vector2(2_000f, 185f), Mark = new TacSimGroundMark(TacSimGroundSign.Pit), StaysAtEdge = false };
            var map = Map(frame, new List<TacSimMapThing> { ship, pit });
            var mark = map.Marks.Single();
            float side = map.Picture.sizeDelta.x;
            Assert.AreEqual("ship", mark.Key);
            Assert.IsTrue(mark.At.x > side - 20f && mark.At.x < side || mark.At.y < 20f && mark.At.y > 0f, $"{mark.At} of {side}");
            Assert.AreEqual("ship", map.Words);
        }

        /// <summary>The machine of the player points where it heads, and goes on between two frames without a new picture.</summary>
        [Test]
        public void TheOwnArrow_TurnsAndGoesOn()
        {
            var rig = new TacSimMapThing { Key = "rig", Meters = TacSimGroundMapData.OfSiteCell(18, 22), Heading = 90f };
            var map = Map(TacSimGroundFrames.Site("rest"), new List<TacSimMapThing> { rig });
            Assert.IsTrue(map.HasOwn);
            var arrow = map.Picture.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == "GroundMapOwn");
            Assert.AreEqual(0f, Quaternion.Angle(Quaternion.Euler(0f, 0f, -90f), arrow.localRotation), 0.1f, "90 degrees is east, and the picture turns the other way");
            var was = map.OwnPlace;
            int painted = map.Painted;
            map.Turn(TacSimGroundMapData.OfSiteCell(20, 22), 90f);
            Assert.AreEqual(2f * map.Picture.sizeDelta.x / 28f, map.OwnPlace.x - was.x, 0.1f, "two cells to the east");
            Assert.AreEqual(was.y, map.OwnPlace.y, 0.1f);
            map.Show(map.Data, new List<TacSimMapThing>(), 100f);
            Assert.IsFalse(map.HasOwn);
            map.Show(TacSimGroundMapData.Read(TacSimGroundFrames.Site("run")), new List<TacSimMapThing>(), 100f);
            Assert.AreEqual(painted, map.Painted, "the same ground");
            map.Show(TacSimGroundMapData.Read(TacSimGroundFrames.Site("whole")), new List<TacSimMapThing>(), 500f);
            Assert.AreEqual(painted + 1, map.Painted);
            Assert.AreEqual(map.Picture.sizeDelta.x * 500f / 2_560f, map.BarLength, 1f);
        }

        /// <summary>A field is drawn in its real size. When its middle lies outside, its name stands in the part that can be seen.</summary>
        [Test]
        public void AField_HasItsRealSize()
        {
            var frame = TacSimGroundFrames.Site("whole");
            var field = new TacSimMapThing { Key = "N-NE", Meters = TacSimGroundMapData.OfSiteCell(112, 48), Square = 320f, Name = "N-NE" };
            var map = Map(frame, new List<TacSimMapThing> { field });
            var square = map.Picture.GetComponentsInChildren<TacSimChartLines>(true)[0].Lines.Single();
            Assert.AreEqual(map.Picture.sizeDelta.x / 8f, square.Points[1].x - square.Points[0].x, 0.1f, "320 of 2,560 m");
            Assert.Greater(square.Dash, 0f);
            var near = Map(TacSimGroundFrames.Site("rest"), new List<TacSimMapThing> { new TacSimMapThing { Key = "M-SE", Meters = new Vector2(400f, 160f), Square = 320f, Name = "M-SE" } });
            Assert.AreEqual("M-SE", near.Words);
            Assert.AreEqual(near.PlaceOf(new Vector2(280f, 200f)).x, near.Marks.Single().At.x, 0.5f, "from 240 m to the edge at 320 m");
        }

        /// <summary>The pointer on a mark says which thing that is, and the ground under it only where somebody told it.</summary>
        [Test]
        public void ThePointer_TellsTheThingAndTheCell()
        {
            var frame = TacSimGroundFrames.Trial("ask");
            var map = Map(frame, KitGroundBoard.Things(frame));
            (string Thing, (int, int)? Cell) seen = default;
            map.OnThing += key => seen.Thing = key;
            map.OnOver += cell => seen.Cell = cell;
            map.Hover(map.PlaceOf(TacSimGroundMapData.OfSiteCell(74, 14)));
            Assert.AreEqual(("N195", ((int, int)?)(74, 14)), seen);
            Assert.AreEqual(TacSimGroundClass.Untold, map.Data.GroundOfSiteCell(74, 14));
            map.Hover(null);
            Assert.AreEqual(((string)null, ((int, int)?)null), seen);
            map.Show(null, new List<TacSimMapThing>(), 100f);
            map.Press(Vector2.zero);
            Assert.IsFalse(map.Picture.gameObject.activeSelf, "no ground yet");
        }

        // ---- Chips and choices ------------------------------------------------------------------------------

        [Test]
        public void AChip_SaysItsChargeInWords_AndAnUnknownOneHasAnEmptyTrack()
        {
            int pressed = 0;
            var chip = new TacSimRigChip(_board, "Chip", TacSimFonts.Base, () => pressed++);
            bool Fills() => chip.Root.GetComponentsInChildren<RectTransform>().Any(one => one.name == TacSimRigChip.FillName);
            chip.Show("Rig 2", new TacSimGroundWords.Said("full, waits", true), 22, false, false, TacSimRigChip.Width);
            Assert.AreEqual(("Rig 2 ! | full, waits | ! 22% low", true, true), (chip.Says, Fills(), chip.CanPress));
            chip.Show("Rig 2", new TacSimGroundWords.Said("out"), null, false, false, TacSimRigChip.Width);
            Assert.AreEqual(("Rig 2 | out | charge unknown", false), (chip.Says, Fills()));
            StringAssert.DoesNotContain("0%", chip.Says);
            chip.Press();
            Assert.AreEqual(1, pressed);
            chip.Show("Rig 2", new TacSimGroundWords.Said("out"), 90, true, false, TacSimRigChip.Whole);
            Assert.IsFalse(chip.CanPress, "it is picked already");
        }

        /// <summary>The diamond takes its room in every state, so a pick moves nothing.</summary>
        [Test]
        public void AChoiceOfTheQuest_HasItsDiamond_AndIsAsWidePickedOrNot()
        {
            float Wide(bool isOfQuest, string on)
            {
                var pills = new TacSimKitPills(_board, "Pills", TacSimFonts.Base, null);
                pills.Show(new[] { new TacSimKitChoice("carbon", "Carbon", isOfQuest: isOfQuest) }, on);
                float wide = pills.LayOut(0f, 0f);
                Assert.AreEqual(isOfQuest ? 1 : 0, pills.Root.GetComponentsInChildren<Image>().Count(image => image.name == TacSimKitChoices.DiamondName));
                return wide;
            }
            Assert.AreEqual(Wide(false, null) + TacSimKitChoices.Diamond + TacSimKitChoices.DiamondGap, Wide(true, null));
            Assert.AreEqual(Wide(true, null), Wide(true, "carbon"));
            var tabs = new TacSimKitSegments(_board, "Tabs", TacSimFonts.Base, null, shares: true);
            TacSimKitChoice[] Ores(bool quest) => new[] { new TacSimKitChoice("metals", "Metals"), new TacSimKitChoice("carbon", "Carbon", isOfQuest: quest) };
            tabs.Show(Ores(true), "metals");
            tabs.LayOut(0f, 0f, 340f);
            Assert.AreEqual(1, tabs.Root.GetComponentsInChildren<Image>().Count(image => image.name == TacSimKitChoices.DiamondName));
            tabs.Show(Ores(false), "metals");
            tabs.LayOut(0f, 0f, 340f);
            Assert.AreEqual(0, tabs.Root.GetComponentsInChildren<Image>().Count(image => image.name == TacSimKitChoices.DiamondName));
        }
    }
}
