using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;
using Part = TacSim.World.TacSimFlight.Part;
using Time = TacSim.Time;

namespace TacSim.Tests
{
    /// <summary>The parts of the kit that the quiet helm brought.</summary>
    [TestFixture]
    internal sealed class TacSimKitHelmTests
    {
        private GameObject _root;

        [SetUp]
        public void SetUp() => _root = new GameObject("KitHelm", typeof(RectTransform));

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            Object.DestroyImmediate(_root);
        }

        private static Rect PlaceOf(RectTransform one) => Rect.MinMaxRect(one.offsetMin.x, one.offsetMin.y, one.offsetMax.x, one.offsetMax.y);
        private static RectTransform Part_(Component on, string name) => on.GetComponentsInChildren<RectTransform>(true).SingleOrDefault(one => one.name == name);
        private static bool IsThere(Component on, string name) => Part_(on, name) is { } part && part.gameObject.activeSelf;

        // ---- The key and the diamond in a button -------------------------------------------------------------------

        private static readonly TacSimKitState[] States = { TacSimKitState.Rest, TacSimKitState.Armed, TacSimKitState.Sent, TacSimKitState.Off, TacSimKitState.Unknown };

        [TestCase(TacSimKitKind.Normal, false)]
        [TestCase(TacSimKitKind.Destructive, false)]
        [TestCase(TacSimKitKind.Leads, false)]
        [TestCase(TacSimKitKind.Quest, true)]
        public void TheKeyKeepsItsPlace_AndNoButtonChangesItsWidth(TacSimKitKind kind, bool fills)
        {
            var desk = new TacSimKitDesk(_ => { }, () => null);
            var button = new TacSimKitButton(_root.transform, "One", null, desk, ownLine: false) { Fills = fills };
            var act = new TacSimAct { Id = "one", Label = "Decouple from the lane", Command = "+x", Names = "ends it", Cap = "U", IsOfQuest = true, Kind = kind };
            float width = button.WidthFor(act);
            var seen = new HashSet<(Rect, Rect, float)>();
            foreach (var state in States)
            {
                button.Pose(act, state, timeLeft: 0.5f);
                button.LayOut(width);
                var cap = Part_(button.Button, "Cap");
                seen.Add((PlaceOf(cap), PlaceOf(Part_(button.Button, TacSimKitButton.DiamondName)), ((RectTransform)button.Button.transform).sizeDelta.x));
                bool isLive = state == TacSimKitState.Rest || state == TacSimKitState.Armed;
                Assert.AreEqual(isLive ? TacSimPalette.Text : TacSimPalette.TextOff, cap.GetComponentInChildren<Text>().color, $"{state}");
            }
            // A button that does not fill its place is as wide as its words, so only the lead stays.
            Assert.AreEqual(1, seen.Select(one => (one.Item1, one.Item2)).Distinct().Count());
            if (fills) Assert.AreEqual(1, seen.Count);
            var key = seen.First().Item1;
            Assert.AreEqual(new Vector2(22f, 22f), key.size);
            Assert.AreEqual(key.xMax + 6f, seen.First().Item2.xMin, 0.01f);
            Assert.AreEqual(new Vector2(10f, 10f), seen.First().Item2.size);
        }

        [Test]
        public void TheWidth_CountsTheKeyAndTheDiamond()
        {
            var desk = new TacSimKitDesk(_ => { }, () => null);
            var button = new TacSimKitButton(_root.transform, "One", null, desk);
            TacSimAct Act(string cap, bool quest) => new TacSimAct { Id = "one", Label = "Decouple", Command = "+x", Cap = cap, IsOfQuest = quest };
            float plain = button.WidthFor(Act(null, false));
            Assert.AreEqual(plain + 28f, button.WidthFor(Act("U", false)));
            Assert.AreEqual(plain + 16f, button.WidthFor(Act(null, true)));
            Assert.AreEqual(plain + 44f, button.WidthFor(Act("U", true)));
            button.Show(Act("U", true), 400f);
            Assert.AreEqual(plain + 44f, button.PreferredWidth);
            button.Show(Act(null, false), 400f);
            Assert.AreEqual((plain, false, false), (button.PreferredWidth, IsThere(button.Button, "Cap"), IsThere(button.Button, TacSimKitButton.DiamondName)));
        }

