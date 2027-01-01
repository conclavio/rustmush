using System;
using System.Linq;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The band of the quest, as it stands over the Exchange (board Exchange), over the sailing plan and over the works: a diamond, the name of the quest, what it
    /// wants, and its one act. What is in the way stands under the words, whole. The band gets as high as its words need.
    /// </summary>
    internal sealed class TacSimCallBand
    {
        internal const float Least = 44f;
        private const float Side = 12f, Over = 7f, Gap = 12f, Mark = TacSimKitTable.DiamondSize, Line = 19f, UnderWords = 4f, RowHeight = Least - 2f * Over;
        private static readonly string Amber = HexOf(TacSimPalette.Amber);

        private readonly TacSimKitDesk _desk;
        private readonly Image _mark;
        private readonly TacSimPanelText _says;
        private readonly TacSimKitLine _trouble, _why;
        private (string Id, float X) _stood;

        /// <param name="name">Of the band in the scene, and <paramref name="actName"/> of its button.</param>
        /// <param name="send">Sends the line of an act.</param>
        /// <param name="redraw">The line of an act can come or go, and then the band has another height and what is under it another place.</param>
        internal TacSimCallBand(TacSimHudController hud, RectTransform into, Font font, string name, string actName, Action<string> send, Action redraw)
            : this(into, font, name, actName, new TacSimKitDesk(send, () => hud.WhyNothingGoes, () => hud.Terminal.IsSeen)) => _desk.OnChanged += redraw;

        /// <param name="desk">The desk of what is under the band too, so that an act that stands in both has one state. Its owner draws the band when that changes.</param>
        internal TacSimCallBand(RectTransform into, Font font, string name, string actName, TacSimKitDesk desk)
        {
            _desk = desk;
            Root = TacSimLogPanel.Framed(into, name, 4f, TacSimPalette.QuestFill, TacSimPalette.OnPanel(TacSimPalette.Amber, 0.40f));
            Root.GetComponent<Image>().raycastTarget = false;
            _mark = TacSimBarParts.Box(Root, "Mark").gameObject.AddComponent<Image>();
            _mark.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Diamond);
            _mark.color = TacSimPalette.Amber;
            _mark.raycastTarget = false;
            _says = new TacSimPanelText(Root, font, 13, Line, TacSimFace.Body, TacSimPalette.Text, isMarkup: true);
            _trouble = new TacSimKitLine(Root, font);
            _why = new TacSimKitLine(Root, font);
            Button = new TacSimKitButton(Root, actName, font, _desk, TacSimKitButton.InRow, ownLine: false);
        }

        private static string HexOf(Color32 color) => $"{color.r:X2}{color.g:X2}{color.b:X2}";

        internal RectTransform Root { get; }
        internal TacSimKitButton Button { get; }
        /// <summary>What it says now, or null.</summary>
        internal TacSimTradeCall Call { get; private set; }

        internal string Words => Call == null ? string.Empty : string.Join("\n", new[] { Plain, Call.Trouble, Button.Says, Button.Line }.Where(line => !string.IsNullOrEmpty(line)));
        private string Plain => Call.Title.Length > 0 ? $"{Call.Title} · {Call.Words}" : Call.Words;

        /// <returns>Its height, and 0 when there is nothing to say.</returns>
        internal float Draw(TacSimTradeCall call, float width)
        {
            Call = call;
            var act = call?.Act;
            if (call == null)
            {
                Button.Show(null);
                _stood = default;
                return 0f;
            }
            float wide = act != null ? Button.WidthFor(act) : 0f, at = width - Side - wide, left = Side + Mark + Gap;
            // Another act under the pointer takes no press for a moment, such as the second click of a double one.
            var stands = act != null ? (act.Id, at) : default;
            if (act != null && (stands.Item1 != _stood.Id || Mathf.Abs(stands.Item2 - _stood.X) > 0.5f) && !_desk.MovesRows) _desk.RowsMoved();
            _stood = stands;
            Button.Show(act, wide);
            // It keeps its place at the top while the band grows.
            Button.Root.anchoredPosition = new Vector2(at, -Over);

            string title = MushProtocol.EscapeUnityRichText(call.Title), words = MushProtocol.EscapeUnityRichText(call.Words);
            _says.Say(title.Length > 0 ? $"<b><color=#{Amber}>{title}</color></b> · {words}" : words, TacSimPalette.Text);
            float room = (act != null ? at - Gap : width - Side) - left, top = Over, height = _says.LayOut(left, top, room, null);
            // One line stands beside the middle of the button.
            if (height <= Line) _says.LayOut(left, top = Over + (RowHeight - Line) * 0.5f, room, null);
            TacSimKitWords.Stand(_mark.rectTransform, Side, Mathf.Floor(top + (Line - Mark) * 0.5f), Mark, Mark);
            float y = top + height;
            foreach (var (line, says, tone) in new[] { (_trouble, call.Trouble, TacSimKitLine.Tone.Refused), (_why, Button.Line, TacSimKitLine.Tone.Reason) })
            {
                float high = line.Show(says, tone, room);
                if (high <= 0f) continue;
                line.Root.anchoredPosition = new Vector2(left, -y - UnderWords);
                y += UnderWords + high;
            }
            height = Mathf.Ceil(Mathf.Max(Least, y + (y > Over + RowHeight ? Over : 0f)));
            TacSimKitChoices.Place(Root, 0f, 0f, width, height);
            return height;
        }
    }
}
