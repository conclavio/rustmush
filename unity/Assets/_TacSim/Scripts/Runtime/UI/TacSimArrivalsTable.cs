using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// The arrivals that a captain can choose for one voyage (boards B1 and B3), each with its hour, its fuel, its provisions and what the ship
    /// lacks for it. The last row is an hour that the player types in their own time. None is marked: `Soonest` is in force because the server
    /// takes it without a pick.
    /// </summary>
    internal sealed class TacSimArrivalsTable
    {
        internal const string HourKey = "hour", SoonestKey = "soonest", HourHint = "an hour of your own time, 24 h ahead at most", HourName = "SailingHour";
        internal const string TypeIt = "Type it in your own time, such as 07:10. Until then the ship is there as soon as it can be.", NoHour = "An hour reads like 07:10.";
        private const float EmptyField = 150f, TypedField = 74f, FieldHeight = 32f;

        private readonly RectTransform _head, _into;
        private readonly Func<TacSimPassages> _passages;
        private readonly Action _redraw;
        private string _of, _figuresOf;
        private List<TacSimArrival> _rows = new List<TacSimArrival>();
        /// <summary>What the player typed, in their own time. It stays while another arrival is picked.</summary>
        private string _typed = string.Empty;

        /// <param name="passages">Of the ship now. The pick of the player stands there, and nowhere else.</param>
        internal TacSimArrivalsTable(RectTransform into, Font font, TacSimKitDesk desk, Func<TacSimPassages> passages, Action redraw)
        {
            (_passages, _redraw) = (passages, redraw);
            _head = TacSimKitChoices.Root(into, "ArrivalsHead");
            _into = TacSimKitChoices.Root(into, "ArrivalsRows");
            // The figures have less air than other columns have: `10 crew-days` needs 73 of what is missing.
            TacSimKitColumn Column(string head, float least, bool isRight = false, bool grows = false, float air = TacSimKitTable.Side) => new TacSimKitColumn { Head = head, Least = least, IsRight = isRight, Grows = grows, Air = air };
            Table = new TacSimKitTable(_head, _into, font, desk, TacSimKitTable.Low)
            {
                Columns = new[]
                {
                    Column(null, 26f), Column("Arrival, by hour", 126f), Column("There", 210f, grows: true), Column("Fuel", 60f, true, air: 5f), Column("Crew-days", 76f, true, air: 5f), Column("Missing", 70f, true, air: 5f), Column("Drive off", 74f, true), new TacSimKitColumn(),
                },
                PartColumn = 2, MakePart = on => new TacSimKitFieldPart(on, HourName, font, TypedField, FieldHeight, (_, words) => Type(words)),
            };
            SetShown(false);
        }

        internal TacSimKitTable Table { get; }
        internal bool IsShown { get; private set; }
        /// <summary>The arrivals of the voyage that is on the desk. They stand while the figures for another one of them are asked for.</summary>
        internal IReadOnlyList<TacSimArrival> Rows => _rows;
        /// <summary>The rows are of another route or of another throttle, and their figures are asked for.</summary>
        internal bool IsStale { get; private set; }
        internal string Typed => _typed;
        internal IEnumerable<string> Words => IsShown ? Table.Shown : Enumerable.Empty<string>();

        /// <summary>An hour of the clock, or an empty text while none is typed. The other arrivals are spans, and null is the soonest.</summary>
        internal static bool IsHour(string arrive) => arrive != null && !arrive.StartsWith("+", StringComparison.Ordinal);

        internal void SetShown(bool on)
        {
            IsShown = on;
            TacSimKitWords.Switch(_head, on);
            TacSimKitWords.Switch(_into, on);
        }

        internal void Reset()
        {
            (_of, _figuresOf, _typed, IsStale) = (null, null, string.Empty, false);
            _rows = new List<TacSimArrival>();
            foreach (var field in _into.GetComponentsInChildren<UnityEngine.UI.InputField>(true)) field.SetTextWithoutNotify(string.Empty);
        }

        /// <summary>Takes the arrivals of an answer. Call it before the page reads <see cref="Rows"/>.</summary>
        /// <param name="figuresOf">The place with the route and the throttle: other ones have other figures, and the same arrivals to choose from.</param>
        internal void Read(string venue, string figuresOf, TacSimPassage passage)
        {
            if (_of != venue)
            {
                Reset();
                _of = venue;
            }
            if (passage.State == Net.PortSectionState.Data) (_rows, _figuresOf) = (passage.Arrivals, figuresOf);
            IsStale = _figuresOf != figuresOf;
        }

        internal void Pick(string arrive)
        {
            _passages().Arrive = arrive == string.Empty ? TacSimOwnTime.TypedAsUtc(_typed, TacSimOwnTime.Now) ?? string.Empty : arrive;
            _redraw();
        }

        internal void Type(string words)
        {
            _typed = words ?? string.Empty;
            if (!IsHour(_passages().Arrive)) return;
            Pick(string.Empty);
        }

        /// <summary>Why the hour that is typed cannot be taken, or what to type, or null. What the server says of one that is too soon is not here.</summary>
        internal (string Plain, TacSimKitLine.Tone Tone)? HourSays => !IsHour(_passages().Arrive) || _passages().Arrive.Length > 0 ? ((string, TacSimKitLine.Tone)?)null
            : _typed.Trim().Length == 0 ? (TypeIt, TacSimKitLine.Tone.Reason) : (NoHour, TacSimKitLine.Tone.Refused);

        /// <returns>The height with the head.</returns>
        internal float Draw(TacSimPassage passage, float y, float width, float x = 0f)
        {
            SetShown(true);
            long now = TacSimOwnTime.Now;
            string picked = _passages().Arrive;
            var rows = _rows.Select(arrival => RowOf(arrival, picked == arrival.Arrive, now)).ToList();
            rows.Add(HourOf(passage, IsHour(picked), now));
            float high = Table.Draw(rows, width, passage.IsOld);
            // The table puts its head at the corner of the page, so this comes after it.
            TacSimKitChoices.Place(_head, x, y, width, TacSimKitTable.HeadHeight);
            TacSimKitChoices.Place(_into, x, y + TacSimKitTable.HeadHeight, width, high);
            return TacSimKitTable.HeadHeight + high;
        }

        // ---- The rows -----------------------------------------------------------------------------------------------

        private static string NameOf(TacSimArrival arrival) =>
            arrival.Arrive == null ? "Soonest" : arrival.Fits ? arrival.TankShortT > 0 ? "On a full tank" : "On the fuel aboard" : TacSimArrival.SpanName(arrival.Arrive);

        private TacSimKitTableRow RowOf(TacSimArrival arrival, bool isPicked, long now)
        {
            long there = (long)Math.Floor(now + arrival.IcSecs / TacSimIcRate.Now);
            var row = new TacSimKitTableRow { Key = arrival.Arrive ?? SoonestKey, Radio = isPicked, IsPicked = isPicked, Open = () => Pick(arrival.Arrive), Cells = new TacSimKitCell[7] };
            row.Cells[1] = new TacSimKitCell { Words = NameOf(arrival), IsWhole = true };
            // The figures of another route would be false ones, and the button under the pointer must not jump.
            if (IsStale) return row;
            row.Cells[2] = new TacSimKitCell { Words = TacSimOwnTime.Clock(there), IsFigure = true, Unit = DayOf(there, now), UnitIsWords = true };
            Figures(row, arrival.BurnT, arrival.CrewDays, arrival.TankShortT, arrival.StoresShortDays, arrival.DriveOff);
            return row;
        }

        private static string DayOf(long there, long now) => TacSimOwnTime.Day(there, now) is var day && day == "today" ? null : day;

        private static void Figures(TacSimKitTableRow row, int burnT, int? crewDays, int? tankShort, int? storesShort, int? driveOff)
        {
            TacSimKitCell Figure(string words, TacSimKitInk ink = TacSimKitInk.Plain) => new TacSimKitCell { Words = words, IsFigure = true, Ink = ink };
            row.Cells[3] = Figure($"{TacSimTradeWords.Count(burnT)} t");
            row.Cells[4] = Figure(crewDays is { } days ? TacSimTradeWords.Count(days) : TacSimFeedWords.Unknown);
            string fuel = tankShort > 0 ? $"{TacSimTradeWords.Count(tankShort.Value)} t" : null, stores = storesShort > 0 ? TacSimChartWords.CrewDays(storesShort.Value) : null;
            // What nobody has said is not nothing.
            row.Cells[5] = fuel == null && stores == null && (tankShort == null || storesShort == null) ? new TacSimKitCell { Words = TacSimFeedWords.Unknown, Ink = TacSimKitInk.Quiet } : Missing(fuel, stores);
            row.Cells[6] = driveOff is { } off ? Figure($"{off}%", TacSimKitInk.Quiet) : new TacSimKitCell { Words = TacSimFeedWords.Unknown, Ink = TacSimKitInk.Quiet };
        }

        private static TacSimKitCell Missing(string fuel, string stores)
        {
            if (fuel == null && stores == null) return new TacSimKitCell { Words = "nothing", Ink = TacSimKitInk.Quiet };
            // Provisions alone have their small letters too: as a figure they would be wider than the column.
            return new TacSimKitCell { Words = fuel, IsFigure = fuel != null, Ink = TacSimKitInk.Loss, Second = stores, SecondInk = TacSimKitInk.Loss };
        }

        private TacSimKitTableRow HourOf(TacSimPassage passage, bool isPicked, long now)
        {
            var row = new TacSimKitTableRow { Key = HourKey, Radio = isPicked, IsPicked = isPicked, LeastHeight = TacSimKitTable.Tall, Open = () => Pick(string.Empty), Cells = new TacSimKitCell[7] };
            row.Cells[1] = new TacSimKitCell { Words = "At an hour" };
            if (!isPicked)
            {
                row.Cells[2] = new TacSimKitCell { Words = HourHint, Ink = TacSimKitInk.Quiet, Span = 5 };
                return row;
            }
            bool isEmpty = _typed.Length == 0;
            long? at = MomentOf(_typed, now);
            bool isWrong = !isEmpty && at == null || at != null && passage.IsMet == false;
            row.Part = new TacSimKitFieldWords { Id = HourKey, Hint = "07:10, your time", Words = _typed, IsWrong = isWrong, Width = isEmpty ? EmptyField : TypedField, Most = 5 };
            if (at is { } utc)
                // On one line with the day it would be wider than its column.
                row.Cells[2] = new TacSimKitCell { Words = $"({_passages().Arrive} UTC)", IsFigure = true, Second = DayOf(passage.ArrivesUtc ?? utc, now) };
            if (passage.BurnT is { } burn) Figures(row, burn, passage.CrewDays, passage.TankShortT, passage.StoresShortDays, TacSimArrival.DriveOffPercent(passage.CoastIcSecs, passage.IcSecs));
            return row;
        }

        /// <summary>The next such hour, or null for no hour.</summary>
        internal static long? MomentOf(string typed, long now) =>
            TacSimOwnTime.MomentOf(typed, 0, now) is { } today ? today >= now ? today : TacSimOwnTime.MomentOf(typed, 1, now) : null;
    }
}