        /// <summary>A button that reads the same is not written again, so what is new here has to count.</summary>
        [Test]
        public void ADeskWritesAButtonAgain_WhenItsKeyOrItsDiamondComes()
        {
            TacSimAct Act() => new TacSimAct { Id = "one", Label = "Depart", Command = "+x" };
            Assert.IsTrue(Act().ReadsAs(Act()));
            foreach (var change in new System.Action<TacSimAct>[] { act => act.Cap = "1", act => act.IsKeyOff = true, act => act.IsOfQuest = true })
            {
                var other = Act();
                change(other);
                Assert.IsFalse(Act().ReadsAs(other));
            }
        }

        [Test]
        public void TheDiamondIsAmberOnAnOutline_AndDarkOnAFill()
        {
            var desk = new TacSimKitDesk(_ => { }, () => null);
            var button = new TacSimKitButton(_root.transform, "One", null, desk);
            Color Diamond(TacSimKitKind kind, TacSimKitState state)
            {
                button.Pose(new TacSimAct { Label = "Depart", Command = "+x", Names = "goes", Kind = kind, IsOfQuest = true }, state, timeLeft: 0.5f);
                return Part_(button.Button, TacSimKitButton.DiamondName).GetComponent<Image>().color;
            }
            Assert.AreEqual(TacSimPalette.Amber, Diamond(TacSimKitKind.Normal, TacSimKitState.Rest));
            Assert.AreEqual(TacSimPalette.OnLight, Diamond(TacSimKitKind.Normal, TacSimKitState.Armed));
            Assert.AreEqual(TacSimPalette.TextOff, Diamond(TacSimKitKind.Normal, TacSimKitState.Off));
            Assert.AreEqual(TacSimPalette.OnAmber, Diamond(TacSimKitKind.Quest, TacSimKitState.Rest));
        }

        [Test]
        public void OneThatLeads_HasAThickBrightLine_AndNoFill_AndWaitsAsEveryOther()
        {
            var (skin, words, dashed) = TacSimKitLook.Of(TacSimKitKind.Leads, TacSimKitState.Rest, false, false);
            Assert.AreEqual((TacSimPalette.Text, 2f, 0f, TacSimPalette.Text, false), (skin.Ring, skin.Line, skin.Fill.a, words, dashed));
            foreach (var state in States.Skip(1))
                Assert.AreEqual(TacSimKitLook.Of(TacSimKitKind.Normal, state, false, false), TacSimKitLook.Of(TacSimKitKind.Leads, state, false, false), $"{state}");
            Assert.IsFalse(new TacSimSkin(Color.white, Color.white).Equals(new TacSimSkin(Color.white, Color.white, 2f)), "or a button would keep its thin line");
        }

        [TestCase(1f, 1, 2)]
        [TestCase(1.25f, 1, 3)]
        [TestCase(1.5f, 1, 3)]
        [TestCase(2f, 2, 4)]
        public void ItsLineIsWiderThanTheOthers_OnEveryScreen(float scale, int thin, int thick) =>
            Assert.AreEqual((thin, thick), (TacSimChrome.LineWidth(scale, 0f), TacSimChrome.LineWidth(scale, TacSimKitLook.LeadsLine)));

        // ---- Work, figures and a flight ------------------------------------------------------------------------------

        [Test]
        public void ARowOfWork_FillsItsLine_AndNeverCutsTheTime()
        {
            var row = new TacSimKitWork(_root.transform, null);
            Assert.AreEqual(30f, row.Show("Rig 1: Mining ice ore, cycle 1 of 4", "1:14 left", 0.25f, 400f));
            Assert.AreEqual("Rig 1: Mining ice ore, cycle 1 of 4 1:14 left", row.Says);
            Assert.AreEqual(100f, PlaceOf(Part_(row.Root, TacSimKitWork.DoneName)).width);
            row.Show("Rig 1: Mining ice ore, cycle 1 of 4", "1:14 left", 0.25f, 200f);
            StringAssert.EndsWith("… 1:14 left", row.Says);
            row.Show("Rig 1: Sounding", null, null, 400f);
            Assert.AreEqual(("Rig 1: Sounding", false), (row.Says, IsThere(row.Root, TacSimKitWork.DoneName)));
            Assert.AreEqual((0f, false), (row.Show(null, null, null, 400f), row.Root.gameObject.activeSelf));
        }

