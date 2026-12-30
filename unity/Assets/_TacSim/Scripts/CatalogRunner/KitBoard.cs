#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The parts of the kit in all their states on one screen, to lay beside the board Kit-buttons. No window of the client has
    /// all of them at once.
    /// </summary>
    internal static class KitBoard
    {
        internal const string Title = "Buttons, the second press";
        private static readonly float[] Columns = { 32f, 128f, 314f, 500f, 686f, 872f, 1080f, 1158f, 1384f, 1568f };

        /// <summary>An empty screen over the client, above its panel bar and its menu.</summary>
        internal static RectTransform Screen(ScreenStage stage, string title)
        {
            var hud = stage.Hud.GetComponentInChildren<Canvas>(true).transform;
            var board = TacSimBarParts.Box(hud, "KitBoard");
            TacSimBarParts.Place(board, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);
            var canvas = board.gameObject.AddComponent<Canvas>();
            canvas.vertexColorAlwaysGammaSpace = true;
            canvas.overrideSorting = true;
            canvas.sortingOrder = 30;
            board.gameObject.AddComponent<Image>().color = new Color(11f / 255f, 17f / 255f, 24f / 255f, 1f);
            Say(board, title, 32f, 26f, 28, FontStyle.Bold, TacSimPalette.Text);
            return board;
        }

        private static Text Say(Transform on, string words, float x, float y, int size, FontStyle style, Color color)
        {
            var text = TacSimBarParts.Word(on, TacSimFonts.Base, words, size, style, TextAnchor.UpperLeft, color);
            TacSimKitWords.Stand(text.rectTransform, x, y, 600f, size + 8f);
            return text;
        }

        private static void Line(Transform on, float y)
        {
            var line = TacSimBarParts.Box(on, "Line");
            line.gameObject.AddComponent<Image>().color = TacSimPalette.Hairline;
            TacSimKitWords.Stand(line, 32f, y, 1536f, 1f);
        }

        internal static void Buttons(ScreenStage stage)
        {
            var board = Screen(stage, Title);
            var font = TacSimFonts.Base;
            var desk = new TacSimKitDesk(_ => { }, () => null);
            string[] heads = { "KIND", "REST", "HOVER", "PRESSED", "KEYBOARD FOCUS", "ARMED · 8 S, HERE 5 S LEFT", "SENT", "OFF, WITH THE REASON", "UNKNOWN" };
            for (int i = 0; i < heads.Length; i++) Say(board, heads[i], Columns[i], 98f, 11, FontStyle.Bold, TacSimPalette.TextOff);
            Line(board, 121f);

            float y = 136f;
            void Row(string kind, TacSimAct act, string why)
            {
                Say(board, kind, Columns[0], y + 2f, 15, FontStyle.Bold, TacSimPalette.Text);
                void Put(int column, TacSimKitState state, bool over = false, bool held = false, bool focused = false)
                {
                    act.Reason = state == TacSimKitState.Off ? why : state == TacSimKitState.Unknown ? TacSim.Net.PortGateButton.NotSaid : null;
                    var button = new TacSimKitButton(board, $"Kit_{kind}_{column}", font, desk);
                    button.Pose(act, state, over, held, 5f / 8f);
                    button.Focused = focused;
                    button.LayOut(Columns[column + 1] - Columns[column] - 10f);
                    button.Root.anchoredPosition = new Vector2(Columns[column], -y);
                }
                Put(1, TacSimKitState.Rest);
                Put(2, TacSimKitState.Rest, over: true);
                Put(3, TacSimKitState.Rest, over: true, held: true);
                Put(4, TacSimKitState.Rest, focused: true);
                Put(5, TacSimKitState.Armed);
                Put(6, TacSimKitState.Sent);
                Put(7, TacSimKitState.Off);
                Put(8, TacSimKitState.Unknown);
                y += 125f;
                Line(board, y - 15f);
            }
            Row("Normal", new TacSimAct { Label = "Sign on", Command = "example", Names = "signs the First Captain charter for the Drift Barge 31" }, "Give the ship a name first.");
            Row("Spending", new TacSimAct { Label = "Lease rig", Command = "example", Price = "1,400 cr", Total = "6,400 cr", Names = "leases Rig 1 into your bay for 1,400 cr and holds a deposit of 5,000 cr" },
                "The Drift Barge 31 has no vehicle bay; the Co-op office in Ceres Freeport fits one.");
            Row("Destructive", new TacSimAct { Label = "Cancel order 4", Command = "example", Kind = TacSimKitKind.Destructive, Asks = "Confirm cancel", Names = "cancels works order 4" },
                "Order 4 is being carried out at the counter; it cannot be changed now.");
            Row("Quest", new TacSimAct { Label = "Accept quest", Command = "example", Kind = TacSimKitKind.Quest, Names = "takes the quest" }, "The quest log is full.");

            Say(board, "LONG NAMES: THE NAME IS CUT, THE PRICE NEVER", 32f, 648f, 11, FontStyle.Bold, TacSimPalette.TextOff);
            void One(string name, TacSimAct act, float x, float top, float width, float height, TacSimKitState state = TacSimKitState.Rest)
            {
                var button = new TacSimKitButton(board, name, font, desk, height);
                button.Pose(act, state, timeLeft: 5f / 8f);
                button.LayOut(width);
                button.Root.anchoredPosition = new Vector2(x, -top);
            }
            var drill = new TacSimAct { Label = "Drill: Belt Gunnery Qualification, second seat", Command = "example", Price = "120 cr", Names = "books the drill Belt Gunnery Qualification, second seat, for 120 cr" };
            One("Kit_LongName", drill, 32f, 672f, 250f, TacSimKitButton.Normal);
            One("Kit_LongDeed", new TacSimAct { Label = "Buy", Command = "example", Price = "1,240 cr", OutWords = "Sent: buy 12 anti-armor missiles, canistered", Names = "buys 12 anti-armor missiles, canistered, from Margit Søndergaard-Achebe for 1,240 cr" },
                32f, 730f, 250f, TacSimKitButton.Wide, TacSimKitState.Armed);
            One("Kit_Wide", new TacSimAct { Label = "Top up 5 t reaction mass", Command = "example", Price = "200 cr" }, 314f, 672f, 330f, TacSimKitButton.Wide);
            One("Kit_WideSent", new TacSimAct { Label = "Load more listings", OutWords = "Loading more...", Command = "example" }, 314f, 722f, 330f, TacSimKitButton.Wide, TacSimKitState.Sent);
            One("Kit_Primary", new TacSimAct { Label = "Accept quest", Command = "example", Kind = TacSimKitKind.Quest }, 314f, 772f, 160f, TacSimKitButton.Primary);
            One("Kit_InCard", new TacSimAct { Label = "Accept", Command = "example", Price = "+300 cr" }, 490f, 772f, 200f, TacSimKitButton.InCard);
            One("Kit_InRow", new TacSimAct { Label = "Try again", Command = "example" }, 490f, 814f, 200f, TacSimKitButton.InRow);

            Say(board, "MARKS, KEYS AND SHAPES", 700f, 648f, 11, FontStyle.Bold, TacSimPalette.TextOff);
            float x0 = 700f;
            foreach (TacSimMark mark in Enum.GetValues(typeof(TacSimMark)))
            {
                if (mark == TacSimMark.None) continue;
                var box = TacSimMarkBox.Make(board, font);
                TacSimMarkBox.Show(box, mark);
                box.anchoredPosition = new Vector2(x0, -674f);
                x0 += 34f;
            }
            x0 = 700f;
            foreach (var (key, size, ink) in new[] { ("E", 22f, (Color?)null), ("Enter", 22f, null), ("E", 34f, null), ("E", 34f, TacSimPalette.Amber), ("E", 34f, TacSimPalette.Red) })
            {
                var cap = TacSimBarParts.Cap(board, font, key, out float wide, size, ink);
                TacSimKitWords.Stand(cap, x0, 712f, wide, size);
                x0 += wide + 12f;
            }
            x0 = 700f;
            foreach (TacSimBarParts.Shape shape in Enum.GetValues(typeof(TacSimBarParts.Shape)))
            {
                var image = TacSimBarParts.Box(board, $"Shape_{shape}").gameObject.AddComponent<Image>();
                image.sprite = TacSimBarParts.Of(shape);
                image.color = TacSimPalette.Text;
                TacSimKitWords.Stand(image.rectTransform, x0, 766f, 16f, 16f);
                x0 += 30f;
            }

            Say(board, "BUTTONS OF THE OLDER WINDOWS, ARMED AND SENT", 1080f, 648f, 11, FontStyle.Bold, TacSimPalette.TextOff);
            x0 = 1080f;
            foreach (var (label, color, armed, sent) in new[]
            {
                ("CONFIRM BUY 1", new Color(0.14f, 0.52f, 0.36f), true, false), ("CONFIRM (600.00cr)", new Color(0.18f, 0.36f, 0.50f), true, false),
                ("CONFIRM CANCEL", new Color(0.50f, 0.18f, 0.20f), true, false), ("SENT", new Color(0.18f, 0.36f, 0.50f), false, true),
            })
            {
                var box = TacSimBarParts.Box(board, "Old");
                TacSimKitWords.Stand(box, x0, 672f, 112f, 26f);
                var button = box.gameObject.AddComponent<Button>();
                TacSimUiTheme.ApplyButtonChrome(box.gameObject.AddComponent<Image>(), button, color);
                var words = TacSimFonts.CreateText(box, "Text", font, label, 12, FontStyle.Bold, TextAnchor.MiddleCenter, Color.white);
                TacSimBarParts.Place(words.rectTransform, Vector2.zero, Vector2.one, new Vector2(4f, 0f), new Vector2(-4f, 0f));
                button.interactable = !sent;
                TacSimKitLook.Dress(button, armed, sent, () => 5f / 8f);
                x0 += 122f;
            }
        }
    }
}
#endif
