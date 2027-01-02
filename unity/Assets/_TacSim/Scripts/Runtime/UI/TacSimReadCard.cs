using System;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// What others read when they look at the player, in the order in which the game prints it: the line of the game about the saved look, and the player's own
    /// words in a box that can be written in. The box keeps what is typed until it is saved or another character plays.
    /// </summary>
    internal sealed class TacSimReadCard
    {
        internal const string SaveId = "words:save";
        internal const string NotTold = "The game has not told your words yet.", Empty = "You have written none.";
        private const float Gap = 10f;

        private readonly TacSimKitBlock _block;
        private readonly TacSimLookDraft _look;
        private readonly Func<string, string> _refusalOf;

        internal TacSimReadCard(RectTransform into, Font font, TacSimDossier window, TacSimLookDraft look)
        {
            _look = look;
            _refusalOf = window.Refusals.Of;
            _block = new TacSimKitBlock(into, "ReadCard", font, window.Acts);
            _block.Foot.SaysWhyNot = false;
            Words = new TacSimKitTextArea(_block.Root, "OwnWords", font);
        }

        /// <summary>The box for the player's own words.</summary>
        internal TacSimKitTextArea Words { get; }
        internal TacSimKitBlock Block => _block;

        internal static TacSimAct ActOf(TacSimKitTextArea words, bool isTold)
        {
            string goes = words.Goes;
            var act = new TacSimAct { Id = SaveId, Label = words.IsChanged && goes.Length == 0 ? "Clear description" : "Save description", GoesOnce = true };
            if (!isTold) act.Reason = NotTold;
            else if (!words.IsChanged) act.Reason = TacSimLookWords.Unchanged;
            else if (words.IsTooLong) act.Reason = $"The game takes {TacSimTradeWords.Count(TacSimKitTextArea.Most)} letters at most.";
            else act.Command = "@desc me=" + goes;
            return act;
        }

        /// <param name="room">What the card may have before the column has to scroll. The box takes what is left of it, and is never too low to write in.</param>
        /// <returns>Its height.</returns>
        internal float Draw(float y, float width, float room)
        {
            _block.Begin(width);
            _block.Label("What others read");
            void Line(string words, Color ink, float under) => _block.Y += _block.Pen.Text(words, TacSimKitBlock.Pad, _block.Y, _block.Room, ink: ink) + under;
            bool isOther = _look.IsLineTold && _look.Rests == TacSimLookStand.Changed;
            Line($"The line of the game, about the saved look{(isOther ? ". The look on the screen is changed and not saved." : string.Empty)}", TacSimPalette.TextMuted, 2f);
            Line(!_look.IsLineTold ? "Loading..." : _look.Line ?? TacSimLookWords.NoLine, TacSimPalette.Text, Gap);

            Words.Hint = _look.IsOwnTold ? Empty : NotTold;
            float top = _block.Y;
            _block.Y += TacSimKitTextArea.LabelHigh;
            if (Words.IsFull) _block.Y += TacSimPagePen.Body + 2f;
            _block.Foot.Button(ActOf(Words, _look.IsOwnTold), height: TacSimKitButton.InCard);
            _block.Foot.Why(_refusalOf(SaveId), TacSimKitLine.Tone.Refused);
            float without = _block.High();
            _block.Foot.ButtonOf(SaveId).OnRaised = true;
            float box = Words.LayOut("Your own words", _block.Room, room - without) - TacSimKitTextArea.LabelHigh;
            Words.Root.anchoredPosition = new Vector2(TacSimKitBlock.Pad, -top);
            if (Words.IsFull) _block.Pen.Text("The box takes no more letters.", TacSimKitBlock.Pad, top + TacSimKitTextArea.LabelHigh + box + 2f, _block.Room, ink: TacSimPalette.TextMuted);
            _block.Place(0f, y, without + box);
            return without + box;
        }
    }
}