        [Test]
        public void AFigure_HasABarOnlyWithAShare_AndIsNotThereWithoutAValue()
        {
            var gauge = new TacSimKitGauge(_root.transform, null);
            Assert.AreEqual(44f, gauge.Show("Hull", "91%", 0.91f, TacSimKitTone.Plain, false, 100f));
            Assert.AreEqual(("Hull 91%", 91f), (gauge.Says, PlaceOf(Part_(gauge.Root, TacSimKitGauge.FillName)).width));
            gauge.Show("Heat", "0%", 0f, TacSimKitTone.Plain, false, 100f);
            Assert.AreEqual((true, false), (IsThere(gauge.Root, TacSimKitGauge.TrackName), IsThere(gauge.Root, TacSimKitGauge.FillName)));
            Assert.AreEqual(44f, gauge.Show("Decoys", "4", null, TacSimKitTone.Plain, false, 100f), "so that the figures of a row stand on one line");
            Assert.IsFalse(IsThere(gauge.Root, TacSimKitGauge.TrackName));
            gauge.Show("Hull", "12%", 0.12f, TacSimKitTone.Bad, false, 100f);
            Assert.AreEqual(TacSimPalette.Red, Part_(gauge.Root, TacSimKitGauge.FillName).GetComponent<Image>().color);
            Assert.AreEqual((0f, string.Empty, false), (gauge.Show("Hull", null, null, TacSimKitTone.Plain, false, 100f), gauge.Says, gauge.Root.gameObject.activeSelf));
        }

        [Test]
        public void TheFlightOfAWreck_IsLightWhereItHasPassed_AndHasNoMark()
        {
            var bar = new TacSimKitFlightBar(_root.transform, null);
            string Light() => string.Join(" ", bar.Root.GetComponentsInChildren<Image>().Where(image => image.name.StartsWith(TacSimKitFlightBar.OverName)).Select(image => $"{PlaceOf(image.rectTransform).xMin}-{PlaceOf(image.rectTransform).xMax}"));
            var legs = new[] { 0.25f, 0.5f, 1f };
            bar.Show(null, legs, null, 400f, passed: 0.5f);
            Assert.AreEqual(("0-98 100-198", false), (Light(), IsThere(bar.Root, TacSimKitFlightBar.MarkName)));
            bar.Show(null, legs, null, 400f);
            Assert.AreEqual(string.Empty, Light());
            bar.Show(new[] { (Part.Burn, 0f, 0.5f), (Part.Brake, 0.5f, 1f) }, null, 0.75f, 400f, passed: 0.1f);
            Assert.AreEqual(("0-200 200-300", true), (Light(), IsThere(bar.Root, TacSimKitFlightBar.MarkName)), "where a ship is counts more");
        }

        // ---- The bar at the left ---------------------------------------------------------------------------------------

        private TacSimQuickBar Bar(float side = TacSimFrameLayout.TrackerWidth, params TacSimQuickSlot[] slots)
        {
            var bar = new TacSimQuickBar(_root.transform, null) { Mode = TacSimQuickBar.Place.Left };
            foreach (var slot in slots) bar.Add(slot);
            bar.AddLast("Ops", () => { });
            bar.Root.gameObject.SetActive(true);
            bar.Follow(1600f, side);
            return bar;
        }

        private static TacSimQuickSlot Slot(string word, string whyOff = null) => new TacSimQuickSlot { Word = word, Press = () => { }, WhyOff = whyOff };
        private static List<Rect> Entries(TacSimQuickBar bar) => bar.Root.GetComponentsInChildren<Button>(true).Select(one => PlaceOf((RectTransform)one.transform)).ToList();

