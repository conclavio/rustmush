using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The left column of the ship bay: the sections as bars, the parts, the magazines and the loose material, which scroll, and under them the way to give
    /// the hull up, far from all else. It is never wider than <see cref="Width"/>.
    /// </summary>
    internal sealed class TacSimBayHull
    {
        internal const float Width = 330f;
        internal const string ListName = "BayHullList", ButtonName = "BayGiveUp_", Sections = "Sections, in points";
        private const float UnderLabel = 22f, MeterStep = TacSimKitMeter.Height + 10f, MoreHigh = 20f, NoBars = 30f, OverBars = 6f, UnderBars = 2f, OverFoot = 9f, FootLabel = 20f, LeastList = 90f, Edge = 8f;

        private readonly Font _font;
        private readonly TacSimPagePen _pen;
        private readonly TacSimKitList _list;
        private readonly TacSimKitFoot _foot;
        private readonly List<TacSimKitMeter> _meters = new List<TacSimKitMeter>();
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();
        private TacSimKitLine _unknown;
        private TacSimBaySheet _sheet;

        internal TacSimBayHull(RectTransform into, Font font, TacSimKitDesk desk, Action again)
        {
            _font = font;
            Root = TacSimKitChoices.Root(into, "BayHullColumn");
            _pen = new TacSimPagePen(Root, font);
            _list = new TacSimKitList(TacSimBarParts.Box(Root, ListName), font, desk, again, TacSimBayTable.PartColumns, TacSimKitTable.Low);
            _foot = new TacSimKitFoot(Root, ButtonName, font, desk, _pen) { SaysWhyNot = false };
            TacSimKitWords.Switch(Root, false);
        }

        internal RectTransform Root { get; }
        internal TacSimKitList List => _list;
        internal TacSimKitFoot Foot => _foot;
        /// <summary>The bars as they read, each on a line.</summary>
        internal string Meters => string.Join("\n", _meters.Where(meter => meter.Root.gameObject.activeSelf).Select(meter => meter.Says));

        /// <param name="sheet">Null while nobody has told of the hull.</param>
        /// <param name="saysNotices">No other list of the page says that an answer is old, or that nothing can be sent.</param>
        internal void Draw(PortSectionView view, TacSimBaySheet sheet, float y, float height, bool saysNotices)
        {
            TacSimKitWords.Switch(Root, sheet != null);
            if (sheet == null) return;
            _sheet = sheet;
            TacSimKitChoices.Place(Root, 0f, y, Width, height);
            _pen.Begin();
            _pen.Label(Sections, 0f, 0f);

            _foot.Begin();
            _foot.Button(sheet.Scrap, height: TacSimKitButton.InCard);
            if (sheet.Scrap != null)
            {
                _foot.Why(sheet.ScrapRefused, TacSimKitLine.Tone.Refused);
                // In the place of the reasons, and only while there is none.
                if (sheet.Scrap.IsOn && sheet.ScrapRefused == null) _foot.Why(sheet.ScrapDoes, TacSimKitLine.Tone.Quiet);
            }
            float foot = _foot.High(Width), below = foot > 0f ? OverFoot + FootLabel + foot : 0f, high = Mathf.Max(LeastList, height - UnderLabel - below - (below > 0f ? OverFoot : 0f));

            _list.SaysNotices = saysNotices;
            _list.Place(0f, UnderLabel, Width, high);
            _list.Over((sheet.NoSections != null ? NoBars : sheet.Sections.Sum(one => MeterStep + (one.CanTick ? MoreHigh : 0f))) + OverBars + UnderBars, PutMeters);
            _list.Draw(view, sheet.Parts, string.Empty);
            _armed.Look(_list, high);

            if (below > 0f)
            {
                // It hangs on the lower edge, so that the button stays where it is when its sentence comes.
                float at = Mathf.Max(height - below, UnderLabel + high);
                _pen.Hairline(0f, at, Width);
                _pen.Label(sheet.GiveUp, 0f, at + OverFoot);
                _foot.Lay(0f, at + OverFoot + FootLabel);
            }
            _pen.End();
        }

        /// <summary>The sections under each other. One that can get words under its bar has the place for them, so nothing moves with a tick.</summary>
        private void PutMeters(RectTransform box, float width)
        {
            _unknown ??= new TacSimKitLine(box, _font);
            _unknown.Show(_sheet.NoSections, TacSimKitLine.Tone.Quiet, width);
            _unknown.Root.anchoredPosition = new Vector2(0f, -OverBars);
            // The bar that scrolls lies over the right edge.
            float y = OverBars, wide = width - Edge;
            for (int i = 0; i < Mathf.Max(_meters.Count, _sheet.Sections.Count); i++)
            {
                if (i == _meters.Count) _meters.Add(new TacSimKitMeter(box, _font));
                var meter = _meters[i];
                TacSimKitWords.Switch(meter.Root, i < _sheet.Sections.Count);
                if (i >= _sheet.Sections.Count) continue;
                var one = _sheet.Sections[i];
                meter.Show(one.Name, one.Figure, one.Share, one.More, one.MoreWords, wide, one.Word);
                meter.Root.anchoredPosition = new Vector2(0f, -y);
                y += MeterStep + (one.CanTick ? MoreHigh : 0f);
            }
        }

        internal void ToTop() => _list.ToTop();
    }
}
