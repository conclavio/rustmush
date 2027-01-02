using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.UI
{
    /// <summary>
    /// The one line over the strip of the drive: no connection, what a second press does, what the server refused, or the worst thing that the machine has. How many more
    /// there are stands at its right end. What the pointer is on is told in a strip over it, so that it never covers the line.
    /// </summary>
    internal sealed class TacSimAlertLine : ITacSimGroundCard
    {
        private const float HintGap = 4f, HintSide = 12f, HintAir = 6f, HintLine = 17f;

        private readonly TacSimHudController _hud;
        private readonly TacSimFight _fight;
        private readonly RectTransform _root, _hintBox;
        private readonly TacSimGoesOnLine _line;
        private readonly Text _hint;
        private string _told;
        private float _hintHigh;

        internal TacSimAlertLine(TacSimHudController hud, TacSimFight fight, Font font)
        {
            (_hud, _fight) = (hud, fight);
            _root = TacSimKitChoices.Root(fight.Into(TacSimFightPlace.Alert), "FightAlertLine");
            _line = new TacSimGoesOnLine(_root, font, fight.Acts);
            // What there is changes while the pointer rests there.
            _line.OnMore += words => _fight.Hint = words == null ? null : () => Row()?.MoreSays;
            _hintBox = TacSimLogPanel.Framed(_root, "FightHint", 4f, TacSimPalette.PanelSolid, TacSimPalette.Hairline);
            _hintBox.GetComponent<Image>().raycastTarget = false;
            _hint = TacSimBarParts.Word(_hintBox, font, string.Empty, 12, FontStyle.Normal, TextAnchor.UpperLeft, TacSimPalette.TextOverWorld);
            _hint.horizontalOverflow = HorizontalWrapMode.Wrap;
            TacSimKitWords.OpenLines(_hint);
            TacSimKitWords.Switch(_hintBox, false);
            SetShown(false);
        }

        public bool Grows => false;

        /// <summary>What the connection does, in the words of the line of the log.</summary>
        private string NoConnection => _fight.Acts.WhyNot == null ? null : _hud.WhyTheGroundStands ?? _fight.Acts.WhyNot;

        internal TacSimGoesOnRow Row()
        {
            _told = NoConnection;
            TacSimGoesOnRow One(string words, bool isRed, TacSimAct act = null, IEnumerable<TacSimFightAlert> others = null)
            {
                var more = others?.Select(one => one.Text).ToList() ?? new List<string>();
                return new TacSimGoesOnRow { Words = words, IsRed = isRed, Act = act, IsWhole = true, More = more.Count == 0 ? null : $"{more.Count} more", MoreSays = string.Join("\n", more) };
            }
            var alerts = _fight.Alerts;
            if (_told != null) return One(_told, isRed: true, others: alerts);
            // The sentence of a second press has the line whole while it waits.
            if (_fight.Asks is { } asks) return One(asks, _fight.AsksToEnd);
            if (_fight.NeutralAsks is { } neutral) return One(neutral, isRed: false);
            return alerts.Count == 0 ? null : One(alerts[0].Text, alerts[0].IsBad, _fight.ActOf(alerts[0].Act), alerts.Skip(1));
        }

        public float High(float width)
        {
            var row = Row();
            float line = _line.Show(row == null ? Array.Empty<TacSimGoesOnRow>() : new[] { row }, width);
            string hint = _fight.Hint?.Invoke();
            _hintHigh = 0f;
            TacSimKitWords.Switch(_hintBox, !string.IsNullOrEmpty(hint));
            if (!string.IsNullOrEmpty(hint))
            {
                _hint.text = hint;
                float wide = Mathf.Min(width, Mathf.Ceil(_hint.preferredWidth) + 2f * HintSide);
                float high = TacSimKitWords.Lines(_hint, hint, wide - 2f * HintSide) * HintLine;
                TacSimKitWords.Stand(_hint.rectTransform, HintSide, HintAir, wide - 2f * HintSide, high);
                TacSimKitWords.Stand(_hintBox, 0f, 0f, wide, high + 2f * HintAir);
                _hintHigh = high + 2f * HintAir + (line > 0f ? HintGap : 0f);
            }
            TacSimKitWords.Stand(_line.Root, 0f, _hintHigh, width, line);
            return line + _hintHigh;
        }

        public float Least(float width) => _line.Height + _hintHigh;
        public void Draw(Rect at) => TacSimKitWords.Stand(_root, at.x, at.y, at.width, at.height);
        public void SetShown(bool on) => TacSimKitWords.Switch(_root, on);

        /// <summary>The next try to connect counts down by itself.</summary>
        public void Follow()
        {
            if (_told != NoConnection) _fight.Touch();
        }

        public bool Leaves() => false;
        public void Reset() => _told = null;
        public string Words => string.Join("\n", new[] { _hintBox.gameObject.activeSelf ? $"({_hint.text})" : string.Empty, _line.Words }.Where(words => words.Length > 0));
    }
}