        [Test]
        public void ItBeginsBesideTheLog_InOneRow_WithItsListAtTheEnd()
        {
            var bar = Bar(slots: new[] { Slot("Trade"), Slot("Map"), Slot("Plan") });
            var place = PlaceOf(bar.Root);
            Assert.AreEqual((460f, 20f, 44f), (place.xMin, place.yMin, place.height));
            var entries = Entries(bar);
            Assert.AreEqual(1, entries.Select(one => one.yMin).Distinct().Count());
            Assert.AreEqual(place.width - 4f, entries[3].xMax, 0.01f);
            var line = PlaceOf(Part_(bar.Root, TacSimQuickBar.LastLineName));
            Assert.IsTrue(IsThere(bar.Root, TacSimQuickBar.LastLineName));
            Assert.IsTrue(line.xMin > entries[2].xMax && line.xMax < entries[3].xMin, $"{entries[2]} {line} {entries[3]}");
            Assert.IsNull(Part_(bar.Root.GetComponentsInChildren<Button>(true)[3], "Cap"), "it has no number");
        }

        [Test]
        public void NoNameIsCut_AndItTakesTheRowsThatItNeeds()
        {
            string[] words = { "Step ashore", "Trade terminal", "Sailing plan", "Solar map", "Sim bay", "Orbital view", "Stand up" };
            foreach (var (side, right) in new[] { (TacSimFrameLayout.TrackerWidth, 1576f), (TacSimFrameLayout.PanelWidth, 1040f) })
            {
                var bar = Bar(side, words.Select(word => Slot(word)).ToArray());
                CollectionAssert.AreEqual(words.Append("Ops"), bar.Root.GetComponentsInChildren<Button>(true).Select(one => one.GetComponentInChildren<Text>().text));
                Assert.LessOrEqual(PlaceOf(bar.Root).xMax, right);
                foreach (var one in Entries(bar)) Assert.IsTrue(one.xMin >= 4f && one.xMax <= PlaceOf(bar.Root).width - 4f + 0.01f);
                Object.DestroyImmediate(bar.Root.gameObject);
            }
        }

        [Test]
        public void AnActThatIsOff_SaysWhyOnce()
        {
            var bar = Bar(slots: new[] { Slot("Map"), Slot("Sim bay", "Hull wrecked") });
            Assert.AreEqual(("Sim bay: Hull wrecked", 66f), (bar.Why, PlaceOf(bar.Root).height));
            var off = bar.Root.GetComponentsInChildren<Button>(true)[1];
            Assert.AreEqual((false, TacSimPalette.TextOff), (off.interactable, Part_(off, "Cap").GetComponentInChildren<Text>().color));
            bar.ShowWhy("Not connected. Nothing can be sent now.");
            Assert.AreEqual("Not connected. Nothing can be sent now.", bar.Why);
            bar.ShowWhy(null);
            Assert.AreEqual("Sim bay: Hull wrecked", bar.Why);
        }

        [Test]
        public void TheKeysRestOnTheBar_AndTheButtonsWork()
        {
            var bar = Bar(slots: new[] { Slot("Map") });
            Color Key() => Part_(bar.Root, "Cap").GetComponentInChildren<Text>().color;
            bar.HoldKeys(Time.unscaledTime + 1f);
            bar.Follow(1600f);
            Assert.AreEqual((TacSimPalette.TextOff, true), (Key(), bar.Root.GetComponentsInChildren<Button>(true)[0].interactable));
            Time.unscaledTime += 1.1f;
            bar.Follow(1600f);
            Assert.AreEqual(TacSimPalette.Text, Key());
            bar.KeysAreTaken = true;
            bar.Follow(1600f);
            Assert.AreEqual(TacSimPalette.TextOff, Key());
        }

        [Test]
        public void AgainInTheMiddle_ItIsAsOnFoot()
        {
            var bar = Bar(slots: new[] { Slot("Trade board"), Slot("Credits") });
            bar.Clear();
            foreach (var old in bar.Root.GetComponentsInChildren<Button>(true)) Object.DestroyImmediate(old.gameObject);
            bar.Mode = TacSimQuickBar.Place.Middle;
            bar.Add(Slot("Trade board"));
            bar.Add(Slot("Credits"));
            bar.LayOut(1600f);
            Assert.AreEqual(850f, PlaceOf(bar.Root).center.x, 1f);
            Assert.IsFalse(IsThere(bar.Root, TacSimQuickBar.LastLineName));
        }
    }
}
