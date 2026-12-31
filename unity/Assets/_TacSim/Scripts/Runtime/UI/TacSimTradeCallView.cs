using System;
using System.Linq;
using TacSim.Net;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The band of the quest over the views of the Exchange (board Exchange): a diamond, the name of the quest, what it wants, and its one act. What is
    /// in the way stands under the words, whole. The band gets as high as its words need.
    /// </summary>
    internal sealed class TacSimTradeCallView : ITacSimTradeCall
    {
        /// <summary>The name of the band and of its button in the scene.</summary>
        internal const string Name = "TradeCall", ActName = "TradeCallAct";
        internal const float Least = 44f;
        private const float Side = 12f, Over = 7f, Gap = 12f, Mark = TacSimKitTable.DiamondSize, Line = 19f, UnderWords = 4f, RowHeight = Least - 2f * Over;

        private static readonly string Amber = HexOf(TacSimPalette.Amber);

        private readonly TacSimHudController _hud;
        private readonly TacSimKitDesk _desk;
        private readonly RectTransform _root;
        private readonly Image _mark;
        private readonly TacSimPanelText _says;
        private readonly TacSimKitLine _trouble, _why;
        private readonly TacSimKitButton _button;
        private TacSimTradeCall _call;
        private (string Id, float X) _stood;
        private (TacSimTradeView View, float Width) _drawn;
        /// <summary>Where the words began at the last draw.</summary>
        private float _top = Over;

        /// <param name="send">Sends the line of an act.</param>
        internal TacSimTradeCallView(TacSimHudController hud, RectTransform into, Font font, Action<string> send)
        {
            _hud = hud;
            _desk = new TacSimKitDesk(send, () => hud.WhyNothingGoes, () => hud.Terminal.IsSeen);
            // The line of an act can come or go, and then the band has another height.
            _desk.OnChanged += Redraw;
            _root = TacSimLogPanel.Framed(into, Name, 4f, TacSimPalette.QuestFill, TacSimPalette.OnPanel(TacSimPalette.Amber, 0.40f));
            _root.GetComponent<Image>().raycastTarget = false;
            _root.anchorMin = _root.anchorMax = _root.pivot = Vector2.up;
            _root.gameObject.AddComponent<TacSimTradeCallClock>().On = this;
            _mark = TacSimBarParts.Box(_root, "Mark").gameObject.AddComponent<Image>();
            _mark.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Diamond);
            _mark.color = TacSimPalette.Amber;
            _mark.raycastTarget = false;
            _says = new TacSimPanelText(_root, font, 13, Line, TacSimFace.Body, TacSimPalette.Text, isMarkup: true);
            _trouble = new TacSimKitLine(_root, font);
            _why = new TacSimKitLine(_root, font);
            _button = new TacSimKitButton(_root, ActName, font, _desk, TacSimKitButton.InRow, ownLine: false);
        }

        private static string HexOf(Color32 color) => $"{color.r:X2}{color.g:X2}{color.b:X2}";

        /// <summary>What it says now, or null.</summary>
        internal TacSimTradeCall Call => _call;
        /// <summary>The label of its act, also while it is on its way, or nothing.</summary>
        internal string ActLabel => _button.Label;
        internal TacSimKitButton Button => _button;

        public string Words => _call == null ? string.Empty : string.Join("\n", new[] { Plain, _call.Trouble, _button.Says, _button.Line }.Where(line => !string.IsNullOrEmpty(line)));

        private string Plain => _call.Title.Length > 0 ? $"{_call.Title} · {_call.Words}" : _call.Words;

        public float Draw(TacSimTradeView view, float width)
        {
            _drawn = (view, width);
            _call = TacSimTradeCall.Of(_hud, view);
            if (_call == null)
            {
                _button.Show(null);
                _stood = default;
                return 0f;
            }
            float wide = _call.Act != null ? _button.WidthFor(_call.Act) : 0f, at = width - Side - wide, left = Side + Mark + Gap;
            // Another act under the pointer takes no press for a moment, such as the second click of a double one.
            var stands = _call.Act != null ? (_call.Act.Id, at) : default;
            if (_call.Act != null && (stands.Item1 != _stood.Id || Mathf.Abs(stands.Item2 - _stood.X) > 0.5f)) _desk.RowsMoved();
            _stood = stands;
            _button.Show(_call.Act, wide);
            // It keeps its place at the top while the band grows.
            _button.Root.anchoredPosition = new Vector2(at, -Over);

            string title = MushProtocol.EscapeUnityRichText(_call.Title), words = MushProtocol.EscapeUnityRichText(_call.Words);
            _says.Say(title.Length > 0 ? $"<b><color=#{Amber}>{title}</color></b> · {words}" : words, TacSimPalette.Text);
            float room = (_call.Act != null ? at - Gap : width - Side) - left;
            float height = _says.LayOut(left, _top, room, null);
            // One line stands beside the middle of the button.
            float top = height <= Line ? Over + (RowHeight - Line) * 0.5f : Over;
            if (top != _top) _says.LayOut(left, _top = top, room, null);
            TacSimKitWords.Stand(_mark.rectTransform, Side, Mathf.Floor(top + (Line - Mark) * 0.5f), Mark, Mark);
            float y = top + height;
            foreach (var (line, says, tone) in new[] { (_trouble, _call.Trouble, TacSimKitLine.Tone.Refused), (_why, _button.Line, TacSimKitLine.Tone.Reason) })
            {
                float high = line.Show(says, tone, room);
                if (high <= 0f) continue;
                line.Root.anchoredPosition = new Vector2(left, -y - UnderWords);
                y += UnderWords + high;
            }
            height = Mathf.Max(Least, y + (y > Over + RowHeight ? Over : 0f));
            _root.anchoredPosition = Vector2.zero;
            _root.sizeDelta = new Vector2(width, height);
            return height;
        }

        /// <summary>The reason of an act that is off can say how long that still takes, and so can the words. For those the band alone is drawn again.</summary>
        internal void Tick()
        {
            if (_call?.Act?.Reason != null) Redraw();
            else if (_call is { CountsDown: true } && IsSeen)
            {
                float height = _root.sizeDelta.y;
                if (Draw(_drawn.View, _drawn.Width) != height) Redraw();
            }
        }

        private bool IsSeen => _hud.Terminal != null && _hud.Terminal.IsSeen;

        private void Redraw()
        {
            if (IsSeen) _hud.Exchange.Draw();
        }
    }

    /// <summary>Tells the band of each second.</summary>
    internal sealed class TacSimTradeCallClock : MonoBehaviour
    {
        internal TacSimTradeCallView On;
        private float _next;

        private void LateUpdate()
        {
            if (Time.unscaledTime < _next) return;
            _next = Time.unscaledTime + 1f;
            On?.Tick();
        }
    }
}
