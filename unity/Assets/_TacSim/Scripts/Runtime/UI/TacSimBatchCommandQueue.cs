using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>
    /// <b>Several acts, sent one by one</b> (doc 53 unit CL.41): the server takes one act of a player at a time. An act
    /// goes out, its section is asked for, and the next goes when the answer shows that it is done. One that does not show
    /// in time, or whose gate is closed, stops the run, and nothing more of it is sent. No line of the server is read. The
    /// twin is `batchRun.svelte.ts` of the web.
    /// <para><b>The sales of a whole hold</b> go by their goods (plan PT15), and one of them does not stop the others. A
    /// sale is done when its goods are out, or sold and on their way out. Where the server says that a sale has to wait, the
    /// run sells to the others first, and then waits. A buyer that took only a part gets the rest too, if it
    /// takes more. One that cannot be made is left out. The end says which ones, and why, or that every lot is sold and what
    /// they bring by `sales`.</para>
    /// </summary>
    public sealed class TacSimBatchCommandQueue
    {
        /// <summary>What a kind of act changes, and what says that it cannot go out.</summary>
        private sealed class Kind
        {
            public string Feed;
            public string Section;
            public JsonNode Params;
            /// <summary>It reads differently once the act is done. It gets the section and the words of the command.</summary>
            public Func<JsonNode, string[], string> Reads;
            /// <summary>Whether the act is done, for one that a mere change does not show. It gets the section and what `Reads` gave before.</summary>
            public Func<JsonNode, string, bool> Done;
            /// <summary>Why the act cannot go out now, by its gate, or null.</summary>
            public Func<JsonNode, string[], string> Blocked = (_, _) => null;
        }

        /// <summary>How long the goods of a sale may take to leave before the next sale goes out without that. Until they have
        /// left, the server may still have the last act in hand.</summary>
        public const float HandOverSeconds = 2f;
        /// <summary>How often a sale goes out that does not show.</summary>
        private const int Tries = 2;
        /// <summary>How often the hold is asked for while every sale left has to wait. What they wait for has no hint.</summary>
        public const float AskEverySeconds = 5f;
        /// <summary>How long a run waits for the server to take more sales. They settle within two minutes.</summary>
        public const float RoomSeconds = 180f;

        /// <summary>What a sale of the hold sells, for a run that sells all of it.</summary>
        public sealed class HoldSale
        {
            /// <summary>As <see cref="TacSimTradeAndShipState.CanonicalCargoGoodSlug"/> writes it.</summary>
            public string Good;
            public string Label;
        }

        private const string Gone = "It is no longer on the list.";

        private static IEnumerable<JsonNode> Rows(JsonNode section) => (IEnumerable<JsonNode>)section["rows"].AsArray() ?? Array.Empty<JsonNode>();

        /// <summary>The row whose number the command names, as `7` or `#7`.</summary>
        private static JsonNode RowOf(JsonNode section, string[] words) =>
            Rows(section).FirstOrDefault(row => row.Long("id", -1).ToString() == words.ElementAtOrDefault(1)?.TrimStart('#'));

        /// <summary>An act on a row that its gate `can_...` lets through.</summary>
        private static string Blocked(JsonNode row, string act)
        {
            if (row == null) return Gone;
            var gate = PortGateButton.From(row, "can_" + act);
            return gate.Interactable ? null : gate.Reason ?? "It cannot be done now.";
        }

        private static readonly Kind Hold = new Kind
        {
            Feed = "port.trade", Section = "ship",
            Reads = (ship, _) => string.Join(";", new[] { "items", "supplies" }.Select(list =>
                string.Join(",", (ship["stowage"][list].AsArray() ?? new List<JsonNode>()).Select(item => $"{item.Str("good")} {item.Long("qty")}"))))
        };
        private static readonly Kind Collected = new Kind
        {
            Feed = "port.industry", Section = "orders", Params = TacSimWorksDesk.EveryOrder(),
            // While its goods are on the way, the order is `settling` and the act is not over.
            Reads = (orders, words) => RowOf(orders, words) is JsonNode row && (row.Bool("can_collect") || row.Bool("settling")) ? "open" : "done",
            Blocked = (orders, words) => Blocked(RowOf(orders, words), "collect")
        };

        private static JsonNode ClaimOf(JsonNode claims, string[] words) =>
            Rows(claims).FirstOrDefault(row => words.Length > 2 && row.Str("site") == words[1] && row.Str("block") == words[2]);

        private static bool IsOpen(JsonNode order) => order != null && order.Str("state") == "open";

        private static readonly Dictionary<string, Kind> Kinds = new Dictionary<string, Kind>(StringComparer.Ordinal)
        {
            ["+market/withdraw"] = new Kind
            {
                Feed = "port.finance", Section = "my_listings",
                Reads = (listings, words) => RowOf(listings, words)?.Bool("can_withdraw") == true ? "open" : "done",
                Blocked = (listings, words) => Blocked(RowOf(listings, words), "withdraw")
            },
            ["+market/accept"] = new Kind
            {
                Feed = "port.finance", Section = "my_orders",
                Reads = (orders, words) => IsOpen(RowOf(orders, words)) ? "open" : "done",
                Blocked = (orders, words) => IsOpen(RowOf(orders, words)) ? null : Gone
            },
            // A purchase leaves a paid order with a new number. A refused one can leave an open order, and that can push an
            // old one off the end of the list.
            ["+market/buy"] = new Kind
            {
                Feed = "port.finance", Section = "my_orders",
                Reads = (orders, _) => Rows(orders).Select(row => row.Long("id")).DefaultIfEmpty(0).Max().ToString(),
                Done = (orders, before) => Rows(orders).Any(row => !IsOpen(row) && row.Long("id") > long.Parse(before))
            },
            ["+market/sell"] = Hold,
            ["@inv/move"] = Hold,
            ["+works/collect"] = Collected,
            ["+yard/collect"] = Collected,
            ["+claim/renew"] = new Kind
            {
                Feed = "port.operations", Section = "claims", Params = TacSimFieldDesk.OwnClaims,
                Reads = (claims, words) => ClaimOf(claims, words)?["claim"].Long("term_end_ic").ToString() ?? string.Empty,
                Blocked = (claims, words) => Blocked(ClaimOf(claims, words), "renew")
            }
        };

        private sealed class Act
        {
            public string Command;
            public string[] Words;
            public Kind Kind;
            public Action<string> Send;
            /// <summary>The press that began the run has asked for it, or it needs none.</summary>
            public bool MayGo;
            public HoldSale Sale;
            /// <summary>A sale before it took only a part of the good.</summary>
            public bool IsRest;
        }

        /// <summary>The sale that is out: what the hold had of its good before, when it went, and how often.</summary>
        private sealed class SaleOut
        {
            public Act Act;
            public (long All, long Free) Before;
            public float? Since;
            public int Tries;
        }

        private readonly List<Act> _acts = new List<Act>();
        private readonly List<Action> _shown = new List<Action>();
        private readonly List<Action<string>> _onEnd = new List<Action<string>>();
        private int _sent;
        /// <summary>How many acts the run began with.</summary>
        private int _count;
        private bool _isOn;
        /// <summary>What was not sold, and why.</summary>
        private readonly List<string> _leftOut = new List<string>();
        /// <summary>The goods of a sale of the hold, those that were left out, and the newest sale before it.</summary>
        private readonly HashSet<string> _lots = new HashSet<string>(StringComparer.Ordinal);
        private readonly HashSet<string> _unsold = new HashSet<string>(StringComparer.Ordinal);
        private long? _soldBefore;
        private SaleOut _saleOut;
        /// <summary>
        /// When the run began to wait for the server to take more sales, null until the next <see cref="Tick"/>, and when it
        /// asked for the hold last.
        /// </summary>
        private (float? Since, float Asked)? _room;
        /// <summary>What the section of the act that is out said before it. Null while the next act waits for its section.</summary>
        private string _before;
        /// <summary>When the wait began. Null until the next <see cref="Tick"/>.</summary>
        private float? _waitsSince;

        /// <summary>Where the sections are read.</summary>
        public PortFeedStore Feeds { get; set; }
        /// <summary>Hears why a run stopped, how many went out and what was not sent, and of the sale of a hold also that it
        /// waits and how it went.</summary>
        public Action<string> OnStopped { get; set; }
        /// <summary>How long an act may take to show in its section. An act that ends in a later tick shows with a hint.</summary>
        public float StepTimeoutSeconds { get; set; } = 8f;
        public int PendingCount => _acts.Count - _sent;
        internal IEnumerable<string> CommandsForTests => _acts.Select(act => act.Command);
        /// <summary>Whether a run is on.</summary>
        public bool IsInFlight => _isOn;

        /// <summary>
        /// The sale of a whole hold that is on, or null: at which lot it is, of how many, and whether what is left has to wait for the buyers. It
        /// counts lots and never acts, since a lot can go out in two parts. One that was left out counts as passed.
        /// </summary>
        internal (int At, int Of, bool Waits)? HoldRun
        {
            get
            {
                if (!_isOn || _lots.Count == 0) return null;
                int waiting = _acts.Skip(_sent).Where(act => act.Sale != null && !act.IsRest).Select(act => act.Sale.Good).Distinct().Count();
                // With none on its way it is at the next one.
                return (Math.Min(_lots.Count, _lots.Count - waiting + (_saleOut == null ? 1 : 0)), _lots.Count, _room.HasValue);
            }
        }

        /// <summary>Whether the run that is on has one of these commands, a line each. It does not count what went out by itself.</summary>
        internal bool Goes(string lines) =>
            _isOn && !string.IsNullOrEmpty(lines) && Array.Exists(lines.Split('\n'), line => _acts.Exists(act => act.Command == line.Trim()));

        /// <summary>
        /// Adds acts behind those that wait. <paramref name="onEnd"/> hears null when every act is done, and otherwise what
        /// <see cref="OnStopped"/> hears. <paramref name="sales"/> names the goods of the commands that sell the whole hold.
        /// </summary>
        public void Enqueue(IReadOnlyList<string> commands, Action<string> send, Action<string> onEnd = null, IReadOnlyDictionary<string, HoldSale> sales = null)
        {
            bool begins = !IsInFlight;
            foreach (string command in commands)
            {
                if (string.IsNullOrWhiteSpace(command)) continue;
                var words = command.Trim().Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Select(word => word.Split('=')[0]).ToArray();
                if (!Kinds.TryGetValue(words[0], out var kind)) throw new ArgumentException($"no section shows that {words[0]} is done");
                if (Feeds != null && !_acts.Exists(act => act.Kind == kind)) _shown.Add(Feeds.Show(kind.Feed, new[] { kind.Section }, kind.Params));
                HoldSale sale = null;
                sales?.TryGetValue(command, out sale);
                _acts.Add(new Act { Command = command.Trim(), Words = words, Kind = kind, Send = send, MayGo = TacSimSecondPress.MayGo(command), Sale = sale });
                if (sale != null) _lots.Add(sale.Good);
                _count++;
                _isOn = true;
            }
            if (!IsInFlight) return;
            if (onEnd != null) _onEnd.Add(onEnd);
            if (begins) SendNext();
        }

        /// <summary>Looks at what the feeds have brought. The clock counts in real seconds.</summary>
        public void Tick(float now)
        {
            if (!IsInFlight) return;
            if (_saleOut != null)
            {
                ReadSale(now);
                return;
            }
            if (_room.HasValue)
            {
                WaitForRoom(now);
                return;
            }
            if (_before == null) SendNext();
            else if (IsDone(_acts[_sent - 1]))
            {
                _before = null;
                _waitsSince = null;
                SendNext();
            }
            if (!IsInFlight || _saleOut != null || _room.HasValue) return;
            _waitsSince ??= now;
            if (now - _waitsSince.Value >= StepTimeoutSeconds)
                Stop(_before == null ? "The game did not answer." : "The game does not show that the last one was done.", always: true);
        }

        /// <summary>
        /// Ends the run for a reason of the client's own. Nobody is told without one, or when all of it went out.
        /// </summary>
        public void Stop(string reason) => Stop(reason, always: false);

        private void Stop(string reason, bool always)
        {
            if (!IsInFlight) return;
            End(reason != null && (always || PendingCount > 0 || _leftOut.Count > 0) ? Told(reason) : null);
        }

        /// <summary>How the run ended, what did not go out and why, and what is still on its way.</summary>
        private string Told(string reason)
        {
            foreach (var act in _acts.Skip(_sent).Where(act => act.Sale != null)) LeaveOut(act, "It did not go out.");
            var lines = new List<string> { $"{reason} {_sent} of {_count} went out." };
            lines.AddRange(_leftOut);
            if (OnTheWay() is string there) lines.Add(there);
            string notSent = string.Join(", ", _acts.Skip(_sent).Where(act => act.Sale == null).Select(act => act.Command));
            if (notSent.Length > 0) lines.Add($"Not sent: {notSent}.");
            return string.Join(" ", lines);
        }

        private void SendNext()
        {
            if (_sent == _acts.Count)
            {
                End(_leftOut.Count > 0 ? Told("The sale of the hold is over.") : AllSold());
                return;
            }
            var act = _acts[_sent];
            if (act.Sale != null)
            {
                NextSale();
                return;
            }
            var section = Section(act);
            if (section == null) return;
            string blocked = act.Kind.Blocked(section, act.Words);
            if (blocked != null)
            {
                Stop(blocked, always: true);
                return;
            }
            _before = act.Kind.Reads(section, act.Words);
            _waitsSince = null;
            _sent++;
            if (act.MayGo) TacSimSecondPress.LetGo(act.Command);
            act.Send?.Invoke(act.Command);
            Feeds.Refresh(act.Kind.Feed, act.Kind.Section);
        }

        private static IEnumerable<JsonNode> Items(JsonNode ship) => (IEnumerable<JsonNode>)ship?["stowage"]["items"].AsArray() ?? Array.Empty<JsonNode>();

        private static IEnumerable<JsonNode> Lots(JsonNode ship, HoldSale sale) =>
            Items(ship).Where(item => GoodOf(item) == sale.Good);

        /// <summary>How much of a good lies in the hold, and how much of that is not sold.</summary>
        private static (long All, long Free) Held(JsonNode ship, HoldSale sale)
        {
            long all = Lots(ship, sale).Sum(item => item.Long("qty"));
            return (all, all - Lots(ship, sale).Sum(item => item.Long("handing_over_qty")));
        }

        /// <summary>Why a sale cannot go out now, and whether waiting is enough. The reason is null when it can.</summary>
        private static (string Why, bool Waits) HeldUp(JsonNode ship, Act act)
        {
            var bid = Lots(ship, act.Sale).Select(item => item["bid_here"]).FirstOrDefault(one => one.IsObject && one.Long("listing").ToString() == act.Words[1]);
            if (bid == null) return ("Its bid takes no more of it.", false);
            // A server that does not say lets it through.
            if (bid.Bool("can_sell", true)) return (null, false);
            return (bid.Str("sell_blocked_text", "It cannot be sold now."), bid.Bool("sell_waits"));
        }

        /// <summary>Sends the first sale that can go, and else waits or ends.</summary>
        private void NextSale()
        {
            var ship = Section(_acts[_sent]);
            if (ship == null) return;
            _soldBefore ??= Sales(ship).Select(sale => sale.Long("id")).DefaultIfEmpty(0).Max();
            bool isHeldUp = false;
            for (int at = _sent; at < _acts.Count;)
            {
                var act = _acts[at];
                if (act.Sale == null)
                {
                    at++;
                    continue;
                }
                var (why, waits) = HeldUp(ship, act);
                if (why != null && waits)
                {
                    isHeldUp = true;
                    at++;
                    continue;
                }
                _acts.RemoveAt(at);
                if (why != null)
                {
                    LeaveOut(act, why);
                    continue;
                }
                _acts.Insert(_sent, act);
                _sent++;
                _room = null;
                SendSale(act, ship, 1);
                return;
            }
            if (!isHeldUp)
            {
                _room = null;
                SendNext();
                return;
            }
            if (_room.HasValue) return;
            _waitsSince = null;
            _room = (null, 0f);
            OnStopped?.Invoke($"{SoldLots()} so far. The buyers are still settling the last sales, and the rest goes out by itself in a minute or two.");
        }

        private void WaitForRoom(float now)
        {
            float since = _room.Value.Since ?? now;
            float asked = _room.Value.Since.HasValue ? _room.Value.Asked : now;
            _room = (since, asked);
            NextSale();
            if (!IsInFlight || !_room.HasValue) return;
            if (now - since >= RoomSeconds)
            {
                var act = _acts.Skip(_sent).First(one => one.Sale != null);
                Stop(Section(act) == null ? "The game did not answer." : "The buyers did not settle the last sales in time.", always: true);
            }
            else if (now - asked >= AskEverySeconds)
            {
                _room = (since, now);
                Feeds.Refresh(Hold.Feed, Hold.Section);
            }
        }

        private void SendSale(Act act, JsonNode ship, int tries)
        {
            _saleOut = new SaleOut { Act = act, Before = Held(ship, act.Sale), Tries = tries };
            _waitsSince = null;
            if (act.MayGo) TacSimSecondPress.LetGo(act.Command);
            act.Send?.Invoke(act.Command);
            Feeds.Refresh(Hold.Feed, Hold.Section);
        }

        /// <summary>Goes on when the sale that is out is taken. One that does not show goes out once more, and then the others go on.</summary>
        private void ReadSale(float now)
        {
            var sale = _saleOut;
            sale.Since ??= now;
            float waited = now - sale.Since.Value;
            var ship = Section(sale.Act);
            var held = Held(ship, sale.Act.Sale);
            bool isTaken = ship != null && held.Free < sale.Before.Free && (held.All < sale.Before.All || waited >= HandOverSeconds);
            if (!isTaken && waited < StepTimeoutSeconds) return;
            if (ship == null)
            {
                Stop("The game did not answer.", always: true);
                return;
            }
            _saleOut = null;
            if (!isTaken)
            {
                if (sale.Tries < Tries && HeldUp(ship, sale.Act).Why == null)
                {
                    SendSale(sale.Act, ship, sale.Tries + 1);
                    return;
                }
                LeaveOut(sale.Act, "The game does not show that it was sold.");
            }
            else if (held.Free > 0 && sale.Act.Command.EndsWith("=all", StringComparison.Ordinal))
            {
                // A part sells by its number, and the player agreed to no more of them.
                var act = sale.Act;
                _acts.Insert(_sent, new Act { Command = act.Command, Words = act.Words, Kind = act.Kind, Send = act.Send, MayGo = act.MayGo, Sale = act.Sale, IsRest = true });
                _count++;
            }
            SendNext();
        }

        /// <summary>What was sold out of the hold, by the number of each sale. None from a server that does not say.</summary>
        private static IEnumerable<JsonNode> Sales(JsonNode ship) => (IEnumerable<JsonNode>)ship?["stowage"]["sales"].AsArray() ?? Array.Empty<JsonNode>();

        private static string GoodOf(JsonNode item) => TacSimTradeAndShipState.CanonicalCargoGoodSlug(item.Str("good"));

        /// <summary>How much of a row of the hold is not sold.</summary>
        private static long Unsold(JsonNode item) => item.Long("qty") - item.Long("handing_over_qty");

        /// <summary>The parts of the run that are in the hold and not sold: a part sells by its number.</summary>
        private List<JsonNode> PartsAboard() =>
            Items(Section(_acts.Find(act => act.Sale != null)))
                .Where(item => TacSimTradeAndShipState.IsPartGood(GoodOf(item)) && _lots.Contains(GoodOf(item)) && Unsold(item) > 0).ToList();

        /// <summary>`16 of 17 lots are sold`. A lot that a buyer took only some of is not sold.</summary>
        private string SoldLots()
        {
            int left = _acts.Skip(_sent).Where(act => act.Sale != null).Select(act => act.Sale.Good).Union(_unsold).Union(PartsAboard().Select(GoodOf)).Count();
            return $"{_lots.Count - left} of {_lots.Count} lots are sold";
        }

        /// <summary>The end of a sale of the hold that left nothing out: the lots, what they bring, and what is still aboard. Else null.</summary>
        private string AllSold()
        {
            var act = _acts.Find(one => one.Sale != null);
            if (act == null) return null;
            var ship = Section(act);
            bool isOne = _lots.Count == 1;
            var parts = PartsAboard();
            var lines = new List<string>
            {
                parts.Count > 0
                    ? isOne ? "Only some of the lot is sold." : $"{SoldLots()} whole."
                    : isOne ? "The lot is sold." : $"All {_lots.Count} lots are sold."
            };
            var nets = Sales(ship).Where(sale => sale.Long("id") > (_soldBefore ?? 0)).Select(sale => sale.Long("net_minor")).ToList();
            if (nets.Count > 0) lines.Add($"{(isOne ? "It brings" : "They bring")} you {TacSimEconomyParsers.FormatMinorCreditsCompact(nets.Sum())}.");
            var finds = Items(ship).Where(item => TacSimReference.IsFind(GoodOf(item)) && Unsold(item) > 0)
                .Select(item => item.Str("label")).ToList();
            if (parts.Count > 0) lines.Add($"Still aboard, for a part is sold by itself: {string.Join(", ", parts.Select(item => $"{Unsold(item)} × {item.Str("label")}"))}.");
            if (finds.Count > 0) lines.Add($"Still aboard, for a find is sold by itself: {string.Join(", ", finds)}.");
            if (OnTheWay() is string there) lines.Add(there);
            return string.Join(" ", lines);
        }

        private void LeaveOut(Act act, string why)
        {
            _unsold.Add(act.Sale.Good);
            string line = $"Not sold: {(act.IsRest ? "the rest of " : "")}{act.Sale.Label}. {why}";
            if (!_leftOut.Contains(line)) _leftOut.Add(line);
        }

        /// <summary>What is sold and still in the hold at the end of a sale of the hold, or null.</summary>
        private string OnTheWay()
        {
            var act = _acts.Find(one => one.Sale != null);
            if (act == null) return null;
            var labels = Items(Section(act)).Where(item => item.Long("handing_over_qty") > 0).Select(item => item.Str("label")).ToList();
            return labels.Count == 0 ? null : $"Sold, but still in the hold: {string.Join(", ", labels)}. The game hands it over in a minute or two, and then the ship can leave.";
        }

        private bool IsDone(Act act) =>
            Section(act) is JsonNode section && (act.Kind.Done?.Invoke(section, _before) ?? act.Kind.Reads(section, act.Words) != _before);

        /// <summary>The act's section, or null until there is an answer that is not old.</summary>
        private JsonNode Section(Act act)
        {
            var view = Feeds?.View(act.Kind.Feed, act.Kind.Section, act.Kind.Params);
            return view != null && view.State == PortSectionState.Data && !view.Old ? view.Data : null;
        }

        private void End(string stopped)
        {
            var ends = _onEnd.ToArray();
            _onEnd.Clear();
            _acts.Clear();
            _leftOut.Clear();
            _lots.Clear();
            _unsold.Clear();
            _soldBefore = null;
            _isOn = false;
            _saleOut = null;
            _room = null;
            _count = 0;
            _sent = 0;
            _before = null;
            _waitsSince = null;
            foreach (var hide in _shown) hide();
            _shown.Clear();
            if (stopped != null) OnStopped?.Invoke(stopped);
            foreach (var end in ends) end(stopped);
        }
    }
}
