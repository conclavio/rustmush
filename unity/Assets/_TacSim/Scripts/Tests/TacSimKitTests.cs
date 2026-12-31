using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The button of the kit, the desk that knows which act waits and which has gone, and the seams that the parts of the HUD share.</summary>
    [TestFixture]
    internal sealed class TacSimKitTests
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;
        private static readonly Color Clear = new Color(0f, 0f, 0f, 0f);

        private readonly List<string> _sent = new List<string>();
        private GameObject _root;
        private string _whyNot;

        [SetUp]
        public void SetUp()
        {
            _root = new GameObject("Kit", typeof(RectTransform));
            _sent.Clear();
            _whyNot = null;
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            UnityEngine.Object.DestroyImmediate(_root);
        }

        private TacSimKitDesk Desk(Func<PortSectionView> view = null, Func<bool> isOpen = null) => new TacSimKitDesk(_sent.Add, () => _whyNot, isOpen, view);
        private TacSimKitButton Button(TacSimKitDesk desk, float height = TacSimKitButton.Normal, bool ownLine = true) =>
            new TacSimKitButton(_root.transform, "Lease", null, desk, height, ownLine);

        private static TacSimAct Lease(string price = "1,400 cr", string id = null) => new TacSimAct
        {
            Label = "Lease rig", Command = "+rig/lease 1", Names = "leases Rig 1 into your bay", Price = price, Id = id,
        };

        private static Text Label(TacSimKitButton button) => button.Button.GetComponentInChildren<Text>(true);
        private static string Price(TacSimKitButton button)
        {
            var price = button.Button.GetComponentsInChildren<Text>(true)[1];
            return price.gameObject.activeSelf ? price.text : string.Empty;
        }
        private static TacSimSkin Skin(Component on) => on.GetComponent<TacSimChrome>().SkinFor(on.GetComponent<Image>().color, 100f, 30f);

        // ---- The look ---------------------------------------------------------------------------------------

        private static IEnumerable<TestCaseData> Looks()
        {
            Color raised(float a) => TacSimPalette.Raised(a);
            TestCaseData Is(TacSimKitKind kind, TacSimKitState state, Color fill, Color line, Color words, bool dashed) =>
                new TestCaseData(kind, state, fill, line, words, dashed).SetName($"EachStateOfAButtonHasItsLook: {kind} {state}");
            foreach (TacSimKitKind kind in Enum.GetValues(typeof(TacSimKitKind)))
            {
                yield return Is(kind, TacSimKitState.Sent, Clear, raised(0.40f), TacSimPalette.TextMuted, true);
                yield return Is(kind, TacSimKitState.Off, raised(0.08f), Clear, TacSimPalette.TextOff, false);
                yield return Is(kind, TacSimKitState.Unknown, Clear, raised(0.30f), TacSimPalette.TextOff, true);
            }
            yield return Is(TacSimKitKind.Normal, TacSimKitState.Rest, Clear, TacSimPalette.ControlBorder, TacSimPalette.Text, false);
            yield return Is(TacSimKitKind.Destructive, TacSimKitState.Rest, Clear, TacSimPalette.OnPanel(TacSimPalette.Red, 0.55f), TacSimPalette.Red, false);
            yield return Is(TacSimKitKind.Quest, TacSimKitState.Rest, TacSimPalette.Amber, TacSimPalette.Amber, TacSimPalette.OnAmber, false);
            yield return Is(TacSimKitKind.Ready, TacSimKitState.Rest, TacSimPalette.Green, TacSimPalette.Green, TacSimPalette.OnGreen, false);
            yield return Is(TacSimKitKind.Way, TacSimKitState.Rest, Clear, TacSimPalette.Amber, TacSimPalette.Amber, false);
            yield return Is(TacSimKitKind.Ready, TacSimKitState.Armed, TacSimPalette.Text, TacSimPalette.Text, TacSimPalette.OnLight, false);
            yield return Is(TacSimKitKind.Way, TacSimKitState.Armed, TacSimPalette.Text, TacSimPalette.Text, TacSimPalette.OnLight, false);
            yield return Is(TacSimKitKind.Normal, TacSimKitState.Armed, TacSimPalette.Text, TacSimPalette.Text, TacSimPalette.OnLight, false);
            yield return Is(TacSimKitKind.Quest, TacSimKitState.Armed, TacSimPalette.Text, TacSimPalette.Text, TacSimPalette.OnLight, false);
            yield return Is(TacSimKitKind.Destructive, TacSimKitState.Armed, TacSimPalette.Red, TacSimPalette.Red, TacSimPalette.OnRed, false);
        }

        [TestCaseSource(nameof(Looks))]
        public void EachStateOfAButtonHasItsLook(TacSimKitKind kind, TacSimKitState state, Color fill, Color line, Color words, bool dashed)
        {
            var desk = Desk();
            var button = Button(desk);
            var act = Lease();
            act.Kind = kind;
            if (state == TacSimKitState.Off) (act.Command, act.Reason) = (null, "Your bay is full.");
            if (state == TacSimKitState.Unknown) (act.Command, act.Reason, act.IsUnknown) = (null, PortGateButton.NotSaid, true);
            button.Show(act);
            if (state == TacSimKitState.Armed || state == TacSimKitState.Sent) button.Button.onClick.Invoke();
            if (state == TacSimKitState.Sent) button.Button.onClick.Invoke();

            Assert.AreEqual(state, button.State);
            Assert.AreEqual(new TacSimSkin(fill, line), Skin(button.Button));
            Assert.AreEqual(words, Label(button).color);
            Assert.AreEqual((new TacSimSkin(fill, line), words, dashed), TacSimKitLook.Of(kind, state, false, false));
            Assert.AreEqual(state == TacSimKitState.Rest || state == TacSimKitState.Armed, button.Button.interactable);
            Assert.AreEqual(state == TacSimKitState.Armed ? "Confirm" : state == TacSimKitState.Sent ? "Sent" : "Lease rig", Label(button).text);
            Assert.AreEqual(state == TacSimKitState.Sent ? string.Empty : "1,400 cr", Price(button));
            Assert.AreEqual(state switch
            {
                TacSimKitState.Armed => "Press again to send: leases Rig 1 into your bay",
                TacSimKitState.Off => "Your bay is full.",
                TacSimKitState.Unknown => PortGateButton.NotSaid,
                _ => string.Empty,
            }, button.Line);
            if (fill.a > 0f) Assert.GreaterOrEqual(TacSimPalette.Contrast(fill, words), state == TacSimKitState.Off ? 3f : 4.5f);
        }

        [Test]
        public void TheLineBeforeThePriceIsAsStrongAsTheDashes_AndFaintOnlyWhenTheButtonIsOff()
        {
            foreach (TacSimKitKind kind in Enum.GetValues(typeof(TacSimKitKind)))
            {
                Assert.AreEqual(TacSimPalette.Raised(0.16f), TacSimKitLook.PriceRule(kind, TacSimKitState.Off));
                Assert.AreEqual(TacSimPalette.Raised(0.30f), TacSimKitLook.PriceRule(kind, TacSimKitState.Unknown));
            }
            Assert.AreEqual(TacSimPalette.Raised(0.30f), TacSimKitLook.PriceRule(TacSimKitKind.Normal, TacSimKitState.Rest));
        }

        [Test]
        public void ThePointerRaisesAButton_AndADestructiveOneKeepsItsRedLine()
        {
            foreach (TacSimKitKind kind in Enum.GetValues(typeof(TacSimKitKind)))
            {
                var button = Button(Desk());
                var act = Lease();
                act.Kind = kind;
                button.Show(act);
                var rest = Skin(button.Button);
                var touch = button.Button.GetComponent<TacSimKitTouch>();
                touch.OnPointerEnter(null);
                var over = Skin(button.Button);
                touch.OnPointerDown(null);
                var held = Skin(button.Button);
                Assert.AreEqual(3, new[] { rest.Fill, over.Fill, held.Fill }.Distinct().Count(), kind.ToString());
                if (kind == TacSimKitKind.Destructive) Assert.AreEqual(rest.Ring, held.Ring);
                touch.OnPointerUp(null);
                touch.OnPointerExit(null);
                Assert.AreEqual(rest, Skin(button.Button));
            }
        }

        /// <summary>An answer can come while the mouse is down. The player has aimed at what stood there then.</summary>
        [Test]
        public void AClickIsForWhatTheMouseWentDownOn()
        {
            var sent = new List<string>();
            var button = Button(new TacSimKitDesk(sent.Add, () => null));
            TacSimAct Sale(int amount, string price) => new TacSimAct { Id = "#3:sell", Label = $"Sell {amount}", Price = price, Command = $"+market/sell 3={amount}" };
            var touch = button.Button.GetComponent<TacSimKitTouch>();
            void Click(TacSimAct down, TacSimAct up, bool isLater = false)
            {
                button.Show(down);
                touch.OnPointerDown(null);
                button.Show(up);
                touch.OnPointerUp(null);
                if (isLater) Time.frameCount++;
                button.Button.onClick.Invoke();
            }
            Click(Sale(5, "+250 cr"), Sale(12, "+600 cr"));
            Click(Sale(5, "+250 cr"), Sale(5, "+200 cr"));
            CollectionAssert.IsEmpty(sent);
            Click(Sale(5, "+250 cr"), Sale(5, "+250 cr"));
            CollectionAssert.AreEqual(new[] { "+market/sell 3=5" }, sent);
            Click(Sale(5, "+250 cr"), Sale(12, "+600 cr"), isLater: true);
            Assert.AreEqual("+market/sell 3=12", sent.Last(), "that is a press with a key, after the mouse has left the button");
        }

        private static List<(Rect at, Color32 color)> Drawn(TacSimKitButton button)
        {
            var mesh = new VertexHelper();
            button.Button.GetComponent<TacSimChrome>().ModifyMesh(mesh);
            var quads = new List<(Rect, Color32)>();
            for (int i = 0; i < mesh.currentVertCount; i += 4)
            {
                UIVertex low = default, high = default;
                mesh.PopulateUIVertex(ref low, i);
                mesh.PopulateUIVertex(ref high, i + 2);
                quads.Add((Rect.MinMaxRect(low.position.x, low.position.y, high.position.x, high.position.y), low.color));
            }
            return quads;
        }

        [Test]
        public void TheLineHasGaps_TheRingStandsOutside_AndTheBarGoesWithTheTime()
        {
            var desk = Desk();
            var button = Button(desk);
            button.Show(Lease());
            float width = button.LayOut(400f) > 0f ? button.PreferredWidth : 0f;
            Assert.AreEqual(8, Drawn(button).Count, "four sides and four corners");
            var whole = new Rect(0f, 0f, width, TacSimKitButton.Normal);
            Rect Around(IEnumerable<Rect> all) => all.Aggregate((a, b) => Rect.MinMaxRect(Mathf.Min(a.xMin, b.xMin), Mathf.Min(a.yMin, b.yMin), Mathf.Max(a.xMax, b.xMax), Mathf.Max(a.yMax, b.yMax)));
            Assert.AreEqual(whole.width, Around(Drawn(button).Select(one => one.at)).width, 0.01f);

            button.Focused = true;
            Color32 cyan = TacSimPalette.Cyan;
            var ring = Around(Drawn(button).Where(one => one.color.Equals(cyan)).Select(one => one.at));
            Assert.AreEqual(width + 8f, ring.width, 0.01f, "2 wide and 2 away on both sides");
            Assert.AreEqual(TacSimKitButton.Normal + 8f, ring.height, 0.01f);
            button.Focused = false;

            button.Button.onClick.Invoke();
            Time.unscaledTime += 3f;
            button.Follow();
            Assert.AreEqual(TacSimKitState.Armed, button.State);
            Color32 dark = TacSimKitLook.Bar(Skin(button.Button));
            var bar = Around(Drawn(button).Where(one => one.color.Equals(dark)).Select(one => one.at));
            Assert.AreEqual(4f, bar.height, 0.01f);
            Assert.AreEqual(0.625f, bar.width / button.PreferredWidth, 0.01f, "5 of 8 seconds");

            button.Button.onClick.Invoke();
            Assert.AreEqual(TacSimKitState.Sent, button.State);
            var dashes = Drawn(button).Select(one => one.at).Where(one => one.yMax < Around(Drawn(button).Select(all => all.at)).yMin + 1.5f).OrderBy(one => one.xMin).ToList();
            Assert.Greater(dashes.Count, 5);
            for (int i = 1; i < dashes.Count; i++) Assert.GreaterOrEqual(dashes[i].xMin - dashes[i - 1].xMax, 0.9f, "a gap");
        }

        [Test]
        public void ALongNameIsCut_AndItsPriceNever()
        {
            var button = Button(Desk());
            var act = Lease("120 cr");
            act.Label = "Drill: Belt Gunnery Qualification";
            button.Show(act);
            button.LayOut(200f);
            StringAssert.EndsWith("…", Label(button).text);
            StringAssert.StartsWith("Drill: ", Label(button).text);
            Assert.AreEqual("120 cr", Price(button));
            Assert.AreEqual(200f, ((RectTransform)button.Button.transform).sizeDelta.x);
            Assert.Greater(button.PreferredWidth, 200f);
            var name = Label(button).rectTransform;
            Assert.LessOrEqual(name.offsetMax.x, button.Button.GetComponentsInChildren<Text>(true)[1].rectTransform.offsetMin.x - 20f);

            button.LayOut(600f);
            Assert.AreEqual(act.Label, Label(button).text);
            Assert.AreEqual(button.PreferredWidth, ((RectTransform)button.Button.transform).sizeDelta.x);
            var wide = Button(Desk(), TacSimKitButton.Wide);
            wide.Show(act);
            wide.LayOut(600f);
            Assert.AreEqual(600f, ((RectTransform)wide.Button.transform).sizeDelta.x);
        }

        [Test]
        public void TheLineUnderAButtonWraps_AndTakesItsHeight()
        {
            var button = Button(Desk());
            button.Show(Lease());
            Assert.AreEqual(40f, button.LayOut(200f));
            button.Button.onClick.Invoke();
            // 47 letters of 8 on lines of 189.
            Assert.AreEqual(40f + 6f + 3 * 17f, button.LayOut(200f));
            Assert.AreEqual(40f, Button(Desk(), ownLine: false).LayOut(200f) + 40f, "no act, no height");
        }

        [TestCase(140000L, "1,400 cr")]
        [TestCase(250L, "2.50 cr")]
        [TestCase(0L, "0 cr")]
        [TestCase(-1191800L, "-11,918 cr")]
        public void MoneyIsInCredits(long minor, string says) => Assert.AreEqual(says, TacSimKitWords.Credits(minor));

        [TestCase("Belt Gunnery", 12f, "Belt Gunnery")]
        [TestCase("Belt Gunnery", 6f, "Belt…")]
        [TestCase("Belt Gunnery", 7f, "Belt G…")]
        [TestCase("Belt Gunnery", 0f, "…")]
        [TestCase("ab\U0001F680cd", 4f, "ab…")]
        [TestCase(null, 4f, "")]
        public void WordsAreCutBetweenTwoLetters(string words, float room, string cut) => Assert.AreEqual(cut, TacSimKitWords.Cut(words, room, one => one.Length));

        // ---- The desk ---------------------------------------------------------------------------------------

        [Test]
        public void OnlyOneButtonInTheClientWaits()
        {
            var one = Button(Desk());
            var other = Button(Desk());
            one.Show(Lease(id: "1"));
            other.Show(Lease(id: "2"));
            one.Button.onClick.Invoke();
            Assert.AreEqual(TacSimKitState.Armed, one.State);
            other.Button.onClick.Invoke();
            Assert.AreEqual(TacSimKitState.Rest, one.State, "it was drawn again by itself");
            Assert.AreEqual(TacSimKitState.Armed, other.State);
            Time.unscaledTime += TacSimSecondPress.WindowSeconds + 0.1f;
            TacSimSecondPress.Tick();
            Assert.AreEqual(TacSimKitState.Rest, other.State);
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void AnotherPriceOrAnotherOfferIsAnotherAct()
        {
            var button = Button(Desk());
            foreach (var other in new[] { Lease("1,500 cr", "7"), Lease("1,400 cr", "8") })
            {
                TacSimSecondPress.DropWaiting();
                button.Show(Lease("1,400 cr", "7"));
                button.Button.onClick.Invoke();
                button.Show(Lease("1,400 cr", "7"));
                Assert.AreEqual(TacSimKitState.Armed, button.State, "drawn again");
                button.Show(other);
                Assert.AreEqual(TacSimKitState.Rest, button.State);
                Time.unscaledTime += TacSimKitDesk.HoldSeconds;
                button.Button.onClick.Invoke();
                Assert.AreEqual(TacSimKitState.Armed, button.State);
            }
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void ASecondPressSendsOnceAndInTheSameCall()
        {
            const string line = "+coop/release";
            Assert.IsNotNull(TacSim.World.TacSimServerAct.Of(line), "one that the way out of the client holds back");
            var went = new List<bool>();
            var desk = new TacSimKitDesk(sent => went.Add(TacSimSecondPress.MayGo(sent)), () => null);
            var act = new TacSimAct { Label = "Release", Command = line, Names = "releases the Salt Moth" };
            desk.Press(act);
            CollectionAssert.IsEmpty(went);
            desk.Press(act);
            desk.Press(act);
            desk.Press(act);
            CollectionAssert.AreEqual(new[] { true }, went);
            Assert.IsTrue(desk.IsOut(act));
        }

        [Test]
        public void WhatWasSentWaitsUntilItsListIsReadAgain()
        {
            var view = new PortSectionView(PortSectionState.Data, JsonNode.NewArray());
            var desk = new TacSimKitDesk(sent => { _sent.Add(sent); view = view.AsOld(0, null); }, () => null, null, () => view);
            var button = Button(desk);
            button.Show(Lease());
            desk.Press(Lease());
            desk.Press(Lease());
            Time.unscaledTime += 60f;
            desk.Tick();
            Assert.AreEqual(TacSimKitState.Sent, button.State);
            var other = Lease();
            other.Command = "+rig/lease 2";
            Assert.IsFalse(desk.IsOut(other), "only the same act is off");
            view = new PortSectionView(PortSectionState.Data, JsonNode.NewArray());
            desk.Tick();
            Assert.AreEqual(TacSimKitState.Rest, button.State);
        }

        [Test]
        public void InAFrameTheDeskLooksOnce_HoweverManyButtonsAsk()
        {
            int asked = 0;
            var desk = new TacSimKitDesk(_sent.Add, () =>
            {
                asked++;
                return _whyNot;
            });
            var buttons = Enumerable.Range(0, 5).Select(i => Button(desk)).ToList();
            foreach (var button in buttons) button.Show(Lease());
            Time.frameCount++;
            asked = 0;
            foreach (var button in buttons) button.Follow();
            Assert.AreEqual(1, asked);
            _whyNot = "Reconnecting. Nothing can be sent now.";
            Time.frameCount++;
            buttons[4].Follow();
            Assert.IsTrue(buttons.All(button => button.State == TacSimKitState.Off));
        }

        [Test]
        public void WithoutAListItWaitsForItsWord_OrForFiveSeconds()
        {
            var desk = Desk();
            int drawn = 0;
            desk.OnChanged += () => drawn++;
            TacSimAct one = Lease(id: "1"), two = Lease(id: "2");
            foreach (var act in new[] { one, one, two, two })
            {
                desk.Press(act);
                Time.unscaledTime += TacSimKitDesk.HoldSeconds;
            }
            Assert.AreEqual(2, _sent.Count);
            Assert.IsTrue(desk.IsOut(one) && desk.IsOut(two));
            desk.WasRead("1");
            Assert.IsTrue(!desk.IsOut(one) && desk.IsOut(two));
            Time.unscaledTime += TacSimKitDesk.SentSeconds + 0.1f;
            int before = drawn;
            desk.Tick();
            desk.Tick();
            Assert.AreEqual(before + 1, drawn);
            Assert.IsFalse(desk.IsOut(two));
        }

        [Test]
        public void AnActWithOnePressSaysThatItWentOnlyWhenItGoesOnce()
        {
            var desk = Desk();
            var look = new TacSimAct { Label = "Look", Command = "look Maren" };
            desk.Press(look);
            desk.Press(look);
            Assert.AreEqual(2, _sent.Count);
            Assert.IsFalse(desk.IsOut(look));
            var take = new TacSimAct { Label = "Accept", Command = "+offer 3", Id = "3", GoesOnce = true };
            desk.Press(take);
            desk.Press(take);
            Assert.AreEqual(3, _sent.Count);
            Assert.IsTrue(desk.IsOut(take));
        }

        [Test]
        public void ALostConnectionPutsAllThatSendsOff_AndSaysWhy()
        {
            var desk = Desk();
            var button = Button(desk);
            var gone = Button(desk);
            var here = Button(desk);
            bool opened = false;
            button.Show(Lease());
            var sent = Lease(id: "9");
            gone.Show(sent);
            here.Show(new TacSimAct { Label = "Open", Local = () => opened = true });
            desk.Press(sent);
            desk.Press(sent);
            button.Button.onClick.Invoke();
            Assert.AreEqual(TacSimKitState.Armed, button.State);

            _whyNot = "Reconnecting. Nothing can be sent now.";
            desk.Tick();
            Assert.AreEqual(TacSimKitState.Off, button.State);
            Assert.AreEqual(_whyNot, button.Line);
            Assert.AreEqual(TacSimKitState.Sent, gone.State, "it may have reached the server");
            Assert.AreEqual(TacSimKitState.Rest, here.State);
            here.Button.onClick.Invoke();
            Assert.IsTrue(opened);
            desk.Press(Lease());
            Assert.AreEqual(1, _sent.Count);
            var off = Lease();
            (off.Command, off.Reason) = (null, "Your bay is full.");
            button.Show(off);
            Assert.AreEqual("Your bay is full.", button.Line, "the server's own reason comes first");

            _whyNot = null;
            button.Show(Lease());
            desk.Tick();
            Assert.IsTrue(button.Button.interactable);
        }

        [Test]
        public void AnActOfTheClientAloneCanTakeTwoPresses()
        {
            int times = 0;
            var desk = Desk();
            _whyNot = "Not connected. Nothing can be sent now.";
            var button = Button(desk);
            button.Show(new TacSimAct { Label = "Update", Local = () => times++, Names = "closes and restarts the game", Asks = "Restart now to update" });
            button.Button.onClick.Invoke();
            Assert.AreEqual("Restart now to update", Label(button).text);
            Assert.AreEqual("Press again: closes and restarts the game", button.Line);
            Assert.AreEqual(0, times);
            button.Button.onClick.Invoke();
            Assert.AreEqual(1, times);
            Assert.AreEqual(TacSimKitState.Rest, button.State, "nothing was sent");
        }

        [Test]
        public void AWaitEndsWithItsWindow_AndAnotherCharacterStartsAnew()
        {
            bool open = true;
            var desk = Desk(isOpen: () => open);
            desk.Press(Lease());
            Assert.IsTrue(desk.IsArmed(Lease()));
            Assert.AreEqual(1f, desk.TimeLeft, 0.001f);
            open = false;
            Assert.IsFalse(desk.IsArmed(Lease()));
            open = true;
            desk.Press(Lease());
            desk.Press(Lease());
            if (_sent.Count == 0) desk.Press(Lease());
            Assert.IsTrue(desk.IsOut(Lease()));
            desk.Forget();
            Assert.IsFalse(desk.IsOut(Lease()));
        }

        [Test]
        public void AGateThatTheServerLeftOutIsUnknown_AndOneThatIsNullHasNoButton()
        {
            var row = JsonNode.Parse(@"{""can_sell"":false,""sell_blocked_text"":""Dock first."",""can_give"":null}");
            var unknown = TacSimAct.From("Buy", PortGateButton.From(row, "can_buy"), "+buy");
            var off = TacSimAct.From("Sell", PortGateButton.From(row, "can_sell"), "+sell");
            Assert.IsTrue(unknown.IsUnknown);
            Assert.IsFalse(off.IsUnknown);
            var button = Button(Desk());
            button.Show(unknown);
            Assert.AreEqual(TacSimKitState.Unknown, button.State);
            button.Show(off);
            Assert.AreEqual(TacSimKitState.Off, button.State);
            Assert.AreEqual("Dock first.", button.Line);
            button.Show(TacSimAct.From("Give", PortGateButton.From(row, "can_give"), "+give"));
            Assert.IsFalse(button.Root.gameObject.activeSelf);
            Assert.AreEqual(0f, button.LayOut(200f));
        }

        // ---- The older buttons ------------------------------------------------------------------------------

        private static Color Seen(Text text)
        {
            var tint = text.canvasRenderer.GetColor();
            return new Color(text.color.r * tint.r, text.color.g * tint.g, text.color.b * tint.b, 1f);
        }

        [Test]
        public void AnOldButtonTakesTheLookWhileItWaits_AndGoesBackWhenItsWordsChange()
        {
            foreach (var (color, fill) in new[] { (new Color(0.18f, 0.36f, 0.50f), TacSimPalette.Text), (new Color(0.50f, 0.18f, 0.20f), TacSimPalette.Red) })
            {
                var go = new GameObject("Btn_BUY", typeof(RectTransform), typeof(Image), typeof(Button));
                go.transform.SetParent(_root.transform, false);
                var button = go.GetComponent<Button>();
                TacSimUiTheme.ApplyButtonChrome(go.GetComponent<Image>(), button, color);
                var label = TacSimFonts.CreateText(go.transform, "Text", null, "BUY", 12, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
                var rest = Skin(button);
                var twice = new TacSimSecondPress();

                twice.Press("+buy", "x", button, "BUY", "CONFIRM");
                Assert.AreEqual("CONFIRM", label.text);
                Assert.AreEqual(fill, Skin(button).Fill);
                Assert.GreaterOrEqual(TacSimPalette.Contrast(Seen(label), fill), 4.5f);
                Assert.AreEqual(Color.white, label.color, "the color of the window stays");
                twice.Press("+buy", "x", button, "BUY", "CONFIRM");
                Assert.AreEqual(rest, Skin(button));
                Assert.AreEqual(Color.white, Seen(label));

                twice.PressToPay("+buy", "600.00cr", label);
                Assert.AreEqual("CONFIRM (600.00cr)", label.text);
                Assert.AreEqual(fill, Skin(button).Fill);
                label.text = "SELL";
                go.GetComponent<TacSimKitDress>().Follow();
                Assert.AreEqual(rest, Skin(button), "the row stands for another listing now");
                twice.Disarm();
            }
        }

        [Test]
        public void AnOldButtonThatGoesOffWhileItWaitsLooksOff_AndWaitsAgainWhenItComesBack()
        {
            var go = new GameObject("Btn_TOW", typeof(RectTransform), typeof(Image), typeof(Button));
            go.transform.SetParent(_root.transform, false);
            var button = go.GetComponent<Button>();
            TacSimUiTheme.ApplyButtonChrome(go.GetComponent<Image>(), button, new Color(0.18f, 0.36f, 0.50f));
            var label = TacSimFonts.CreateText(go.transform, "Text", null, "REL TOW", 12, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
            void Frame()
            {
                go.GetComponent<TacSimButtonTouch>().Follow();
                go.GetComponent<TacSimKitDress>().Follow();
            }
            var twice = new TacSimSecondPress();
            twice.Press("+tow", "x", button, "REL TOW", "CONFIRM");
            var waits = Skin(button);
            Assert.AreEqual(TacSimPalette.Text, waits.Fill);

            button.interactable = false;
            Frame();
            Assert.AreEqual(TacSimSkin.OffButton, Skin(button));
            Assert.AreEqual(TacSimButtonTouch.TintToOff(label.color), label.canvasRenderer.GetColor());

            button.interactable = true;
            Frame();
            Assert.AreEqual(waits, Skin(button));
            button.interactable = false;
            Frame();
            twice.Disarm();
            button.interactable = true;
            Frame();
            Assert.AreEqual(TacSimSkin.Button, Skin(button), "the time was over while it was off");
        }

        // ---- What the parts of the HUD share ----------------------------------------------------------------

        private static void With(string id, Action<ScreenStage> check)
        {
            using var stage = new ScreenStage(ScreenPictures.All.First(one => one.Id == id));
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            typeof(TacSimHudController).GetMethod("LateUpdate", Hidden).Invoke(stage.Hud, null);
            check(stage);
        }

        [Test]
        public void TheHudSaysWhyNothingGoes_AndWhatWaitedFallsBack() => With("main-log", stage =>
        {
            Assert.IsNull(stage.Hud.WhyNothingGoes);
            var twice = new TacSimSecondPress();
            twice.Press("+buy");
            void Now(MushWsConnectionState state)
            {
                typeof(MushWsClient).GetField("_isConnected", Hidden).SetValue(stage.Server.Client, false);
                typeof(MushWsClient).GetField("_hasAttemptedConnect", Hidden).SetValue(stage.Server.Client, true);
                typeof(MushWsClient).GetProperty("State").SetValue(stage.Server.Client, state);
                typeof(TacSimGameCoordinator).GetMethod("Update", Hidden).Invoke(stage.Game, null);
            }
            Now(MushWsConnectionState.Reconnecting);
            Assert.AreEqual("Reconnecting. Nothing can be sent now.", stage.Hud.WhyNothingGoes);
            Assert.IsFalse(twice.Waits);
            Now(MushWsConnectionState.Disconnected);
            Assert.AreEqual("Not connected. Nothing can be sent now.", stage.Hud.WhyNothingGoes);
            Assert.IsNull(new GameObject("Hud").AddComponent<TacSimHudController>().WhyNothingGoes, "a client without a connection to speak of");
        });

        [TestCase("main-log", true)]
        [TestCase("main-bridge", true)]
        [TestCase("space-bridge", false)]
        [TestCase("quarry-site", false)]
        public void TheHudKnowsWhetherThePlayerWalks(string id, bool walks) => With(id, stage =>
        {
            foreach (var way in ScreenPictures.All.First(one => one.Id == id).Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            Assert.AreEqual(walks, stage.Hud.OnFoot);
        });

        [Test]
        public void TheOffersHaveASlotInTheLog_AndTheLinesGiveWay() => With("main-log", stage =>
        {
            RectTransform Part(string name) => stage.Hud.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == name);
            RectTransform slot = Part("OfferSlot"), lines = Part("CommsViewport");
            Assert.AreEqual("CommsDrawer", slot.parent.name);
            Assert.Greater(slot.GetSiblingIndex(), lines.GetSiblingIndex());
            stage.Hud.SetOfferHeight(80f);
            Assert.AreEqual((79f, 159f, 159f), (slot.offsetMin.y, slot.offsetMax.y, lines.offsetMin.y));
            stage.Hud.SetOfferHeight(0f);
            Assert.AreEqual((79f, 79f, 79f), (slot.offsetMin.y, slot.offsetMax.y, lines.offsetMin.y));
            stage.Hud.ToggleCommsExpanded();
            float low = stage.Hud.OfferRoom;
            Assert.IsFalse(stage.Hud.IsLogOpen);
            stage.Hud.ShowLog();
            stage.Hud.ShowLog();
            Assert.IsTrue(stage.Hud.IsLogOpen);
            Assert.Greater(stage.Hud.OfferRoom, low);
        });

        [Test]
        public void TheMiddleOfTheScreenStartsUnderTheLowestBanner() => With("main-log", stage =>
        {
            RectTransform Part(string name) => stage.Hud.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == name);
            var room = stage.Hud.Room;
            var screen = new Vector2(1600f, 900f);
            var banners = new[] { TacSimWindowRoom.Wayfinder, "ActiveRpSceneBanner" }.Select(Part).ToList();
            foreach (var one in banners) one.gameObject.SetActive(false);
            room.Arrange(screen, false);
            Assert.AreEqual(114f, room.MiddleFoot);
            foreach (var one in banners)
            {
                one.gameObject.SetActive(true);
                room.Arrange(screen, false);
                Assert.AreEqual(-one.offsetMin.y, room.MiddleFoot, one.name);
            }
            Assert.AreEqual(850f, TacSimFrameLayout.MiddleOf(1600f));
            Assert.AreEqual((750f, 780f, 580f), (TacSimFrameLayout.MiddleOf(1600f, TacSimFrameLayout.PanelWidth), TacSimFrameLayout.RoomBeside(1600f), TacSimFrameLayout.RoomBeside(1600f, TacSimFrameLayout.PanelWidth)));
            Assert.AreEqual(341f, TacSimFrameLayout.LogTop);
        });

        [Test]
        public void TheClientKnowsTheTimeOfTheServer()
        {
            using var ws = new MushWsClient();
            Assert.IsNull(ws.ServerNow);
            void Frame(int seq, long ms)
            {
                ws.InjectSyntheticEnvelope(MushProtocol.ParseEnvelope($@"{{""seq"":{seq},""ts"":{ms},""t"":""sys"",""d"":{{""text"":""hi""}}}}"));
                ws.PumpMainThread();
            }
            Frame(4, 1_800_000_000_000L);
            Assert.AreEqual(4UL, ws.FrameSeq);
            Assert.AreEqual(1_800_000_000.0, ws.ServerNow.Value, 0.01);
            Time.unscaledTime += 10f;
            Frame(5, 1_800_000_007_000L);
            Assert.AreEqual(1_800_000_010.0, ws.ServerNow.Value, 0.01, "that frame was long on its way");
            Frame(6, 1_800_000_011_000L);
            Assert.AreEqual(1_800_000_011.0, ws.ServerNow.Value, 0.01);
        }

        [Test]
        public void EachMarkIsAnotherLetterOrAnotherShape()
        {
            var box = TacSimMarkBox.Make(_root.transform, null);
            Assert.IsFalse(box.gameObject.activeSelf);
            var seen = new HashSet<string>();
            foreach (var mark in Enum.GetValues(typeof(TacSimMark)).Cast<TacSimMark>().Where(one => one != TacSimMark.None))
            {
                TacSimMarkBox.Show(box, mark);
                Assert.IsTrue(box.gameObject.activeSelf);
                box.sizeDelta = new Vector2(TacSimMarkBox.Size, TacSimMarkBox.Size);
                var mesh = new VertexHelper();
                box.GetComponent<TacSimChrome>().ModifyMesh(mesh);
                Assert.IsTrue(seen.Add($"{box.GetComponentInChildren<Text>(true).text} {box.Find("Dot").gameObject.activeSelf} {mesh.currentVertCount}"), mark.ToString());
            }
        }
    }
}
