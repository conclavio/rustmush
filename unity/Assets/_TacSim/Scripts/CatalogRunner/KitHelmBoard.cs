#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using Part = TacSim.World.TacSimFlight.Part;

namespace TacSim.Tests
{
    /// <summary>
    /// The parts of the kit that the quiet helm brought, in all their states: a key and a diamond in a button, the button that leads, rows of work,
    /// figures with a thin bar, the flight of a wreck, and the bar with the acts beside the log. All of it is a sample.
    /// </summary>
    internal static class KitHelmBoard
    {
        internal const string Title = "Keys, work and the bar at the helm";
        private static readonly float[] Columns = { 32f, 210f, 400f, 590f, 780f, 970f, 1160f, 1350f };

        private static void Caption(Transform on, string words, float x, float y)
        {
            var text = TacSimBarParts.Word(on, TacSimFonts.Base, words.ToUpperInvariant(), 11, FontStyle.Bold, TextAnchor.UpperLeft, TacSimPalette.TextOff);
            TacSimFonts.Wear(text, TacSimFace.Label);
            TacSimKitWords.Stand(text.rectTransform, x, y, 600f, 14f);
        }

        internal static void Helm(ScreenStage stage)
        {
            var board = KitBoard.Screen(stage, Title);
            Buttons(board);
            Works(board, 32f, 376f);
            Flights(board, 560f, 376f);
            Bars(board);
        }

        private static void Buttons(RectTransform board)
        {
            var desk = new TacSimKitDesk(_ => { }, () => null);
            string[] heads = { "Kind", "Rest", "Hover", "Waits", "Sent", "Off", "Unknown", "Key does nothing" };
            for (int i = 0; i < heads.Length; i++) Caption(board, heads[i], Columns[i], 82f);
            float y = 104f;
            void Row(string kind, TacSimAct act, float height = TacSimKitButton.Normal)
            {
                Caption(board, kind, Columns[0], y + 14f);
                void Put(int column, TacSimKitState state, bool over = false, bool isKeyOff = false)
                {
                    var its = act.Copy();
                    its.IsKeyOff = isKeyOff;
                    var button = new TacSimKitButton(board, $"KitHelm_{kind}_{column}", TacSimFonts.Base, desk, height, ownLine: false);
                    button.Pose(its, state, over, timeLeft: 5f / 8f);
                    button.LayOut(button.WidthFor(its));
                    button.Root.anchoredPosition = new Vector2(Columns[column], -y);
                }
                Put(1, TacSimKitState.Rest);
                Put(2, TacSimKitState.Rest, over: true);
                Put(3, TacSimKitState.Armed);
                Put(4, TacSimKitState.Sent);
                Put(5, TacSimKitState.Off);
                Put(6, TacSimKitState.Unknown);
                if (act.Cap != null) Put(7, TacSimKitState.Rest, isKeyOff: true);
                y += height + 12f;
            }
            Row("With a key", new TacSimAct { Label = "Decouple", Command = "example", Cap = "U", Kind = TacSimKitKind.Destructive, Names = "takes her off her passage" });
            Row("Key and quest", new TacSimAct { Label = "Step ashore", Command = "example", Cap = "1", IsOfQuest = true, GoesOnce = true });
            Row("Of the quest", new TacSimAct { Label = "Depart", Command = "example", IsOfQuest = true, Names = "takes her out now" });
            Row("It leads", new TacSimAct { Label = "Open the hold", Command = "example", Kind = TacSimKitKind.Leads, GoesOnce = true });
            Row("Filled, of the quest", new TacSimAct { Label = "Launch and scan", Command = "example", Kind = TacSimKitKind.Quest, IsOfQuest = true, GoesOnce = true }, TacSimKitButton.Primary);
        }

