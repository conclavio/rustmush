using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>What the frame of the target says, in plain text.</summary>
    internal sealed class TacSimTargetCard
    {
        /// <summary>Who or what it is of. The acts belong to it, so another one with the same words is another card.</summary>
        public WorldInteractable Of;
        public TacSimMark Mark;
        /// <summary>The next step of the quest is at this thing. It has the diamond, which is for places.</summary>
        public bool IsQuestPlace;
        public string Name = string.Empty;
        public string Line = string.Empty;
        public string Distance = string.Empty;
        /// <summary>Why it is shut now, or null.</summary>
        public string Reason;
        /// <summary>It gets the red line around it.</summary>
        public bool IsBlocked;
        /// <summary>The distance says so too.</summary>
        public bool IsShut;
        public List<TacSimAct> Acts = new List<TacSimAct>();
        /// <summary>What the acts go by beside their words, such as the key of a quest.</summary>
        public string About = string.Empty;

        internal bool Says(TacSimTargetCard other) =>
            other != null && ReferenceEquals(Of, other.Of) && Mark == other.Mark && IsQuestPlace == other.IsQuestPlace && IsBlocked == other.IsBlocked && IsShut == other.IsShut &&
            Name == other.Name && Line == other.Line && Distance == other.Distance && Reason == other.Reason && About == other.About &&
            Acts.Select(Said).SequenceEqual(other.Acts.Select(Said));

        private static (string, string, string, bool) Said(TacSimAct act) => (act.Label, act.Command, act.Reason, act.IsOn);
    }

    /// <summary>
    /// The frame of the person or the thing that the player picked while they walk (`docs/interface/12-unity-hud-second-round.md`, boards
    /// Frame-place and Frame-states-1). It stands at the top in the middle of the view. The old card at the left serves docking, space, the
    /// arena and the replay.
    /// </summary>
    internal sealed class TacSimTargetFrame
    {
        internal const string ObjectName = "TargetFrame";
        internal const float Width = 400f;
        internal const float Top = 125f;
        private const float Side = 12f, Above = 10f, Below = 12f, Between = 9f, ActGap = 6f, ClearSize = 24f;
        private const float NameLine = 21f, WordLine = 18f, FarLine = 16f;
        private const float DiamondSize = 13f;
        private const int MostActs = 6;

        private readonly RectTransform _root;
        private readonly TacSimChrome _chrome;
        private readonly RectTransform _mark;
        private readonly Image _diamond;
        private readonly Text _name, _line, _far;
        private readonly RectTransform _clear;
        private readonly TacSimKitButton[] _acts;
        private readonly TacSimKitLine _reason;
        private readonly TacSimKitDesk _desk;
        private bool _isHidden;
        private bool _draws;

        /// <param name="send">Sends the line of an act.</param>
        /// <param name="whyNot">Why nothing can be sent now, or null.</param>
        public TacSimTargetFrame(Transform hud, Font font, Action<string> send, Func<string> whyNot)
        {
            _root = TacSimBarParts.Box(hud, ObjectName);
            var fill = _root.gameObject.AddComponent<Image>();
            TacSimUiTheme.ApplyPanelChrome(fill, TacSimPalette.PanelFill);
            _chrome = fill.GetComponent<TacSimChrome>();

            _mark = TacSimMarkBox.Make(_root, font);
            _diamond = TacSimBarParts.Box(_root, "Diamond").gameObject.AddComponent<Image>();
            _diamond.sprite = TacSimBarParts.Of(TacSimBarParts.Shape.Diamond);
            _diamond.color = TacSimPalette.Amber;
            _diamond.raycastTarget = false;
            _name = Words(font, 17, TacSimFace.Title, TacSimPalette.Text);
            _line = Words(font, 13, TacSimFace.Body, TacSimPalette.TextSecondary);
            _far = Words(font, 12, TacSimFace.Code, TacSimPalette.TextMuted);

            var clear = TacSimBarParts.Flat(_root, "ClearTarget", () => OnClear?.Invoke());
            _clear = (RectTransform)clear.transform;
            var cross = TacSimBarParts.Word(_clear, font, "×", 17, FontStyle.Normal, TextAnchor.MiddleCenter, TacSimPalette.TextMuted);
            TacSimFonts.Wear(cross, TacSimFace.Body);
            TacSimBarParts.Place(cross.rectTransform, Vector2.zero, Vector2.one, Vector2.zero, Vector2.zero);

            _desk = new TacSimKitDesk(send, whyNot, () => IsShown);
            _acts = Enumerable.Range(1, MostActs).Select(number => new TacSimKitButton(_root, $"TargetAct{number}", font, _desk, TacSimKitButton.InCard, ownLine: false)).ToArray();
            _reason = new TacSimKitLine(_root, font);
            // After the buttons, so that they have their new words when they get their places.
            _desk.OnChanged += LayOut;
            _root.gameObject.SetActive(false);
        }

        /// <summary>The player took the target away.</summary>
        public event Action OnClear;

        /// <summary>What the frame shows, or null.</summary>
        internal TacSimTargetCard Card { get; private set; }
        public bool IsShown => _root != null && _root.gameObject.activeSelf;

        private Text Words(Font font, int size, TacSimFace face, Color color)
        {
            var text = TacSimBarParts.Word(_root, font, string.Empty, size, FontStyle.Normal, TextAnchor.UpperLeft, color);
            TacSimFonts.Wear(text, face);
            text.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(text);
            return text;
        }

        /// <summary>Draws the card, and nothing when it says the same as before.</summary>
        public void Show(TacSimTargetCard card)
        {
            // The connection may have gone since, and then the acts look different without a word of the card.
            _desk.Tick();
            _root.gameObject.SetActive(!_isHidden);
            if (card.Says(Card)) return;
            if (Card != null && !ReferenceEquals(Card.Of, card.Of)) _desk.Forget();
            Card = card;
            _draws = true;
            for (int i = 0; i < _acts.Length; i++) _acts[i].Show(i < card.Acts.Count ? card.Acts[i] : null);
            _draws = false;
            LayOut();
        }

        public void Hide()
        {
            _root.gameObject.SetActive(false);
            if (Card == null) return;
            Card = null;
            _desk.Forget();
        }

        /// <summary>The player hid the HUD, or shows it again.</summary>
        public void SetHidden(bool hidden)
        {
            _isHidden = hidden;
            _root.gameObject.SetActive(!hidden && Card != null);
        }

        private float _side = TacSimFrameLayout.TrackerWidth;

        /// <summary>It stands in the middle of what is left beside the tracker, or beside a side panel.</summary>
        internal void StandBeside(float side)
        {
            if (_side == side) return;
            _side = side;
            LayOut();
        }

        private void LayOut()
        {
            if (_root == null || Card == null || _draws) return;
            bool hasMark = Card.Mark != TacSimMark.None;
            TacSimMarkBox.Show(_mark, Card.Mark);
            TacSimKitWords.Stand(_mark, Side, Above, TacSimMarkBox.Size, TacSimMarkBox.Size);
            bool hasDiamond = !hasMark && Card.IsQuestPlace;
            _diamond.gameObject.SetActive(hasDiamond);
            float inBox = (TacSimMarkBox.Size - DiamondSize) * 0.5f;
            TacSimKitWords.Stand(_diamond.rectTransform, Side + inBox, Above + inBox, DiamondSize, DiamondSize);
            _chrome.Wear(new TacSimSkin(TacSimPalette.PanelFill, Card.IsBlocked ? TacSimPalette.Red : TacSimPalette.OnPanel(TacSimPalette.Cyan, 0.50f)));
            TacSimKitWords.Stand(_clear, Width - Side - ClearSize, Above, ClearSize, ClearSize);

            float x = hasMark || hasDiamond ? Side + TacSimMarkBox.Size + 10f : Side;
            float room = Width - Side - ClearSize - 10f - x;
            float y = Above;
            void Put(Text text, string says, float line)
            {
                bool any = !string.IsNullOrEmpty(says);
                text.gameObject.SetActive(any);
                if (!any) return;
                float height = line * TacSimKitWords.Lines(text, says, room);
                TacSimKitWords.Stand(text.rectTransform, x, y, room, height);
                y += height + 1f;
            }
            Put(_name, Card.Name, NameLine);
            Put(_line, Card.Line, WordLine);
            _far.color = Card.IsShut ? TacSimPalette.Red : TacSimPalette.TextMuted;
            Put(_far, Card.Distance, FarLine);
            y = Mathf.Max(y, Above + ClearSize);

            float at = Side;
            float right = Width - Side;
            y += Between;
            bool any = false;
            foreach (var act in _acts)
            {
                if (!act.Root.gameObject.activeSelf) continue;
                act.LayOut(right - Side);
                float wide = act.Root.sizeDelta.x;
                if (any && at + wide > right)
                {
                    at = Side;
                    y += TacSimKitButton.InCard + ActGap;
                }
                TacSimKitWords.Stand(act.Root, at, y, wide, TacSimKitButton.InCard);
                at += wide + ActGap;
                any = true;
            }
            if (any) y += TacSimKitButton.InCard;

            // An act that is off for a reason of its own says it here too: its button has no line under it.
            string why = Card.Reason ?? (Card.Acts.Exists(act => act.Command != null) ? _desk.WhyNot : null) ??
                Card.Acts.Find(act => !act.IsOn && !string.IsNullOrEmpty(act.Reason))?.Reason;
            float high = _reason.Show(why, Card.IsBlocked ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason, Width - 2f * Side);
            if (high > 0f)
            {
                if (any) y += Between;
                TacSimKitWords.Stand(_reason.Root, Side, y, Width - 2f * Side, high);
                y += high;
            }
            y += Below;
            var place = new Vector2(0.5f, 1f);
            float middle = TacSimFrameLayout.MiddleOf(0f, _side);
            TacSimBarParts.Place(_root, place, place, new Vector2(middle - Width * 0.5f, -Top - y), new Vector2(middle + Width * 0.5f, -Top));
        }

        // ---- For the tests ----------------------------------------------------------------------------------

        private static string LabelOf(TacSimKitButton act) => act.Button.GetComponentInChildren<Text>(true).text;
        private IEnumerable<TacSimKitButton> ActsShown => _acts.Where(act => IsShown && act.Root.gameObject.activeSelf);

        /// <summary>The labels of the acts in their order. One that is off has a minus before it.</summary>
        internal string[] ActWords => ActsShown.Select(act => (act.Button.interactable ? string.Empty : "-") + LabelOf(act)).ToArray();
        internal string ReasonShown => IsShown && _reason.Root.gameObject.activeSelf ? _reason.Root.GetComponentInChildren<Text>(true).text : string.Empty;

        /// <summary>Presses the act with this label, or answers false when there is none or it is off.</summary>
        internal bool Press(string label)
        {
            var act = ActsShown.FirstOrDefault(one => LabelOf(one) == label);
            if (act == null || !act.Button.interactable) return false;
            act.Button.onClick.Invoke();
            return true;
        }

        internal void PressClear() => _clear.GetComponent<Button>().onClick.Invoke();
    }
}
