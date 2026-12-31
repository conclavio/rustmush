using System.Collections.Generic;
using System.Linq;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// A part of the side panel with a column of blocks in it: the body, the acts of a talk, or the foot. It cuts off what has no room,
    /// and scrolls then. It has a canvas of its own, so that a new line in it does not draw the whole HUD again.
    /// </summary>
    internal sealed class TacSimPanelPane
    {
        /// <summary>The words of a talk fade out over this much at the top.</summary>
        private const float FadeHeight = 22f;
        /// <summary>Between a row that is brought into sight and the edge.</summary>
        private const float Reach = 4f;
        /// <summary>The same for a part that its owner brings into sight.</summary>
        private const float Air = 12f;

        private readonly RectTransform _view, _content, _hung;
        private readonly ScrollRect _scroll;
        private readonly Image _fade;
        private readonly bool _growsUp;
        private readonly Dictionary<string, (float Top, float Left, float Right)> _places = new Dictionary<string, (float Top, float Left, float Right)>();
        private float _top, _room, _height;
        private string _broughtUp;

        /// <param name="growsUp">
        /// When it is drawn again it keeps its distance from its lower end, and not the one from its upper end. One that stands at its start
        /// stays there when rows come; only the line of an act that waits, or waits no more, moves it then, so that the button stays in place.
        /// </param>
        internal TacSimPanelPane(Transform panel, string name, Font font, TacSimKitDesk desk, bool growsUp)
        {
            _growsUp = growsUp;
            _view = TacSimBarParts.Box(panel, name);
            _view.gameObject.AddComponent<Image>().color = TacSimBarParts.Clear;
            _view.gameObject.AddComponent<RectMask2D>();
            var canvas = _view.gameObject.AddComponent<Canvas>();
            canvas.vertexColorAlwaysGammaSpace = true;
            _view.gameObject.AddComponent<GraphicRaycaster>();
            _content = TacSimBarParts.Box(_view, "Content");
            _content.anchorMin = _content.anchorMax = _content.pivot = Vector2.up;
            _scroll = TacSimKitScroll.Make(_view, _content);
            _hung = TacSimBarParts.Box(_content, "Hung");
            _hung.anchorMin = _hung.anchorMax = _hung.pivot = Vector2.up;
            Column = new TacSimPanelColumn(_hung, font, desk, growsUp);
            _fade = TacSimBarParts.Box(_view, "Fade").gameObject.AddComponent<Image>();
            _fade.sprite = TacSimLogPanel.FadeSprite;
            _fade.color = TacSimPalette.PanelSolid;
            _fade.raycastTarget = false;
            TacSimBarParts.Place(_fade.rectTransform, Vector2.up, Vector2.one, new Vector2(0f, -FadeHeight), Vector2.zero);
        }

        internal TacSimPanelColumn Column { get; }
        /// <summary>How far down the pane begins in the panel, and how much of it can be seen.</summary>
        internal float Top => _top;
        internal float Room => _room;
        /// <summary>The height of what stands in it.</summary>
        internal float Height => _height;
        /// <summary>How far down it is scrolled.</summary>
        internal float Down => _content.anchoredPosition.y;
        internal bool IsAtEnd => Down >= End - 2f;

        private float End => Mathf.Max(0f, _height - _room);

        /// <summary>Gives it its place, after its column was written and measured.</summary>
        /// <param name="isNew">It has another page now, and begins at its start.</param>
        /// <param name="hangsFromFoot">A talk: its start is its lower end, and it stays there while the reader is there.</param>
        /// <returns>Whether an act lies where it did not, or is new.</returns>
        internal bool Place(float top, float room, float height, bool isNew, bool hangsFromFoot)
        {
            bool atEnd = hangsFromFoot && (isNew || IsAtEnd);
            float down = isNew ? 0f : Down, fromEnd = End - down;
            float shown = _top - Down + _hung.anchoredPosition.y * -1f;
            _top = top;
            _room = room;
            _height = height;
            bool any = height > 0f && room > 0f;
            if (_view.gameObject.activeSelf != any) _view.gameObject.SetActive(any);
            TacSimPanelColumn.Stand(_view, 1f, top, TacSimPanelColumn.Whole, room);
            // What is shorter than the pane stands at its foot in a talk.
            float hung = hangsFromFoot ? Mathf.Max(0f, room - height) : 0f;
            _content.sizeDelta = new Vector2(TacSimPanelColumn.Whole, Mathf.Max(height, room));
            _hung.sizeDelta = new Vector2(TacSimPanelColumn.Whole, height);
            _hung.anchoredPosition = new Vector2(0f, -hung);
            bool keepsFoot = _growsUp && !isNew && (down > 0f || Column.Armed?.Id != _broughtUp);
            float to = atEnd ? End : keepsFoot ? End - fromEnd : down;
            to = Mathf.Clamp(to, 0f, End);
            if (Column.Armed is { } armed && armed.Id != _broughtUp)
            {
                if (armed.Top - Reach < to) to = armed.Top - Reach;
                if (armed.Top + armed.Height + Reach > to + room) to = armed.Top + armed.Height + Reach - room;
                to = Mathf.Clamp(to, 0f, End);
            }
            _broughtUp = Column.Armed?.Id;
            if (_content.anchoredPosition != new Vector2(0f, to)) _content.anchoredPosition = new Vector2(0f, to);
            _fade.gameObject.SetActive(hangsFromFoot && End > 0f && to > 0f);

            float now = _top - to + hung;
            bool moved = false;
            var places = Column.Places.ToList();
            foreach (var (id, at, left, right) in places)
            {
                if (!_places.TryGetValue(id, out var before) || Mathf.Abs(before.Top + shown - at - now) > 0.5f) moved = true;
                // One that grows by no more than the gap lies nowhere where another one was. The words of a price change often.
                else if (left < before.Left - TacSimPanelColumn.Between || right > before.Right + TacSimPanelColumn.Between) moved = true;
            }
            _places.Clear();
            foreach (var (id, at, left, right) in places) _places[id] = (at, left, right);
            return moved;
        }

        internal void ToEnd() => _content.anchoredPosition = new Vector2(0f, End);

        /// <summary>Scrolls no farther than it takes to show this part of the column whole, or its lower end when it is higher than the pane.</summary>
        /// <param name="part">One that <see cref="TacSimPanelColumn.Put"/> has put here.</param>
        internal void BringUp(RectTransform part, float height)
        {
            float top = -part.offsetMax.y - Air, foot = -part.offsetMax.y + height + Air, to = Down;
            if (foot > to + _room) to = foot - _room;
            if (top < to && foot - top <= _room) to = top;
            _content.anchoredPosition = new Vector2(0f, Mathf.Clamp(to, 0f, End));
        }

        /// <summary>Scrolls so that this part of the column stands at the top, or as far up as the end of the column allows.</summary>
        internal void BeginAt(RectTransform part) => _content.anchoredPosition = new Vector2(0f, Mathf.Clamp(-part.offsetMax.y - Air, 0f, End));
    }
}
