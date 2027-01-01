using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// One order of a plan that is about to be filed. The price limit is the player's to change, so it stands beside the order, and an hour of the
    /// clock stands there too: a draft can lie for hours, and the same words would mean another day then.
    /// </summary>
    public sealed class TacSimDraftOrder
    {
        /// <summary>From here on a clock that is some seconds off could make another day of an hour of the clock.</summary>
        private const long HourIsSureSecs = 23 * 3_600L;
        /// <summary>So much before its moment an order counts as past: a clock that is slow would file it for tomorrow.</summary>
        internal const long PastSecs = 120L;
        /// <summary>A span is rounded up to the minute, and the clock of this computer can be some seconds off. What is further off is another hour.</summary>
        private const long OffSecs = 150L;
        private const long DaySecs = 86_400L;

        /// <summary>The order without its price limit and without its moments, as `+ship/order` takes it.</summary>
        public string Text = string.Empty;
        /// <summary>`max` of a buy and `min` of a sale, and nothing for an order that has no price.</summary>
        public string LimitWord = string.Empty;
        /// <summary>The limit in credits for each unit, as it was typed. Nothing is no limit.</summary>
        public string Limit = string.Empty;
        /// <summary>The moment of a departure at an hour of the clock, or null for any other. <see cref="Text"/> has no `at=` then.</summary>
        internal long? LeavesUtc;
        /// <summary>The moment of an arrival at an hour of the clock, or null. <see cref="Text"/> has no `arrive=` then.</summary>
        internal long? ArrivesUtc;

        /// <param name="command">Such as `+ship/order buy metals 20 max=210 short=hold`. Its hours of the clock are in UTC, and they are the next ones.</param>
        public static TacSimDraftOrder Of(string command) => Of(command, TacSimOwnTime.Now);

        internal static TacSimDraftOrder Of(string command, long nowUtc)
        {
            var words = command.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Skip(1).ToList();
            string limitWord = words[0] == "buy" ? "max" : words[0] == "sell" ? "min" : string.Empty;
            string limit = limitWord.Length == 0 ? null : words.Find(word => word.StartsWith(limitWord + "=", StringComparison.Ordinal));
            if (limit != null) words.Remove(limit);
            var order = new TacSimDraftOrder { LimitWord = limitWord, Limit = limit?.Substring(4) ?? string.Empty };
            if (words[0] == "depart")
            {
                // The server takes the hour of departure also when it is now, and of the arrival only one after she leaves.
                order.LeavesUtc = Taken(words, "at=", nowUtc);
                if (!words.Contains("at=daily")) order.ArrivesUtc = Taken(words, "arrive=", (order.LeavesUtc ?? nowUtc + SpanOf(words)) + 1L);
            }
            order.Text = string.Join(" ", words);
            return order;
        }

        internal TacSimDraftOrder Copy() => new TacSimDraftOrder { Text = Text, LimitWord = LimitWord, Limit = Limit, LeavesUtc = LeavesUtc, ArrivesUtc = ArrivesUtc };

        /// <summary>Takes an hour of the clock out of the words: the first such second from <paramref name="from"/> on. Null when there is none.</summary>
        private static long? Taken(List<string> words, string key, long from)
        {
            int at = words.FindIndex(word => word.StartsWith(key, StringComparison.Ordinal));
            if (at < 0 || !TimeSpan.TryParseExact(words[at].Substring(key.Length), "hh\\:mm", CultureInfo.InvariantCulture, out var hour)) return null;
            words.RemoveAt(at);
            long moment = from - from % DaySecs + (long)hour.TotalSeconds;
            return moment < from ? moment + DaySecs : moment;
        }

        /// <summary>How long after the filing it leaves, by `at=+15m`. 0 for any other order.</summary>
        private static long SpanOf(List<string> words)
        {
            string at = words.Find(word => word.StartsWith("at=+", StringComparison.Ordinal));
            return at != null && long.TryParse(at.Substring(4, at.Length - 5), NumberStyles.None, CultureInfo.InvariantCulture, out long number) ? number * (at.EndsWith("h", StringComparison.Ordinal) ? 3_600L : 60L) : 0L;
        }

        private static List<string> Words(string text) => text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).ToList();
        private string Word(int index) => Words(Text).ElementAtOrDefault(index) ?? string.Empty;

        /// <summary>`buy`, `sell`, `depart`, `await` or `stop`.</summary>
        internal string Kind => Word(0);
        /// <summary>The good of a buy or a sale, or nothing.</summary>
        internal string Good => LimitWord.Length > 0 ? Word(1) : string.Empty;
        /// <summary>Where a departure goes, or null for any other order.</summary>
        internal string To => Kind == "depart" ? Word(1) : null;
        /// <summary>A departure that waits for an hour of its own.</summary>
        internal bool HasHour => LeavesUtc.HasValue || Kind == "depart" && Words(Text).Exists(word => word.StartsWith("at=", StringComparison.Ordinal));
        /// <summary>It buys as much as the next departure takes.</summary>
        internal bool IsFill => Kind == "buy" && Word(2) == "fill";

        /// <summary>Whether a limit can be sent: none, or whole credits up to the most that the server takes.</summary>
        public static bool IsGoodLimit(string limit) => WhyBadLimit(limit) == null;

        /// <summary>Why a limit cannot be sent, or null when it can.</summary>
        internal static string WhyBadLimit(string limit)
        {
            if (limit.Length == 0 || TacSimEconomyParsers.WholeOf(limit, TacSimEconomyParsers.MaxOrderLimit).HasValue) return null;
            return limit[0] != '0' && limit.All(sign => sign >= '0' && sign <= '9') ? "A price limit is at most 1,000,000 credits." : "A price limit is a whole number of credits, or nothing.";
        }

        /// <summary>As it would be sent now.</summary>
        public string Typed => TypedAt(TacSimOwnTime.Now);

        /// <summary>As it is sent at <paramref name="nowUtc"/>. A moment is the same one at each sending, however much later that is.</summary>
        internal string TypedAt(long nowUtc)
        {
            if (LeavesUtc == null && ArrivesUtc == null) return LimitWord.Length > 0 && Limit.Length > 0 ? $"{Text} {LimitWord}={Limit}" : Text;
            var words = Words(Text);
            if (LeavesUtc is long leaves) words.Insert(2, $"at={HourOrSpan(leaves, nowUtc)}");
            if (ArrivesUtc is long there)
            {
                int fuel = words.FindIndex(word => word.StartsWith("fuel=", StringComparison.Ordinal));
                words.Insert(fuel < 0 ? words.Count : fuel, $"arrive={Hour(there)}");
            }
            return string.Join(" ", words);
        }

        private static string Hour(long utc) => DateTimeOffset.FromUnixTimeSeconds(utc).UtcDateTime.ToString("HH:mm", CultureInfo.InvariantCulture);

        /// <summary>An hour of the clock stays the same minute however late it is sent. For a later day it is a span, rounded up.</summary>
        private static string HourOrSpan(long utc, long nowUtc) => utc - nowUtc < HourIsSureSecs ? Hour(utc) : $"+{(utc - nowUtc + 59L) / 60L}m";

        /// <summary>One of its moments is over, or so near that it could be when the server reads it.</summary>
        internal bool IsPast(long nowUtc) => LeavesUtc < nowUtc + PastSecs || LeavesUtc == null && ArrivesUtc - SpanOf(Words(Text)) < nowUtc + PastSecs;

        /// <summary>
        /// The voyage of a departure, for its figures, or null for any other order. The server counts an arrival from now, so for a departure at a
        /// moment of its own the time between the two stands for it.
        /// </summary>
        internal TacSimDeparting Voyage(long nowUtc)
        {
            var voyage = TacSimDeparting.Of($"+ship/order {Text}");
            if (voyage == null) return null;
            voyage.HasHour = HasHour;
            if (ArrivesUtc is long there) voyage.Arrive = LeavesUtc is long leaves ? $"+{(there - leaves) / 60L}m" : Hour(there);
            return voyage;
        }

        /// <summary>The server reads another moment than the one that was picked, so one of the two clocks is wrong.</summary>
        /// <param name="what">`what` of its row in the answer.</param>
        internal bool IsReadAsAnother(JsonNode what)
        {
            bool IsOff(long? picked, string key) => picked.HasValue && what[key].IsNumber && Math.Abs(what.Long(key) - picked.Value) > OffSecs;
            return IsOff(LeavesUtc, "not_before_utc") || IsOff(ArrivesUtc, "arrive_utc");
        }
    }

    /// <summary>One order of the answer, in its parts. Plain text.</summary>
    internal sealed class TacSimPlanAnswerRow
    {
        /// <summary>Its number on the plan, or null before it is filed.</summary>
        internal int? Id;
        /// <summary>The order as it was sent.</summary>
        internal string Typed;
        /// <summary>The sentence of the server for it, or nothing for an order that is refused.</summary>
        internal string Summary;
        /// <summary>What a buy or a sale would do as things stand, or nothing.</summary>
        internal string Forecast;
        /// <summary>Why it is refused, or nothing.</summary>
        internal string Refused;
        internal bool IsRefused => Refused.Length > 0;
        /// <summary>`what` of the order, or null for one that is refused.</summary>
        internal JsonNode What;
        /// <summary>The most that a buy with a limit pays, or null.</summary>
        internal long? MostMinor;
    }

    /// <summary>What the server says of a plan, from the pushed frame `port.plan`. Plain text.</summary>
    public sealed class TacSimPlanAnswer
    {
        public bool Filed;
        /// <summary>Whether it can be filed as it stands.</summary>
        public bool Good;
        /// <summary>Whether it is filed on a second press only.</summary>
        public bool Asks;
        public bool Spends;
        public bool Departs;
        /// <summary>Its first departure, or null when there is none or nobody can say where to.</summary>
        public TacSimDeparting Leaves;
        /// <summary>What the buys can cost and that she leaves, or why nothing can be filed.</summary>
        public string Summary = string.Empty;
        /// <summary>For each order what it is and what it would do now, or why it is refused.</summary>
        public readonly List<(string Head, string Note, bool Refused)> Rows = new List<(string, string, bool)>();
        public long? Rev;
        /// <summary>Where the first of the new orders runs: the word of the port, and its name.</summary>
        public string From, FromName;
        /// <summary>The ship that the orders are for, or null when the server did not say.</summary>
        public string ShipId;
        /// <summary>The numbers that they got on the plan, in their order. None before they are filed.</summary>
        internal readonly List<int> Ids = new List<int>();
        /// <summary>In how many seconds after the answer the forecasts come again, or null when they are there.</summary>
        internal long? ForecastsInSecs;
        /// <summary>The same orders as <see cref="Rows"/>, in their parts.</summary>
        internal readonly List<TacSimPlanAnswerRow> Parts = new List<TacSimPlanAnswerRow>();

        public static TacSimPlanAnswer Read(JsonNode frame)
        {
            var schema = frame["schema"];
            if (schema.Str("id") != TacSimPlanDraft.Feed || schema.StrictInt("version", -1) != 1) return null;
            var orders = frame["orders"].AsArray() ?? new List<JsonNode>();
            long? refused = frame["refused_count"].IsNumber ? frame.Long("refused_count") : (long?)null;
            long now = frame.Long("now_utc", 0);
            string whole = TacSimOwnTime.Said(frame.Str("refused_text"), now);
            string kind = frame.Str("act_kind");
            int departs = orders.FindIndex(row => row["what"].Str("kind") == "depart");
            var it = new TacSimPlanAnswer
            {
                Filed = frame.Bool("filed"),
                Good = whole.Length == 0 && refused == 0,
                // An act that this client does not know is asked about too.
                Asks = kind != "plain",
                Spends = kind == "spending",
                Departs = departs >= 0 || kind == "ending",
                Leaves = departs >= 0 ? TacSimDeparting.Of(orders[departs]["what"]) : null,
                Rev = frame["rev"].IsNumber ? frame.Long("rev") : (long?)null,
                From = frame["from"].Str("venue"),
                FromName = frame["from"].Str("port_name"),
                ShipId = frame.Str("hull_id"),
                ForecastsInSecs = frame["forecasts_from_utc"].IsNumber ? Math.Max(1L, frame.Long("forecasts_from_utc") - now) : (long?)null
            };
            if (it.Leaves != null) it.Leaves.First = departs == 0;
            it.Summary = whole.Length > 0 ? whole
                : it.Good ? it.DoesWords(frame)
                : $"{refused?.ToString() ?? "Some"} of {orders.Count} orders are refused, so none is filed.";
            foreach (var row in orders)
            {
                string why = TacSimOwnTime.Said(row.Str("refused_text"), now);
                string words = TacSimOwnTime.Said(row.Str("summary"), now);
                if (words.Length == 0) words = row.Str("typed_text") ?? TacSimFeedWords.Unknown;
                if (row["id"].IsNumber) it.Ids.Add(row.Int("id"));
                it.Parts.Add(new TacSimPlanAnswerRow
                {
                    Id = row["id"].IsNumber ? row.Int("id") : (int?)null, Typed = row.Str("typed_text") ?? string.Empty, Summary = TacSimOwnTime.Said(row.Str("summary"), now),
                    Forecast = why.Length > 0 || row["forecast"].IsNull ? string.Empty : TacSimSailingPlan.ForecastWords(row), Refused = why, What = row["what"],
                    MostMinor = row["most_minor"].IsNumber ? row.Long("most_minor") : (long?)null
                });
                it.Rows.Add(($"{row.Str("number")}. {words}", why.Length > 0 ? why : row["forecast"].IsNull ? string.Empty : TacSimSailingPlan.ForecastWords(row), why.Length > 0));
            }
            return it;
        }

        private string DoesWords(JsonNode frame)
        {
            if (Filed) return "Filed on the sailing plan.";
            if (!Spends && !Departs) return "It buys nothing.";
            string leaves = Departs ? $"She leaves{(Leaves != null ? $" for {Leaves.Name}" : string.Empty)} by herself when it is due, also while you are logged off." : string.Empty;
            return $"{(Spends ? SpendWords(frame) : string.Empty)} {leaves}".Trim();
        }

        private static string SpendWords(JsonNode frame)
        {
            if (frame["most_minor"].IsNull) return "The buys have no price limit, so they pay what the board asks.";
            string most = frame.Str("most_text");
            int open = frame.Int("unlimited_buy_count");
            return open == 0
                ? $"The buys spend {most} at most."
                : $"The buys with a price limit spend {most} at most. {open} without one pay what the board asks.";
        }
    }

    /// <summary>
    /// What stands under "To file" (doc 53 units CL.7 and CL.34, rulings Q-53-8 and of 2026-12-31): each new order of a sailing plan goes in here,
    /// behind those that are there already. The player sees them, changes their limits and their order, and the game takes all of them or none.
    ///
    /// The server says what they would do (`+ship/order check`), and its answer comes as the pushed frame `port.plan`. Nothing is checked and
    /// nothing is filed by itself: <see cref="Check"/> and <see cref="File"/> are presses of the player, and the press on File is the second one of
    /// Q-53-7. The twins are the web's `planDraft.svelte.ts`, and `fixtures/plan_draft.json` has the words of both. The terminal files no runs.
    ///
    /// The orders are those of one ship. When the player commands another one they are put aside with it, and come back with it.
    /// </summary>
    public sealed class TacSimPlanDraft
    {
        public const string Feed = "port.plan";
        /// <summary>No answer to the last orders that were sent to be filed was seen, and the sailing plan is another one now.</summary>
        public const string MayBeFiled = "The sailing plan has changed since orders were last sent to be filed, so those may be filed already. Look at the plan before you file these.";
        /// <summary>How long it waits for the frame.</summary>
        public const float AnswerSecs = 5f;
        internal const string HasChanged = "The filed plan has changed since the check.";
        internal const string AnotherHour = "The game reads another hour for this departure. Look at the clock of this computer.";
        /// <summary>How long it waits for the filed orders on the plan.</summary>
        private const float ReadSecs = 10f;

        public enum Stage { Draft, Checking, Checked, Filing, Filed, NoAnswer }

        /// <summary>Orders that were sent to be filed, and no answer to them was seen yet.</summary>
        private sealed class Sending
        {
            public List<string> Typed;
            /// <summary>The same objects as in the draft, since a limit can be another one when the answer comes.</summary>
            public List<TacSimDraftOrder> Orders;
            /// <summary>The revision that they were sent for.</summary>
            public long? Rev;
        }

        /// <summary>The draft of a ship that the player does not command now.</summary>
        private sealed class Aside
        {
            public string Label;
            public List<TacSimDraftOrder> Orders;
            public Sending Lost;
        }

        private readonly Action<string> _send;
        private readonly Func<float> _now;
        private readonly Action _changed;
        private readonly Func<string> _stops;
        private readonly Dictionary<string, Aside> _aside = new Dictionary<string, Aside>();
        private string _ship;
        /// <summary>What the last check asked about.</summary>
        private List<string> _sent = new List<string>();
        private float _givesUpAt;
        /// <summary>It outlives the orders themselves, since the same button makes the same ones again. It holds until the server says what became of them.</summary>
        private Sending _lost;
        /// <summary>The revision of the plan as it was read last. A lower one than an answer has is from an older frame.</summary>
        private long? _seenRev;
        private long? _filedRev;
        private float _filedAt;

        public string Label { get; private set; } = string.Empty;
        public List<TacSimDraftOrder> Orders { get; private set; } = new List<TacSimDraftOrder>();
        public TacSimPlanAnswer Answer { get; private set; }
        public Stage State { get; private set; }
        /// <summary>The answer to the last check holds no longer, because the filed plan has changed.</summary>
        internal bool IsOutdated { get; private set; }

        /// <param name="changed">Draws it anew.</param>
        /// <param name="stops">Why nothing can be checked and filed now, whatever the orders are: no connection, no room, no reach. Null when it can.</param>
        public TacSimPlanDraft(Action<string> send, Func<float> now, Action changed, Func<string> stops = null)
        {
            _send = send;
            _now = now;
            _changed = changed;
            _stops = stops;
        }

        public bool IsOpen => Orders.Count > 0;
        public bool IsBusy => State == Stage.Checking || State == Stage.Filing;
        /// <summary>Why nothing can be checked and filed now, or null.</summary>
        internal string Stops => _stops?.Invoke();
        /// <summary>The moment of one of them is over.</summary>
        internal bool HasPast => Orders.Exists(order => order.IsPast(TacSimOwnTime.Now));
        /// <summary>Whether the next press asks what they would do.</summary>
        internal bool CanCheck => IsOpen && !IsBusy && !HasBadLimit && !HasPast && Stops == null;
        /// <summary>Whether the next press files it.</summary>
        public bool CanFile => IsOpen && State == Stage.Checked && Answer != null && Answer.Good && !HasPast && !Orders.Where((_, index) => IsReadAsAnother(index)).Any() && Stops == null;
        public bool HasBadLimit => Orders.Exists(order => !TacSimDraftOrder.IsGoodLimit(order.Limit));
        /// <summary>The server reads another hour for this order than the player picked. It says <see cref="AnotherHour"/>.</summary>
        internal bool IsReadAsAnother(int index) => State == Stage.Checked && Answer != null && index < Answer.Parts.Count && Orders[index].IsReadAsAnother(Answer.Parts[index].What);
        /// <summary>Why this order cannot be checked or filed as it stands, or null. The player can change or remove it.</summary>
        internal string WhyNot(int index)
        {
            var order = Orders[index];
            return TacSimDraftOrder.WhyBadLimit(order.Limit)
                ?? (order.IsPast(TacSimOwnTime.Now) ? $"The hour of {(order.LeavesUtc.HasValue ? "this departure" : "arrival")} has passed. Remove it and add it again." : IsReadAsAnother(index) ? AnotherHour : null);
        }

        /// <summary>Orders were sent to be filed, and nobody has said what became of them.</summary>
        internal bool MayBeLost => _lost != null && State != Stage.Filing;
        /// <summary>Orders are on their way, or they are filed and the plan that was read last has not got them yet. So nobody can say where it ends.</summary>
        internal bool IsOut => State == Stage.Filing || _filedRev is long filed && !(_seenRev >= filed) && _now() - _filedAt < ReadSecs;

        /// <summary>What the window says of it. Plain text.</summary>
        public string Words
        {
            get
            {
                switch (State)
                {
                    case Stage.Checking: return "The game was asked what it would do.";
                    case Stage.Filing: return "It was sent.";
                    case Stage.NoAnswer: return "The game did not answer. The log has what it said.";
                    case Stage.Draft:
                        return Orders.Select(order => TacSimDraftOrder.WhyBadLimit(order.Limit)).FirstOrDefault(why => why != null)
                            ?? (IsOutdated ? HasChanged : _lost != null && IsOpen ? "The game did not answer. The log has what it said." : "Nothing is filed yet.");
                    default: return (_lost != null ? MayBeFiled + " " : string.Empty) + (Answer?.Summary ?? string.Empty);
                }
            }
        }

        // ---- The orders ---------------------------------------------------------------------------------------------

        /// <summary>Puts orders behind those that are here. Nothing is asked and nothing is sent.</summary>
        /// <returns>False while the orders before them are on their way: then nothing is added.</returns>
        internal bool Add(string label, IReadOnlyList<TacSimDraftOrder> orders)
        {
            if (orders.Count == 0 || State == Stage.Filing) return false;
            Label = IsOpen && Label != label ? $"{Orders.Count + orders.Count} orders" : label;
            Insert(Orders.Count, orders);
            return true;
        }

        /// <param name="commands">Of `+ship/order`. An hour of the clock in them is in UTC, and it is the next one from now.</param>
        internal bool Add(string label, IReadOnlyList<string> commands) => Add(label, commands.Select(command => TacSimDraftOrder.Of(command)).ToList());

        internal void Insert(int at, IReadOnlyList<TacSimDraftOrder> orders)
        {
            if (orders.Count == 0 || State == Stage.Filing) return;
            // A window can add the same list twice, and each order here has a limit and a fate of its own.
            Orders.InsertRange(Math.Max(0, Math.Min(at, Orders.Count)), orders.Select(order => order.Copy()));
            Touch();
        }

        internal void Remove(int index)
        {
            if (index < 0 || index >= Orders.Count || State == Stage.Filing) return;
            Orders.RemoveAt(index);
            if (Orders.Count == 0) Label = string.Empty;
            Touch();
        }

        /// <summary>Moves an order by so many places, and not beyond the ends.</summary>
        internal void Move(int index, int by)
        {
            int to = index + by;
            if (index < 0 || index >= Orders.Count || to < 0 || to >= Orders.Count || by == 0 || State == Stage.Filing) return;
            var order = Orders[index];
            Orders.RemoveAt(index);
            Orders.Insert(to, order);
            Touch();
        }

        public void SetLimit(int index, string limit)
        {
            limit = (limit ?? string.Empty).Trim();
            if (index < 0 || index >= Orders.Count || State == Stage.Filing || Orders[index].Limit == limit) return;
            Orders[index].Limit = limit;
            Touch();
        }

        /// <summary>Drops all orders. What was sent to be filed can be filed all the same, and that is not forgotten.</summary>
        public void Close()
        {
            if (State == Stage.Filing) return;
            Orders = new List<TacSimDraftOrder>();
            Label = string.Empty;
            Touch();
        }

        /// <summary>Any change makes the last answer one to other orders.</summary>
        private void Touch()
        {
            Answer = null;
            State = Stage.Draft;
            IsOutdated = false;
            _changed();
        }

        /// <summary>The window closes: that something is filed was said.</summary>
        internal void CloseVerdict()
        {
            if (State == Stage.Filed) Close();
        }

        /// <summary>
        /// Where the supplies for a departure go in: before the first departure that has not got both by itself, with the orders that it lacks. Null
        /// when each departure has them, and without one.
        /// </summary>
        /// <param name="filed">The goods that the filed plan fills up behind its last departure.</param>
        internal (int At, IReadOnlyList<string> Lacks)? DepartureWithoutFill(IEnumerable<string> filed)
        {
            var has = new HashSet<string>(filed);
            for (int i = 0; i < Orders.Count; i++)
            {
                if (Orders[i].IsFill) has.Add(Orders[i].Good);
                if (Orders[i].Kind != "depart") continue;
                var lacks = new[] { "propellant", "provisions" }.Where(good => !has.Contains(good)).ToList();
                if (lacks.Count > 0) return (i, lacks);
                has.Clear();
            }
            return null;
        }

        internal bool HasDeparture => Orders.Exists(order => order.Kind == "depart");

        /// <summary>Whether a line of the server's command language puts a new order on the plan. Each button puts such an order here instead.</summary>
        internal static bool IsNewOrder(string line)
        {
            var words = (line ?? string.Empty).ToLowerInvariant().Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            return words.Length > 1 && words[0] == "+ship/order" && (words[1] == "buy" || words[1] == "sell" || words[1] == "depart" || words[1] == "await" || words[1] == "stop");
        }

        // ---- What goes out, and what comes back ---------------------------------------------------------------------

        public void Check()
        {
            if (!CanCheck) return;
            Answer = null;
            IsOutdated = false;
            Transmit(Stage.Checking, "check");
        }

        public void File()
        {
            if (!CanFile) return;
            // The orders are still here while the line goes out: what sends it looks at them.
            _lost = new Sending { Orders = Orders.ToList(), Rev = Answer.Rev };
            Transmit(Stage.Filing, $"file{(Answer.Rev.HasValue ? $" rev={Answer.Rev}" : string.Empty)}{(string.IsNullOrEmpty(Answer.From) ? string.Empty : $" from={Answer.From}")}");
        }

        private void Transmit(Stage state, string act)
        {
            State = state;
            long now = TacSimOwnTime.Now;
            _sent = Orders.ConvertAll(order => order.TypedAt(now));
            if (state == Stage.Filing) _lost.Typed = _sent;
            _givesUpAt = _now() + AnswerSecs;
            _send($"+ship/order {act} {string.Join("; ", _sent)}");
            _changed();
        }

        /// <summary>Once a frame.</summary>
        public void Tick()
        {
            if (!IsBusy || _now() < _givesUpAt) return;
            State = Stage.NoAnswer;
            _changed();
        }

        /// <summary>The connection is lost, or the client could not send a line. The orders stay. Nobody knows whether a filing arrived.</summary>
        internal void Stopped()
        {
            if (State == Stage.Filing) State = Stage.NoAnswer;
            else if (State == Stage.Checking || State == Stage.Checked) (State, Answer) = (Stage.Draft, null);
            else return;
            _changed();
        }

        /// <summary>A `port.plan` frame. One that answers another command than the last check or the last filing is not taken.</summary>
        public void Observe(JsonNode frame)
        {
            var answer = TacSimPlanAnswer.Read(frame);
            if (answer == null) return;
            string act = frame.Str("act");
            var typed = answer.Parts.ConvertAll(row => row.Typed);
            if (answer.ShipId != null && _ship != null && answer.ShipId != _ship)
            {
                if (act != "file" || !_aside.TryGetValue(answer.ShipId, out var aside) || aside.Lost == null || !typed.SequenceEqual(aside.Lost.Typed)) return;
                if (answer.Filed) aside.Orders = Without(aside.Orders, aside.Lost);
                aside.Lost = null;
                return;
            }
            if (act == "file") ObserveFiling(answer, typed);
            // A check that is refused whole has no orders in it.
            else if (act == "check" && State == Stage.Checking && (typed.Count == 0 || typed.SequenceEqual(_sent))) ObserveCheck(answer);
        }

        private void ObserveCheck(TacSimPlanAnswer answer)
        {
            // The plan is still the one that they were sent for, so nothing was filed.
            if (_lost != null && answer.Rev.HasValue && _lost.Rev == answer.Rev) _lost = null;
            (State, Answer) = (Stage.Checked, answer);
            if (_seenRev > answer.Rev) Outdate();
            _changed();
        }

        /// <summary>It counts however late it comes: else the orders would stay here that are on the plan already.</summary>
        private void ObserveFiling(TacSimPlanAnswer answer, List<string> typed)
        {
            bool waits = State == Stage.Filing || State == Stage.NoAnswer;
            if (_lost == null || (typed.Count == 0 ? !waits : !typed.SequenceEqual(_lost.Typed))) return;
            var sent = _lost;
            _lost = null;
            if (answer.Filed)
            {
                (_filedRev, _filedAt) = (answer.Rev, _now());
                Orders = Without(Orders, sent);
                // None of them stands twice: here, and on the plan. What was added since stays, and it was not checked for the plan of now.
                (State, Answer) = Orders.Count == 0 ? (Stage.Filed, answer) : (Stage.Draft, null);
            }
            else if (waits) (State, Answer) = (Stage.Checked, answer);
            _changed();
        }

        private static List<TacSimDraftOrder> Without(List<TacSimDraftOrder> orders, Sending sent) => orders.Where(order => !sent.Orders.Contains(order)).ToList();

        // ---- The plan, the ship and the character -------------------------------------------------------------------

        /// <summary>The revision of the filed plan, each time that it was read. Null without a plan.</summary>
        internal void SeenRevision(long? rev)
        {
            _seenRev = rev;
            if (State != Stage.Checked || !(rev > Answer?.Rev)) return;
            Outdate();
            _changed();
        }

        private void Outdate()
        {
            (State, Answer) = (Stage.Draft, null);
            IsOutdated = true;
        }

        /// <summary>The ship that the player commands. The orders of another one are put aside, and those of this one come back, without an answer.</summary>
        internal void OfShip(string hullId)
        {
            if (string.IsNullOrEmpty(hullId) || hullId == _ship) return;
            if (_ship != null)
            {
                if (IsOpen || _lost != null) _aside[_ship] = new Aside { Label = Label, Orders = Orders, Lost = _lost };
                _aside.TryGetValue(hullId, out var mine);
                _aside.Remove(hullId);
                (Label, Orders, _lost) = (mine?.Label ?? string.Empty, mine?.Orders ?? new List<TacSimDraftOrder>(), mine?.Lost);
                (_seenRev, _filedRev) = (null, null);
                _ship = hullId;
                Touch();
                return;
            }
            _ship = hullId;
        }

        /// <summary>Another character can come: no order is theirs, and nothing that was filed counts for them.</summary>
        public void Forget()
        {
            _aside.Clear();
            (_lost, _ship, _seenRev, _filedRev) = (null, null, null, null);
            State = Stage.Draft;
            Close();
        }

        private readonly Dictionary<TacSimActCard, TacSimCardBox> _boxes = new Dictionary<TacSimActCard, TacSimCardBox>();
        /// <summary>The price limit of an order's card, or null.</summary>
        internal TacSimCardBox BoxOf(TacSimActCard card) => _boxes.TryGetValue(card, out var box) ? box : null;

        /// <summary>The departure of a run that waits for its second press, or null.</summary>
        internal TacSimDeparting Leaves => CanFile ? Answer.Leaves : null;

        /// <summary>A card for the run, and one for each of its orders. Rich text.</summary>
        /// <param name="figures">What <see cref="Leaves"/> takes, or nothing.</param>
        internal List<TacSimActCard> Cards(string figures)
        {
            var cards = new List<TacSimActCard>();
            _boxes.Clear();
            if (State == Stage.Filed)
                cards.Add(new TacSimActCard($"<color=#FFDF9E><b>TO FILE: {Esc(Label)}</b></color>\n{Esc(Words)}", new TacSimAct { Label = "Close", Local = Close }));
            if (!IsOpen) return cards;
            var head = new TacSimActCard($"<color=#FFDF9E><b>TO FILE: {Esc(Label)}</b></color>\n{Esc(string.Join("\n", new[] { Words, Stops, figures }.Where(line => !string.IsNullOrEmpty(line))))}");
            if (CanFile) head.Acts.Add(new TacSimAct { Label = Answer.Departs ? "Confirm Departure" : $"File All {Orders.Count}", Local = File });
            else if (!IsBusy) head.Acts.Add(new TacSimAct { Label = "Check", Local = Check });
            if (State != Stage.Filing) head.Acts.Add(new TacSimAct { Label = "Drop", Local = Close });
            cards.Add(head);
            for (int i = 0; i < Orders.Count; i++)
            {
                int at = i;
                var order = Orders[i];
                string not = order.Limit.Length > 0 && !TacSimDraftOrder.IsGoodLimit(order.Limit) ? null : WhyNot(i);
                bool answered = Answer != null && i < Answer.Rows.Count;
                string color = answered && Answer.Rows[i].Refused ? "#FF9A8A" : "#D8E8F4";
                string note = answered && Answer.Rows[i].Note.Length > 0 ? $"\n<color=#9FB4C6>{Esc(Answer.Rows[i].Note)}</color>" : string.Empty;
                var card = new TacSimActCard($"<color={color}>{Esc(answered ? Answer.Rows[i].Head : $"{i + 1}. {order.Typed}")}</color>{note}{(not == null ? string.Empty : $"\n<color=#FF9A8A>{Esc(not)}</color>")}");
                if (order.LimitWord.Length > 0 && !IsBusy)
                {
                    _boxes[card] = new TacSimCardBox
                    {
                        Label = order.LimitWord == "max" ? "Pay at most (cr), empty for no limit" : "Take at least (cr), empty for no limit",
                        Text = order.Limit,
                        OnTyped = limit => SetLimit(at, limit)
                    };
                }
                cards.Add(card);
            }
            return cards;
        }

        private static string Esc(string text) => MushProtocol.EscapeUnityRichText(text);
    }
}
