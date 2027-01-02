using System.Linq;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The frame that a window of the right area has: its size, its head, and its tabs when it has some.</summary>
    [TestFixture]
    public sealed class TacSimWindowFrameTests
    {
        private GameObject _hud;
        [SetUp] public void SetUp() => _hud = new GameObject("Hud", typeof(RectTransform));
        [TearDown] public void TearDown() => Object.DestroyImmediate(_hud);

        [Test]
        public void ItIsAsLargeAsTheTradeTerminal_AndGrowsWithTheScreen()
        {
            var frame = new TacSimWindowFrame(_hud.transform, "Window", null, () => { });
            Assert.AreEqual((1116f, 802f, 1066f, 731f), (frame.Width, frame.Height, frame.BodyWidth, frame.BodyHeight));
            int sized = 0;
            frame.OnSized += () => sized++;
            Assert.IsFalse(frame.LayOut(Vector2.zero), "a canvas that nobody has laid out changes nothing");
            Assert.IsFalse(frame.LayOut(new Vector2(1600f, 900f)));
            Assert.IsTrue(frame.LayOut(new Vector2(1920f, 1080f)));
            Assert.AreEqual((1436f, 982f, 1), (frame.Width, frame.Height, sized));
        }

        [Test]
        public void TheHeadSaysWhoseItIs_AndTheMoneyAndTheWayOutCanBePressed()
        {
            string pressed = string.Empty;
            var frame = new TacSimWindowFrame(_hud.transform, "Window", null, () => pressed += "close ", () => pressed += "money ");
            frame.SetOpen(true);
            frame.Show("Cargo · Dray", "Salt Moth", "25,000 cr", knowsCredits: true);
            Assert.AreEqual(("CARGO · DRAY", "Salt Moth", "25,000 cr"), (frame.Kicker, frame.TitleText.text, frame.CreditsText.text));
            foreach (string name in new[] { TacSimWindowFrame.CreditsName, TacSimWindowFrame.CloseName }) frame.Root.GetComponentsInChildren<Button>().Single(button => button.name == name).onClick.Invoke();
            Assert.AreEqual("money close ", pressed);
            frame.Show("Cargo", "Salt Moth", "unknown", knowsCredits: false);
            Assert.AreEqual(TacSimPalette.TextMuted, frame.CreditsText.color);
        }

        [Test]
        public void TabsTakeTheirRoomFromTheBody_AndOneOfThemIsOpen()
        {
            var frame = new TacSimWindowFrame(_hud.transform, "Window", null, () => { });
            string picked = null;
            var body = (RectTransform)new GameObject("Body", typeof(RectTransform)).transform;
            frame.Seat(body);
            Assert.AreEqual(-TacSimWindowFrame.HeadFoot, body.offsetMax.y);
            frame.PutTabs(new[] { ("one", "First"), ("two", "Second") }, id => picked = id);
            frame.Seat(body);
            Assert.AreEqual((-TacSimWindowFrame.TabsFoot, 678f), (body.offsetMax.y, frame.BodyHeight));
            frame.SetOpen(true);
            frame.Show("Small line", "Title", "1 cr", true, tab: "two");
            bool IsOpen(string id) => frame.Root.transform.Find(TacSimWindowFrame.TabName + id).Find("OpenLine").gameObject.activeSelf;
            Assert.AreEqual((false, true), (IsOpen("one"), IsOpen("two")));
            frame.Root.transform.Find(TacSimWindowFrame.TabName + "one").GetComponent<Button>().onClick.Invoke();
            Assert.AreEqual("one", picked);
        }
    }
}
