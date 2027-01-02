using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// Whom the player holds aboard, on all ships together, with a head for each ship when there are several. It says of them what their row has and nothing
    /// else, such as no word of a pickup that is on its way. Letting somebody go takes a second press, with where that leaves them.
    /// </summary>
    internal sealed class TacSimHeldCard
    {
        internal const string Name = "ShipHeldCard", Nobody = "You hold nobody aboard.";
        private const float LeastList = 44f, UnderNotice = 8f;
        private static readonly TacSimKitColumn[] Columns = { new TacSimKitColumn { Grows = true }, new TacSimKitColumn() };

        private readonly TacSimKitBlock _block;
        private readonly Func<PortSectionView> _held;
        private readonly Func<string, string> _refusalOf;
        private readonly Action _again;
        private readonly TacSimArmedRow _armed = new TacSimArmedRow();
        private readonly RectTransform _listBox;
        private readonly bool _saysOffline;

        /// <param name="held">The section `captives`.</param>
        /// <param name="saysOffline">No other part of the page says that nothing can be sent now.</param>
        internal TacSimHeldCard(RectTransform into, Font font, TacSimKitDesk desk, Func<PortSectionView> held, Func<string, string> refusalOf, Action again, bool saysOffline)
        {
            (_held, _refusalOf, _again, _saysOffline) = (held, refusalOf, again, saysOffline);
            _block = new TacSimKitBlock(into, Name, font, desk);
            _listBox = TacSimBarParts.Box(_block.Root, "CaptivesTable");
            List = new TacSimKitList(_listBox, font, desk, again, Columns, TacSimKitTable.Tall) { SaysNotices = saysOffline };
        }

        internal TacSimKitList List { get; }
        internal string Words => string.Join("\n", new[] { _block.Words, _listBox.gameObject.activeSelf ? List.Shown : null }.Where(words => !string.IsNullOrEmpty(words)));

        /// <summary>Why the server tells nothing of them. It does so to everybody who may operate nothing now, and never because there are none.</summary>
        /// <param name="crew">The section `crew_status`, or null where the page does not read it.</param>
        internal static string WhyNotTold(JsonNode crew) => crew?["hold"].Str("kind", null) switch
        {
            "captured" => "You are held yourself, so this is not told to you.",
            "pickup" => "You are waiting for your pickup, so this is not told to you.",
            _ => "This is not told to you now.",
        };

        /// <param name="passed">Game seconds since the answer came.</param>
        /// <param name="name">What the row calls them, where the name alone is not enough.</param>
        internal static TacSimKitTableRow RowOf(JsonNode row, long? nowIc, double passed, string name = null)
        {
            string id = TacSimBayDesk.Said(row, "person_id");
            name ??= TacSimBayDesk.Said(row, "person_name");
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
                Cells = new[] { new TacSimKitCell { Words = name, IsStrong = true, Second = $"{TacSimBayDesk.Said(row, "condition").Replace('_', ' ')} · held aboard the {TacSimBayDesk.Said(row, "carrier_name")} {time}" } },
            };
        }

        /// <summary>By ship and then by name. Two people of one name have their numbers behind it.</summary>
        internal static List<TacSimKitTableRow> RowsOf(List<JsonNode> held, long? nowIc, double passed)
        {
            string NameOf(JsonNode row) => TacSimBayDesk.Said(row, "person_name");
            var twice = new HashSet<string>(held.GroupBy(NameOf).Where(same => same.Count() > 1).Select(same => same.Key));
            var ships = held.GroupBy(row => TacSimBayDesk.Said(row, "carrier_id")).OrderBy(ship => TacSimBayDesk.Said(ship.First(), "carrier_name"), StringComparer.OrdinalIgnoreCase).ThenBy(ship => ship.Key, StringComparer.Ordinal).ToList();
            var rows = new List<TacSimKitTableRow>();
            foreach (var ship in ships)
            {
                if (ships.Count > 1) rows.Add(new TacSimKitTableRow { Key = $"held:{ship.Key}", Group = TacSimBayDesk.Said(ship.First(), "carrier_name") });
                rows.AddRange(ship.OrderBy(NameOf, StringComparer.OrdinalIgnoreCase).Select(row => RowOf(row, nowIc, passed, twice.Contains(NameOf(row)) ? $"{NameOf(row)} {TacSimBayDesk.Said(row, "person_id")}" : null)));
            }
            return rows;
        }

        /// <param name="passed">Real seconds since the answer came.</param>
        /// <param name="room">How high it can be at most.</param>
        internal void Draw(JsonNode crew, double passed, float x, float y, float width, float room)
        {
            var view = _held();
            long? now = view.Frame == null ? null : TacSimBayDesk.Number(view.Frame, "now_ic");
            var held = view.Data == null ? null : TacSimBayDesk.ListOf(view.Data);
            var rows = held == null ? null : RowsOf(held, now, passed * TacSimIcRate.Now);
            if (rows != null)
            {
                foreach (var row in rows)
                {
                    if (row.Acts == null) continue;
                    var act = row.Acts[0];
                    (act.Reads, act.After) = (_held, _again);
                    act.WaitForNews(view);
                    if (_refusalOf(act.Id) is { } refused) (row.Under, row.IsRefused) = (refused, true);
                }
                rows.AddRange(TacSimJobsDesk.NotesOf(view.Data, Nobody).Where(note => note.Text != Nobody).Select((note, i) => new TacSimKitTableRow { Key = $"note:{i}", Says = note.Text }));
            }
            _block.Begin(width);
            long? count = held == null || held.Count == 0 ? null : Math.Max(held.Count, TacSimBayDesk.Number(view.Data, "total") ?? 0L);
            _block.Label(count == null ? "Held aboard" : $"Held aboard · {TacSimTradeWords.Count(count.Value)}");
            // For a player who may operate nothing there is no list at all, and that is not an empty one.
            bool isTold = view.State != PortSectionState.NotHere;
            TacSimKitWords.Switch(_listBox, isTold);
            if (!_saysOffline && view.Data != null && view.Notice != null) _block.Y += _block.Pen.Line(view.Notice, TacSimKitLine.Tone.Reason, TacSimKitBlock.Pad, _block.Y, _block.Room) + UnderNotice;
            float high;
            if (!isTold)
            {
                _block.Y += _block.Pen.Text(WhyNotTold(crew), TacSimKitBlock.Pad, _block.Y, _block.Room);
                high = _block.High();
            }
            else
            {
                float around = _block.Y + TacSimKitBlock.Pad, most = Mathf.Max(LeastList, room - around);
                Lay(most);
                // As high as what is in it. What the second press does widens it then, and nothing stands under it that could move.
                float needs = Mathf.Clamp(Mathf.Ceil(List.Needs), LeastList, most);
                if (needs < most) Lay(needs);
                high = needs + around;
                _armed.Look(List, needs);
            }
            _block.Place(x, y, high);

            void Lay(float height)
            {
                List.Place(TacSimKitBlock.Pad - TacSimKitTable.Side, _block.Y, _block.Room + 2f * TacSimKitTable.Side, height);
                List.Draw(view, rows, Nobody);
            }
        }
    }
}
