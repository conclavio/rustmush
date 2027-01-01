using System;
using System.Linq;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The band of the quest over all pages of the sailing plan: what the quest wants now, and its one act. The tracker stands behind the window.
    /// It looks as the band over the Exchange does (<see cref="TacSimTradeCallView"/>), and says the same (<see cref="TacSimTradeCall.OnSailing"/>).
    /// </summary>
    internal sealed class TacSimSailingCall : ITacSimSailingBand
    {
        /// <summary>The name of the band and of its button in the scene.</summary>
        internal const string Name = "SailingCall", ActName = "SailingCallAct";
        private const float Least = TacSimTradeCallView.Least, Side = 12f, Over = 7f, Gap = 12f, Diamond = TacSimKitTable.DiamondSize, LineHigh = 19f, UnderWords = 4f, RowHeight = Least - 2f * Over;
        private static readonly string Amber = HexOf(TacSimPalette.Amber);

        private readonly TacSimHudController _hud;
        private readonly TacSimKitDesk _desk;
        private readonly RectTransform _root;
        private readonly Image _mark;
        private readonly TacSimPanelText _says;
        private readonly TacSimKitLine[] _lines;
        private (string Id, float X) _stood;

        internal TacSimSailingCall(TacSimHudController hud, RectTransform into, Font font)
        {
            _hud = hud;
            _desk = new TacSimKitDesk(Send, () => hud.WhyNothingGoes, () => hud.Terminal.IsSeen);
            // The line of an act can come or go, and then the band has another height and the page another place.
            _desk.OnChanged += () => hud.Sailing?.Draw();
            _root = TacSimLogPanel.Framed(into, Name, 4f, TacSimPalette.QuestFill, TacSimPalette.OnPanel(TacSimPalette.Amber, 0.40f));
            _root.GetComponent<Image>().raycastTarget = false;
            _mark = TacSimBarParts.Box(_root, "Mark").gameObject.AddComponent<Image>();
            _mark.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Diamond);
            _mark.color = TacSimPalette.Amber;
            _mark.raycastTarget = false;
            _says = new TacSimPanelText(_root, font, 13, LineHigh, TacSimFace.Body, TacSimPalette.Text, isMarkup: true);
            _lines = new[] { new TacSimKitLine(_root, font), new TacSimKitLine(_root, font) };
            Button = new TacSimKitButton(_root, ActName, font, _desk, TacSimKitButton.InRow, ownLine: false);
        }

        private static string HexOf(Color32 color) => $"{color.r:X2}{color.g:X2}{color.b:X2}";

        /// <summary>What it says now, or null.</summary>
        internal TacSimTradeCall Call { get; private set; }
        internal TacSimKitButton Button { get; }

        public string Words => Call == null ? string.Empty : string.Join("\n", new[] { Plain, Call.Trouble, Button.Says, Button.Line }.Where(line => !string.IsNullOrEmpty(line)));
        private string Plain => Call.Title.Length > 0 ? $"{Call.Title} · {Call.Words}" : Call.Words;

        /// <summary>Sends the line of its act. What is done outside of the window closes it first.</summary>
        internal void Send(string line)
        {
            if (line == "+ship/leave" || line == TacSimRecoverRig.Command) _hud.CloseTradeTerminal();
            _hud.SendCommand(line);
        }

        public float Draw(TacSimSailingPage page, float width)
        {
            Call = TacSimTradeCall.OnSailing(_hud, page);
            if (Call == null)
            {
                Button.Show(null);
                _stood = default;
                return 0f;
            }
            var act = Call.Act;
            float wide = act != null ? Button.WidthFor(act) : 0f, at = width - Side - wide, left = Side + Diamond + Gap;
            // Another act under the pointer takes no press for a moment, such as the second click of a double one.
            var stands = act != null ? (act.Id, at) : default;
            if (act != null && (stands.Item1 != _stood.Id || Mathf.Abs(stands.Item2 - _stood.X) > 0.5f)) _desk.RowsMoved();
            _stood = stands;
            Button.Show(act, wide);
            Button.Root.anchoredPosition = new Vector2(at, -Over);

            string title = MushProtocol.EscapeUnityRichText(Call.Title), words = MushProtocol.EscapeUnityRichText(Call.Words);
            _says.Say(title.Length > 0 ? $"<b><color=#{Amber}>{title}</color></b> · {words}" : words, TacSimPalette.Text);
            float room = (act != null ? at - Gap : width - Side) - left, height = _says.LayOut(left, Over, room, null), top = Over;
            // One line stands beside the middle of the button.
            if (height <= LineHigh) _says.LayOut(left, top = Over + (RowHeight - LineHigh) * 0.5f, room, null);
            TacSimKitWords.Stand(_mark.rectTransform, Side, Mathf.Floor(top + (LineHigh - Diamond) * 0.5f), Diamond, Diamond);
            float y = top + height;
            foreach (var (line, says, tone) in new[] { (_lines[0], Call.Trouble, TacSimKitLine.Tone.Refused), (_lines[1], Button.Line, TacSimKitLine.Tone.Reason) })
            {
                float high = line.Show(says, tone, room);
                if (high <= 0f) continue;
                line.Root.anchoredPosition = new Vector2(left, -y - UnderWords);
                y += UnderWords + high;
            }
            height = Mathf.Ceil(Mathf.Max(Least, y + (y > Over + RowHeight ? Over : 0f)));
            TacSimKitChoices.Place(_root, 0f, 0f, width, height);
            return height;
        }
    }
}
