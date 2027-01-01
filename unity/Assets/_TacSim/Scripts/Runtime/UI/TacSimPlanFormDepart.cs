using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.World;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>
    /// What stands in the form of a departure, and the order that it makes. An hour of the clock is the player's own, on a day that they pick, so it
    /// is kept as a moment (<see cref="TacSimDraftOrder.LeavesUtc"/>). It knows no window.
    /// </summary>
    internal sealed class TacSimDepartFields
    {
        /// <summary>The ids of the choices. The others are spans as the server takes them, such as `+15m`, and an empty one is the first choice of each list.</summary>
        internal const string AtHour = "hour", Daily = "daily";
        internal const string NoHour = "An hour reads like 07:10.", HourPassed = "That hour has passed.", TooFar = "A week ahead at most.", BadFuel = "Fuel is a whole number of tonnes, or nothing.";
        private const long WeekSecs = 7L * 86_400L;
        /// <summary>After today.</summary>
        internal const int MostDays = 7;

        internal string To, Leaves = string.Empty, LeaveHour = string.Empty, Arrives = string.Empty, ArriveHour = string.Empty, Late = string.Empty, Via = string.Empty, Fuel = string.Empty;
        /// <summary>The day that it leaves on, by the player's own calendar, or null before one was picked: then it is today. It is no count of days, since that would be another day after midnight.</summary>
        internal DateTime? Date;
        internal bool IsMoreOpen;

        /// <summary>It leaves at an hour that the player types, once or every day.</summary>
        internal bool HasLeaveHour => Leaves == AtHour || Leaves == Daily;
        internal bool HasArriveHour => Arrives == AtHour;

        /// <param name="isNext">It would be the next departure from this berth. Else nobody knows when it leaves without an hour.</param>
        internal bool CanArriveAtHour(bool isNext) => Leaves != Daily && (Leaves.Length > 0 || isNext);

        /// <summary>How many days after today that is. It is under 0 for a day that is over.</summary>
        internal int DayAt(long nowUtc) => Date is { } date ? (date - TacSimOwnTime.DateOf(nowUtc)).Days : 0;
        internal void PickDay(int day, long nowUtc) => Date = TacSimOwnTime.DateOf(nowUtc).AddDays(day);

        /// <summary>Takes away what does not go with the rest any more.</summary>
        internal void Settle(bool isNext, long nowUtc)
        {
            // The box reads `today` from the first draw on, and that is the day then.
            if (Leaves != AtHour) Date = null;
            else Date ??= TacSimOwnTime.DateOf(nowUtc);
            if (HasArriveHour && !CanArriveAtHour(isNext)) (Arrives, ArriveHour) = (string.Empty, string.Empty);
            if (!HasLeaveHour) Late = string.Empty;
        }

        /// <summary>The moment that it is to leave at, or null without a typed hour that can be read. A daily one has none.</summary>
        internal long? LeavesUtc(long nowUtc) => Leaves == AtHour ? TacSimOwnTime.MomentOf(LeaveHour, DayAt(nowUtc), nowUtc) : null;

        /// <summary>The next such hour after it has left.</summary>
        internal long? ArrivesUtc(long nowUtc)
        {
            if (!HasArriveHour) return null;
            long from = LeavesUtc(nowUtc) ?? nowUtc + SpanOf(Leaves);
            for (int day = 0; day <= MostDays + 2; day++)
                if (TacSimOwnTime.MomentOf(ArriveHour, day, nowUtc) is long there && there > from) return there;
            return null;
        }

        private static long SpanOf(string span) =>
            span.Length > 2 && span[0] == '+' && long.TryParse(span.Substring(1, span.Length - 2), NumberStyles.None, CultureInfo.InvariantCulture, out long number) ? number * (span.EndsWith("h", StringComparison.Ordinal) ? 3_600L : 60L) : 0L;

        /// <summary>What an hour of arrival can cost that the ship leaves too late for.</summary>
        internal static string TooLateFor(long arrivesUtc) => $"If the ship leaves too late for {TacSimOwnTime.Clock(arrivesUtc).Substring(0, 5)}, it sails as soon as it can and may burn all the fuel that it can spare.";

        /// <summary>Why no order can be made of it, or null when one can.</summary>
        internal string WhyNot(long nowUtc)
        {
            if (string.IsNullOrEmpty(To)) return "Pick a place.";
            if (HasLeaveHour && TacSimOwnTime.MomentOf(LeaveHour, 0, nowUtc) == null) return NoHour;
            if (LeavesUtc(nowUtc) is long leaves)
            {
                if (leaves < nowUtc + TacSimDraftOrder.PastSecs) return HourPassed;
                if (leaves > nowUtc + WeekSecs) return TooFar;
            }
            if (HasArriveHour && TacSimOwnTime.MomentOf(ArriveHour, 0, nowUtc) == null) return NoHour;
            return Fuel.Length > 0 && TacSimEconomyParsers.WholeOf(Fuel, TacSimEconomyParsers.MaxOrderAmount) == null ? BadFuel : null;
        }

        /// <summary>The order, or null while <see cref="WhyNot"/> has a word.</summary>
        internal TacSimDraftOrder Order(long nowUtc)
        {
            if (WhyNot(nowUtc) != null) return null;
            string at = Leaves == Daily ? $"daily {TacSimOwnTime.TypedAsUtc(LeaveHour, nowUtc)}" : Leaves == AtHour ? null : Leaves;
            string line = TacSimEconomyParsers.FormatSailingOrderLegCommand("depart", destPortId: To, via: Via, departAt: at, departUntil: Late, arrive: HasArriveHour ? null : Arrives,
                fuelT: TacSimEconomyParsers.WholeOf(Fuel, TacSimEconomyParsers.MaxOrderAmount));
            if (line.Length == 0) return null;
            var order = TacSimDraftOrder.Of(line, nowUtc);
            (order.LeavesUtc, order.ArrivesUtc) = (LeavesUtc(nowUtc), ArrivesUtc(nowUtc));
            return order;
        }

        /// <summary>`today`, `tomorrow`, and `Wed 30 Dec` for every other day, by the player's own calendar.</summary>
        internal static string DayName(int day, long nowUtc)
        {
            if (day == 0 || day == 1) return day == 0 ? "today" : "tomorrow";
            return TacSimOwnTime.MomentOf("12:00", day, nowUtc) is long noon ? TacSimOwnTime.DayAndHour(noon).Split(',')[0] : $"in {day} days";
        }
    }

    /// <summary>The form of a departure, as it is drawn.</summary>
    internal sealed partial class TacSimPlanForm
    {
        private static readonly TacSimKitChoice[] LeaveChoices =
        {
            new TacSimKitChoice(string.Empty, "When its turn comes"), new TacSimKitChoice("+15m", "In 15 min"), new TacSimKitChoice("+1h", "In 1 h"), new TacSimKitChoice("+4h", "In 4 h"),
            new TacSimKitChoice(TacSimDepartFields.AtHour, "At an hour"), new TacSimKitChoice(TacSimDepartFields.Daily, "Every day at an hour"),
        };
        private const float HourWidth = 84f, DayWidth = 120f, Gap = 8f;

        private static string WordsOf(IEnumerable<TacSimKitChoice> choices, string id) => choices.FirstOrDefault(choice => choice.Id == id).Words;

        /// <summary>The routes that the port has to this place, for a departure from this berth. None where nobody can say.</summary>
        private List<(string Id, string Label)> WaysTo(string port) => _hud.Trade?.Passages.Ports?.Find(at => at.Venue == port)?.Via ?? new List<(string, string)>();

        private void DrawDepart(long now)
        {
            int at = _hud.PlanDraft.Orders.Count;
            bool isNext = _hud.PlanAhead.IsNext(at);
            _depart.Settle(isNext, now);
            var places = _hud.PlanAhead.PlacesFor(at);
            string name = places.FirstOrDefault(place => place.Venue == _depart.To).Name;
            // The place can be gone: the ship lies at another port now. While nobody says where it can go, what was picked stays.
            if (name == null && places.Count > 0) _depart.To = null;
            name ??= _depart.To == null ? null : TacSimReference.PortName(_depart.To);
            var about = _hud.Trade?.Passages.Ports?.Find(place => place.Venue == _depart.To)?.About;
            var to = Field("to", "Where to", null);
            Box(to, "to", new TacSimKitBoxLook { Words = name, Hint = "Pick a place", Aside = about?.Kind, IsOfQuest = name != null && _depart.To == _hud.PortOfTheQuest, WhyOff = places.Count == 0 ? "no place is known" : null }, 0f, Wide,
                () => OpenPicker(_places, "to", TacSimSailingPlaces.Of(_hud, places, isNext), _depart.To, venue => _depart.To = venue));

            var choices = LeaveChoices;
            bool hour = _depart.Leaves == TacSimDepartFields.AtHour, daily = _depart.Leaves == TacSimDepartFields.Daily;
            string hint = _depart.Leaves.StartsWith("+", StringComparison.Ordinal) ? "Counted from when it is filed." : hour ? "Hours are in your own time. A week ahead at most." : daily ? "Hours are in your own time." : null;
            var leaves = Field("leaves", "When to leave", hint);
            Box(leaves, "leaves", new TacSimKitBoxLook { Words = WordsOf(choices, _depart.Leaves) }, 0f, hour ? Wide - DayWidth - HourWidth - 2f * Gap : daily ? Wide - HourWidth - Gap : Wide,
                () => OpenMenu("leaves", choices, _depart.Leaves, id => _depart.Leaves = id));
            if (hour)
            {
                var days = Enumerable.Range(0, TacSimDepartFields.MostDays + 1).Select(day => new TacSimKitChoice($"day{day}", TacSimDepartFields.DayName(day, now))).ToArray();
                int picked = _depart.DayAt(now);
                Box(leaves, "day", new TacSimKitBoxLook { Words = TacSimDepartFields.DayName(picked, now) }, Wide - DayWidth - HourWidth - Gap, DayWidth,
                    () => OpenMenu("day", days, $"day{picked}", id => _depart.PickDay(int.Parse(id.Substring(3), CultureInfo.InvariantCulture), now)));
            }
            if (hour || daily) Hour(leaves, "leaveHour", _depart.LeaveHour, words => _depart.LeaveHour = words);

            var arrivals = TacSimArrival.Later.Select(span => new TacSimKitChoice(span, $"{TacSimArrival.SpanName(span)} after leaving")).Prepend(new TacSimKitChoice(string.Empty, "Soonest")).ToList();
            if (_depart.CanArriveAtHour(isNext)) arrivals.Add(new TacSimKitChoice(TacSimDepartFields.AtHour, "At an hour"));
            var there = Field("arrives", "When to be there", "24 h after leaving at most.");
            Box(there, "arrives", new TacSimKitBoxLook { Words = WordsOf(arrivals, _depart.Arrives) }, 0f, _depart.HasArriveHour ? Wide - HourWidth - Gap : Wide, () => OpenMenu("arrives", arrivals, _depart.Arrives, id => _depart.Arrives = id));
            if (_depart.HasArriveHour) Hour(there, "arriveHour", _depart.ArriveHour, words => _depart.ArriveHour = words);

            DrawMore(now, isNext);
        }

        private void Hour(RectTransform on, string key, string words, Action<string> edit) =>
            Typed(on, key, new TacSimKitFieldLook { Hint = "07:10", Words = words, IsWrong = words.Length > 0 && TacSimOwnTime.MomentOf(words, 0, TacSimOwnTime.Now) == null }, Wide - HourWidth, HourWidth, edit);

        private void DrawMore(long now, bool isNext)
        {
            var ways = isNext ? WaysTo(_depart.To) : new List<(string Id, string Label)>();
            if (!ways.Exists(way => way.Id == _depart.Via)) _depart.Via = string.Empty;
            int fields = 1 + (_depart.HasLeaveHour ? 1 : 0) + (ways.Count > 0 ? 1 : 0);
            More(fields);
            if (!_depart.IsMoreOpen) return;
            if (_depart.HasLeaveHour)
            {
                // The first choice sends nothing: one departure may leave however late, and a daily one waits for the next day.
                var late = new[] { "+1h", "+4h", "+12h", "+24h" }.Select(span => new TacSimKitChoice(span, TacSimArrival.SpanName(span))).Prepend(new TacSimKitChoice(string.Empty, _depart.Leaves == TacSimDepartFields.Daily ? "Not late" : "No limit")).ToList();
                Segments(Field("late", "Leave late, up to", null), "late", late, _depart.Late, 0f, Wide, id => _depart.Late = id);
            }
            if (ways.Count > 0)
                Segments(Field("via", "Route", null), "via", ways.Select(way => new TacSimKitChoice(way.Id, $"Via {way.Label}")).Prepend(new TacSimKitChoice(string.Empty, "The fastest")).ToList(), _depart.Via, 0f, Wide, id => _depart.Via = id);
            string burns = _depart.Fuel.Length == 0 && _depart.ArrivesUtc(now) is long there
                ? $"{TacSimDepartFields.TooLateFor(there)} A limit prevents that." : null;
            Typed(Field("fuel", "Most fuel to burn", burns), "fuel", new TacSimKitFieldLook { Hint = "no limit", Unit = "t", Words = _depart.Fuel, IsWrong = _depart.Fuel.Length > 0 && TacSimEconomyParsers.WholeOf(_depart.Fuel, TacSimEconomyParsers.MaxOrderAmount) == null }, 0f, Wide, words => _depart.Fuel = words);
        }
    }
}
