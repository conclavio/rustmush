using System;
using System.Collections.Generic;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The right column of the ship bay, which grows with the window: the order under way, the jobs with their boxes, which scroll, what all of them take,
    /// and the foot with the two orders. While the bay has told nothing of the hull its list alone stands over the whole page.
    /// </summary>
    internal sealed class TacSimBayWork
    {
        internal const string ListName = "BayList", ButtonName = "BayFoot_", WalkName = "BayWalk";
        private const float UnderCard = 14f, LabelHigh = 22f, LabelLine = 14f, WayGap = 12f, UnderHeld = 8f, OverFoot = 11f, LeastList = 90f, OrderLeast = 230f;

        private readonly TacSimPagePen _pen;
        private readonly TacSimBayOrderCard _card;
        private readonly TacSimKitButton _walk;
        private readonly RectTransform _listBox;
        private readonly TacSimKitList _list;
        private readonly TacSimKitFoot _foot;
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();

        internal TacSimBayWork(RectTransform into, Font font, TacSimKitDesk desk, Action again)
        {
            Root = TacSimKitChoices.Root(into, "BayWorkColumn");
            _pen = new TacSimPagePen(Root, font);
            _listBox = TacSimBarParts.Box(Root, ListName);
            _list = new TacSimKitList(_listBox, font, desk, again, TacSimBayTable.WorkColumns, TacSimKitTable.Low);
            _list.Table.MoreColumns = TacSimBayTable.MoreWorkColumns;
            _card = new TacSimBayOrderCard(Root, font, desk);
            _walk = new TacSimKitButton(Root, WalkName, font, desk, TacSimKitButton.InTable, ownLine: false, listens: false);
            _foot = new TacSimKitFoot(Root, ButtonName, font, desk, _pen) { SaysWhyNot = false };
        }

        internal RectTransform Root { get; }
        internal TacSimKitList List => _list;
        internal TacSimKitFoot Foot => _foot;
        internal TacSimBayOrderCard Card => _card;
        /// <summary>The button to the workshop, over the jobs or in the card, or null.</summary>
        internal TacSimKitButton WalkOf(string id) => _walk.Id == id ? _walk : _card.ButtonOf(id);

        /// <summary>In place of the whole page: that it loads, that no answer came, that it was refused, or that there is no hull.</summary>
        /// <param name="isTold">The server has sent a list.</param>
        internal void DrawAlone(PortSectionView view, bool isTold, string empty, float y, Vector2 size)
        {
            TacSimKitChoices.Place(Root, 0f, y, size.x, size.y - y);
            _pen.Begin();
            _foot.Begin();
            _foot.High(size.x);
            _pen.End();
            _card.Hide();
            _walk.Show(null);
            _list.SaysNotices = true;
            TacSimKitWords.Switch(_listBox, true);
            _list.Place(0f, 0f, size.x, Mathf.Max(LeastList, size.y - y));
            _list.Draw(view, isTold ? new List<TacSimKitTableRow>() : null, empty);
        }

        /// <param name="walk">The way to the workshop, or null.</param>
        internal void Draw(PortSectionView view, TacSimBaySheet sheet, TacSimAct walk, float x, float y, Vector2 size)
        {
            float width = size.x - x, height = size.y - y, at = 0f;
            TacSimKitChoices.Place(Root, x, y, width, height);
            _pen.Begin();
            if (sheet.UnderWay != null) at += _card.Show(sheet.UnderWay, 0f, at, width) + UnderCard;
            else if (sheet.IsWhole) at += _card.ShowWhole(sheet.WorkLabel, walk, 0f, at, width) + UnderCard;
            else _card.Hide();
            bool hasLabel = sheet.WorkLabel != null && !sheet.IsWhole;
            at = DrawLabel(hasLabel ? sheet.WorkLabel : null, hasLabel ? walk : null, at, width);
            // In the card it stands already.
            if (sheet.UnderWay == null && sheet.Held != null) at += _pen.Line(sheet.Held, TacSimKitLine.Tone.Reason, 0f, at, width) + UnderHeld;

            _foot.Begin();
            _foot.Button(sheet.Order, least: OrderLeast);
            _foot.Button(sheet.All);
            _foot.Why(sheet.Refused, TacSimKitLine.Tone.Refused);
            // One of the two, so that the foot is as high with a tick as without.
            if (sheet.Order?.Reason != TacSimBayTable.TickFirst) _foot.Why(sheet.OneAtATime, TacSimKitLine.Tone.Quiet);
            float foot = _foot.High(width), below = foot > 0f ? OverFoot + foot : 0f;

            bool hasRows = sheet.Work.Count > 0;
            TacSimKitWords.Switch(_listBox, hasRows);
            float high = Mathf.Max(LeastList, height - at - below);
            if (hasRows)
            {
                _list.SaysNotices = true;
                _list.Place(0f, at, width, high);
                _list.Draw(view, sheet.Work, string.Empty);
                _armed.Look(_list, high);
            }
            if (foot > 0f)
            {
                _pen.Hairline(0f, at + high, width);
                _foot.Lay(0f, at + high + OverFoot);
            }
            _pen.End();
        }

        /// <summary>The label of the work, and the way at its right end, or under it where it has no room there.</summary>
        private float DrawLabel(string label, TacSimAct walk, float y, float width)
        {
            _walk.Show(walk);
            if (label == null) return y;
            _pen.Label(label, 0f, y);
            if (walk == null) return y + LabelHigh;
            _pen.Says.Add(_walk.Says);
            float wide = _walk.PreferredWidth, its = _pen.WidthOf(label.ToUpperInvariant(), 11, TacSimFace.Label);
            bool fits = its + WayGap + wide <= width;
            _walk.Show(walk, Mathf.Min(wide, width));
            _walk.Root.anchoredPosition = fits ? new Vector2(width - wide, -y + (TacSimKitButton.InTable - LabelLine) / 2f) : new Vector2(0f, -y - LabelHigh);
            return y + LabelHigh + (fits ? 0f : TacSimKitButton.InTable + UnderHeld);
        }

        internal void ToTop() => _list.ToTop();
    }
}