        private static void Works(RectTransform board, float x, float top)
        {
            Caption(board, "Work that goes on", x, top);
            float y = top + 20f;
            void Work(string words, string time, float? done)
            {
                var row = new TacSimKitWork(board, TacSimFonts.Base);
                row.Show(words, time, done, 470f);
                row.Root.anchoredPosition = new Vector2(x, -y);
                y += TacSimKitWork.Height + 8f;
            }
            Work("Rig 1: Mining ice ore, cycle 1 of 4", "1:14 left", 0.35f);
            Work("Rig 2: Unloading into the hold", "finishing", 1f);
            Work("Rig 3: Sounding", null, null);

            Caption(board, "Figures", x, y + 6f);
            y += 26f;
            void Gauge(int at, string name, string value, float? share, TacSimKitTone tone = TacSimKitTone.Plain, bool isWords = false)
            {
                var gauge = new TacSimKitGauge(board, TacSimFonts.Base);
                gauge.Show(name, value, share, tone, isWords, 89f);
                gauge.Root.anchoredPosition = new Vector2(x + at * 101f, -y);
            }
            Gauge(0, "Hull", "91%", 0.91f);
            Gauge(1, "Heat", "0%", 0f);
            Gauge(2, "Emissions", "Standard", null, isWords: true);
            Gauge(3, "Decoys", "4", null);
            Gauge(4, "Hull", "12%", 0.12f, TacSimKitTone.Bad);
        }

        private static void Flights(RectTransform board, float x, float top)
        {
            var legs = new[] { 0.4f, 1f };
            var parts = new[] { (Part.Burn, 0f, 0.15f), (Part.Coast, 0.15f, 0.25f), (Part.Brake, 0.25f, 0.4f), (Part.Burn, 0.4f, 0.6f), (Part.Coast, 0.6f, 0.8f), (Part.Brake, 0.8f, 1f) };
            float y = top;
            void Flight(string caption, bool knows, float? progress, float? passed)
            {
                Caption(board, caption, x, y);
                var bar = new TacSimKitFlightBar(board, TacSimFonts.Base);
                float high = bar.Show(knows ? parts : null, legs, progress, 1000f, passed);
                bar.Root.anchoredPosition = new Vector2(x, -y - 24f);
                y += 24f + high + 16f;
            }
            Flight("Under way, two legs", true, 0.5f, null);
            Flight("The server did not say what the drive does", false, 0.5f, null);
            Flight("A wreck with one leg behind it", false, null, 0.4f);
            Flight("A wreck that reached none", false, null, null);
        }

        private static TacSimQuickSlot Slot(string word, bool isQuest = false, string whyOff = null) => new TacSimQuickSlot { Word = word, Press = () => { }, Command = "ui:example", IsQuest = isQuest, WhyOff = whyOff };

        /// <summary>Each in a strip of its own, which stands where the screen would.</summary>
        private static void Bars(RectTransform board)
        {
            void Bar(string caption, float x, float bottom, float side, bool rests, bool isOpen, params TacSimQuickSlot[] slots)
            {
                var screen = TacSimBarParts.Box(board, "KitHelmBar");
                TacSimBarParts.Place(screen, Vector2.up, Vector2.up, new Vector2(x - TacSimFrameLayout.RightAreaLeft, -bottom - TacSimFrameLayout.BottomMargin), new Vector2(x - TacSimFrameLayout.RightAreaLeft + 1600f, -bottom + 200f));
                var bar = new TacSimQuickBar(screen, TacSimFonts.Base) { Mode = TacSimQuickBar.Place.Left, KeysAreTaken = rests };
                foreach (var slot in slots) bar.Add(slot);
                bar.AddLast("Ops", () => { });
                bar.ShowLastOpen(isOpen);
                bar.Root.gameObject.SetActive(true);
                bar.Follow(1600f, side);
                Caption(board, caption, x, bottom - (bar.Top - TacSimFrameLayout.BottomMargin) - 20f);
            }
            var berth = new[] { Slot("Step ashore", isQuest: true), Slot("Trade terminal"), Slot("Sailing plan"), Slot("Solar map"), Slot("Sim bay"), Slot("Orbital view"), Slot("Stand up") };
            Bar("The bar, beginning beside the log", 32f, 680f, TacSimFrameLayout.TrackerWidth, false, false, berth);
            Bar("Beside a side panel: two rows, and its keys are taken", 970f, 720f, TacSimFrameLayout.PanelWidth, true, false, berth);
            Bar("One act is off, and Ops is open", 32f, 790f, TacSimFrameLayout.TrackerWidth, false, true, Slot("Trade terminal"), Slot("Solar map"), Slot("Sailing plan"), Slot("Sim bay", whyOff: "Hull wrecked"), Slot("Orbital view"), Slot("Stand up"));
        }
    }
}
#endif
