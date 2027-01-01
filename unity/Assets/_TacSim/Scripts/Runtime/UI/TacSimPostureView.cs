using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// On what a mind flies the ship while the crew has no link, and whom the player holds aboard. What the server allows is read as in
    /// <see cref="TacSimFieldDesk"/>.
    /// </summary>
    internal sealed class TacSimPostureView : ITacSimDeskPage
    {
        internal const string SegmentsName = "ShipPosture", PostureId = "ship:posture";
        private const string Hulls = TacSimMindBerth.Section, Held = "captives";
        private const float Under = 6f, Gap = 22f, WordsLine = 18f;
        private static readonly TacSimKitColumn[] Columns = { new TacSimKitColumn { Head = "Held aboard", Grows = true }, new TacSimKitColumn() };

        private readonly RectTransform _root, _tableBox;
        private readonly TacSimKitDesk _desk;
        private readonly Func<PortFeedStore> _feeds;
        private readonly Func<string, string> _refusalOf;
        private readonly TacSimPagePen _pen;
        private readonly TacSimKitSegments _segments;
        private readonly TacSimKitList _list;
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();
        private readonly PortFeedPane _pane = new PortFeedPane(TacSimJobsDesk.FleetFeed, Hulls, Held);
        private JsonNode _hullsFrame, _heldFrame;
        private float _heldAt;
        private bool _isShown;

        internal TacSimPostureView(RectTransform into, Font font, TacSimKitDesk desk, Func<PortFeedStore> feeds, Func<string, string> refusalOf)
        {
            (_desk, _feeds, _refusalOf) = (desk, feeds, refusalOf);
            _root = TacSimKitChoices.Root(into, "PosturePage");
            _pen = new TacSimPagePen(_root, font);
            _segments = new TacSimKitSegments(_root, SegmentsName, font, Order, wordsAlone: true);
            _tableBox = TacSimKitChoices.Root(_root, "CaptivesTable");
            _list = new TacSimKitList(_tableBox, font, desk, Ask, Columns, TacSimKitTable.Tall);
            SetShown(false);
        }

        internal TacSimKitList List => _list;
        private PortSectionView ShipView => _pane.View(Hulls);
        private PortSectionView HeldView => _pane.View(Held);

        public string Title => "Posture and captives";
        public string Line => null;
        public string Words => string.Join("\n", _pen.Says.Append(_list.Shown).Where(words => !string.IsNullOrEmpty(words)));

        public void SetShown(bool on)
        {
            _isShown = on;
            TacSimKitWords.Switch(_root, on);
            if (on) _pane.Follow(true, _feeds());
            else _pane.Close();
        }

        public void Follow()
        {
            _pane.Follow(_isShown, _feeds());
            var hulls = ShipView.Frame;
            if (!_pane.IsShown || hulls == null) return;
            // Where a captive is set down goes by where the ship lies. The hint for that is one of `hulls`. One answer can have both.
            if (_hullsFrame != null && !ReferenceEquals(hulls, _hullsFrame) && !ReferenceEquals(hulls, HeldView.Frame)) _feeds()?.Refresh(TacSimJobsDesk.FleetFeed, Held);
            _hullsFrame = hulls;
        }

        public bool Leaves() => false;
        /// <summary>Whether the ship takes an order goes by where the player stands, and no hint tells of a walk.</summary>
        public void Ask() => _pane.Refresh();
        public void Reset() => (_hullsFrame, _heldFrame) = (null, null);

        // ---- The posture ------------------------------------------------------------------------------------------------

        private static readonly string[] Postures = { "return", "guard", "hold" };

        private JsonNode Ship(out string none)
        {
            none = null;
            return ShipView.Data == null ? null : TacSimMindBerth.Commanded(ShipView.Data, ShipView.Frame, out none);
        }

        private TacSimAct ActOf(JsonNode row, string posture)
        {
            var act = TacSimAct.From(TacSimFeedWords.Capital(posture), PortGateButton.From(row, "may_set_posture"), $"+ship/posture {posture}");
            (act.Id, act.GoesOnce, act.Reads, act.After) = (PostureId, true, () => ShipView, _pane.Refresh);
            return act;
        }

        private void Order(string posture)
        {
            if (Ship(out _) is { } row && row.Str("posture") != posture) _desk.Press(ActOf(row, posture));
        }

        /// <returns>Its height.</returns>
        private float DrawPosture(float width)
        {
            var row = Ship(out string none);
            TacSimKitWords.Switch(_segments.Root, false);
            _pen.Label(row == null ? "Posture" : $"Posture of the {TacSimBayDesk.Said(row, "hull_name")}", 0f, 0f);
            float y = 14f + Under;
            string notice = ShipView.Data == null ? ShipView.Notice ?? "Loading..." : ShipView.Notice;
            if (notice != null) y += _pen.Line(notice, TacSimKitLine.Tone.Reason, 0f, y, width) + Under;
            if (row == null) return y + (none == null ? 0f : _pen.Text(none, 0f, y, width));
            string now = row["posture"].Kind == JsonKind.String ? row.Str("posture") : null;
            y += _pen.Text(now != null ? $"While the crew has no link, a mind flies the ship on {TacSimFeedWords.Capital(now)}." : TacSimBayDesk.IsNullIn(row, "posture") ? "The posture is not told to you." : "The posture is unknown.", 0f, y, width, line: WordsLine) + 8f;
            var gate = PortGateButton.From(row, "may_set_posture");
            if (!gate.Offered) return y;
            bool isOut = _desk.IsOut(PostureId);
            // A posture that is in force stays marked while nothing can be ordered. Why, stands under it.
            _segments.Show(Postures.Select(one => new TacSimKitChoice(one, TacSimFeedWords.Capital(one), whyOff: !gate.Interactable || isOut || _desk.WhyNot != null ? "off" : null)).ToList(), now);
            TacSimKitWords.Switch(_segments.Root, true);
            _segments.LayOut(0f, y, Mathf.Min(300f, width));
            y += TacSimKitSegments.Height + Under;
            string refused = _refusalOf(PostureId);
            return y + _pen.Line(refused ?? (isOut ? "Sent. The ship has not answered yet." : gate.Reason ?? _desk.WhyNot), refused != null ? TacSimKitLine.Tone.Refused : TacSimKitLine.Tone.Reason, 0f, y, width);
        }

        // ---- The captives -----------------------------------------------------------------------------------------------

        internal static TacSimKitTableRow RowOf(JsonNode row, long? nowIc, double passed)
        {
            string name = TacSimBayDesk.Said(row, "person_name"), id = TacSimBayDesk.Said(row, "person_id");
            var to = row["released_to"];
            string leaves = to.Str("kind") switch
            {
                "port" => $"releases {name} to the arrivals of {TacSimBayDesk.Said(to, "port_name")}.",
                "carrier" => $"releases {name}, who stays aboard the {TacSimBayDesk.Said(to, "hull_name")} as a passenger.",
                _ => null,
            };
            var gate = PortGateButton.From(row, "can_release");
            // Nobody ends what they were not told of (Q-53-7).
            if (!Regex.IsMatch(id, @"^#\d+$")) gate = gate.Off("The server did not say which one it is.");
            else if (leaves == null) gate = gate.Off("The server did not say where it leaves them.");
            var release = TacSimAct.From("Release", gate, $"+ship/release {id}", leaves);
            (release.Id, release.Asks, release.Kind) = ($"release:{id}", "Confirm release", TacSimKitKind.Destructive);
            double? held = nowIc - TacSimBayDesk.Number(row, "since_ic") + passed;
            string time = held == null ? "for an unknown time" : $"for {TacSimChartWords.Flight(Math.Max(0d, held.Value))}";
            return new TacSimKitTableRow
            {
                Key = release.Id, Acts = new[] { release },
                Cells = new[] { new TacSimKitCell { Words = name, IsStrong = true, Second = $"{TacSimBayDesk.Said(row, "condition")}, aboard the {TacSimBayDesk.Said(row, "carrier_name")} {time}" } },
            };
        }

        private void DrawCaptives()
        {
            var view = HeldView;
            if (!ReferenceEquals(view.Frame, _heldFrame)) (_heldFrame, _heldAt) = (view.Frame, Time.unscaledTime);
            double passed = (Time.unscaledTime - _heldAt) * TacSimIcRate.Now;
            long? now = view.Frame == null ? null : TacSimBayDesk.Number(view.Frame, "now_ic");
            var rows = (view.Data == null ? null : TacSimBayDesk.ListOf(view.Data))?.ConvertAll(row => RowOf(row, now, passed));
            const string nobody = "You hold nobody aboard.";
            var notes = view.Data == null || rows == null ? new List<string>() : TacSimJobsDesk.NotesOf(view.Data, nobody).ConvertAll(line => line.Text);
            if (rows != null)
            {
                foreach (var row in rows)
                {
                    var act = row.Acts[0];
                    (act.Reads, act.After) = (() => HeldView, _pane.Refresh);
                    if (_refusalOf(act.Id) is { } refused) (row.Under, row.IsRefused) = (refused, true);
                }
                rows.AddRange(notes.Where(note => note != nobody).Select((note, i) => new TacSimKitTableRow { Key = $"note:{i}", Says = note }));
            }
            _list.Draw(view, rows, nobody);
        }

        public void Draw(Vector2 size)
        {
            TacSimKitChoices.Place(_root, 0f, 0f, size.x, size.y);
            _pen.Begin();
            float y = DrawPosture(size.x) + Gap;
            _pen.End();
            _list.Place(0f, y, size.x, Mathf.Max(0f, size.y - y));
            DrawCaptives();
            _armed.Look(_list, Mathf.Max(0f, size.y - y));
        }
    }
}
