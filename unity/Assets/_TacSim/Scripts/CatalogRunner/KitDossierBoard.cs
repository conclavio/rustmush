#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System.Linq;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The parts of the kit that the dossier brought, in all their states: a row that steps, colors to pick from, dots, and a box for a long text. All of it is a sample.</summary>
    internal static class KitDossierBoard
    {
        internal const string Title = "Parts of the dossier";
        private const string Short = "Walks like someone used to low spin. Counts every gram and says so.";
        private static readonly string Long = string.Join(" ", Enumerable.Range(1, 12).Select(i => $"Part {i}: the left glove is older than the right, and whoever asks about it hears of a jammed hatch on a cold pad."));

        private static TacSimKitTextArea _written;

        private static void Caption(Transform on, string words, float x, float y, float width = 400f)
        {
            var text = TacSimBarParts.Word(on, TacSimFonts.Base, words.ToUpperInvariant(), 11, FontStyle.Bold, TextAnchor.UpperLeft, TacSimPalette.TextOff);
            TacSimFonts.Wear(text, TacSimFace.Label);
            TacSimKitWords.Stand(text.rectTransform, x, y, width, 14f);
        }

        internal static void Dossier(ScreenStage stage)
        {
            var board = KitBoard.Screen(stage, Title);
            Cycles(board, 32f, 96f);
            Swatches(board, 32f, 340f);
            Dots(board, 32f, 720f);
            Areas(board, 480f, 96f);
        }

        /// <summary>A press into the long box. The engine gives it the keys at the end of the frame.</summary>
        internal static void Focus(ScreenStage stage)
        {
            _written.Root.gameObject.AddComponent<TacSimKitListFrame>().On = _written.Follow;
            _written.Input.Select();
            _written.Input.ActivateInputField();
        }

        /// <summary>Somebody pastes at the end of the long text, and the pane goes there. Some words before the cursor are picked.</summary>
        internal static void Write(ScreenStage stage)
        {
            _written.Input.MoveTextEnd(shift: false);
            _written.Input.Paste(" And one thing\r\nmore.");
            _written.Input.selectionAnchorPosition = _written.Input.text.Length - 60;
        }

        private static void Cycles(RectTransform board, float x, float y)
        {
            Caption(board, "Rows that step", x, y);
            float row = y + 22f;
            void Cycle(string label, string value, int at, int count, string aside = null)
            {
                var cycle = new TacSimKitCycle(board, $"KitCycle_{label}", TacSimFonts.Base, _ => { });
                row += cycle.Show(label, value, at, count, 388f, aside);
                cycle.Root.anchoredPosition = new Vector2(x, -row + TacSimKitCycle.High);
            }
            Cycle("Face and skin", "Fair skin", 0, 3);
            Cycle("Hairstyle", "Medium Tousled", 7, 8);
            Cycle("Bangs", "On", 1, 2, "shows with style 3");
            Cycle("One alone", "Standard", 0, 1);
        }

        private static void Swatches(RectTransform board, float x, float y)
        {
            var hair = TacSimAvatarProfile.HairSwatches.Select(one => one.Color).ToList();
            var suit = TacSimAvatarProfile.PrimarySwatches.Select(one => one.Color).ToList();
            void Row(string caption, System.Collections.Generic.IReadOnlyList<Color> colors, int? picked, string first = null)
            {
                Caption(board, caption, x, y);
                var swatches = new TacSimKitSwatches(board, $"KitSwatches_{y:0}", TacSimFonts.Base, _ => { }, first);
                swatches.Show(colors, picked, 388f);
                swatches.Root.anchoredPosition = new Vector2(x, -y - 24f);
                y += 72f;
            }
            Row("Twelve colors, a dark one is picked", hair, 1);
            Row("The same, and a light one", hair, 7);
            Row("With words before them", hair, TacSimKitSwatches.First, "As the roots");
            Row("With words, and a color is picked", hair, 11, "As the roots");
            Row("Eight, and the picked color is none of them", suit, null);
        }

        private static void Dots(RectTransform board, float x, float y)
        {
            Caption(board, "Dots: 3, 5, 0 of 5, and one that nobody told", x, y);
            int at = 0;
            foreach (int? value in new int?[] { 3, 5, 0, null })
            {
                var dots = new TacSimKitDots(board, $"KitDots_{at}");
                dots.Show(value, 5);
                dots.Root.anchoredPosition = new Vector2(x + at++ * 96f, -y - 26f);
            }
        }

        private static void Areas(RectTransform board, float x, float y)
        {
            TacSimKitTextArea Area(string caption, string stored, string typed, float room, float column)
            {
                Caption(board, caption, x + column, y);
                var area = new TacSimKitTextArea(board, $"KitArea_{y:0}_{column:0}", TacSimFonts.Base);
                area.Tell(stored);
                if (typed != null) area.Input.text = typed;
                area.LayOut("Your own words", 342f, room);
                area.Root.anchoredPosition = new Vector2(x + column, -y - 22f);
                return area;
            }
            Area("Empty", null, null, 300f, 0f);
            Area("As the server has it", Short, null, 300f, 374f);
            y += 176f;
            Area("Changed", Short, $"{Short} Keeps a patch kit in every pocket.", 300f, 0f);
            Area("As high as its lines", Long.Substring(0, 420), null, 300f, 374f);
            y += 240f;
            _written = Area("Long, and somebody writes at its end", Long, null, 170f, 0f);
            Area("No letter more goes in", string.Concat(Enumerable.Repeat(Long + " ", 20)).Substring(0, TacSimKitTextArea.Most), null, 170f, 374f);
        }
    }
}
#endif
