using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// <b>Several acts, sent one by one</b> (doc 53 unit CL.41): the server takes one act of a player at a time. An act
    /// goes out, its section is asked for, and the next goes when the answer shows that it is done. One that does not show
    /// in time, or whose gate is closed, stops the run, and nothing more of it is sent. No line of the server is read. The
    /// twin is `batchRun.svelte.ts` of the web.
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
        }

        private readonly List<Act> _acts = new List<Act>();
        private readonly List<Action> _shown = new List<Action>();
        private readonly List<Action<string>> _onEnd = new List<Action<string>>();
        private int _sent;
        /// <summary>What the section of the act that is out said before it. Null while the next act waits for its section.</summary>
        private string _before;
        /// <summary>When the wait began. Null until the next <see cref="Tick"/>.</summary>
        private float? _waitsSince;

        /// <summary>Where the sections are read.</summary>
        public PortFeedStore Feeds { get; set; }
        /// <summary>Hears why a run stopped, how many went out and what was not sent.</summary>
        public Action<string> OnStopped { get; set; }
        /// <summary>How long an act may take to show in its section. An act that ends in a later tick shows with a hint.</summary>
        public float StepTimeoutSeconds { get; set; } = 8f;
        public int PendingCount => _acts.Count - _sent;
        internal IEnumerable<string> CommandsForTests => _acts.Select(act => act.Command);
        /// <summary>Whether a run is on.</summary>
        public bool IsInFlight => _acts.Count > 0;

        /// <summary>
        /// Adds acts behind those that wait. <paramref name="onEnd"/> hears null when every act is done, and otherwise what
        /// <see cref="OnStopped"/> hears.
        /// </summary>
        public void Enqueue(IReadOnlyList<string> commands, Action<string> send, Action<string> onEnd = null)
        {
            bool begins = !IsInFlight;
            foreach (string command in commands)
            {
                if (string.IsNullOrWhiteSpace(command)) continue;
                var words = command.Trim().Split((char[])null, StringSplitOptions.RemoveEmptyEntries).Select(word => word.Split('=')[0]).ToArray();
                if (!Kinds.TryGetValue(words[0], out var kind)) throw new ArgumentException($"no section shows that {words[0]} is done");
                if (Feeds != null && !_acts.Exists(act => act.Kind == kind)) _shown.Add(Feeds.Show(kind.Feed, new[] { kind.Section }, kind.Params));
                _acts.Add(new Act { Command = command.Trim(), Words = words, Kind = kind, Send = send, MayGo = TacSimSecondPress.MayGo(command) });
            }
            if (!IsInFlight) return;
            if (onEnd != null) _onEnd.Add(onEnd);
            if (begins) SendNext();
        }

        /// <summary>Looks at what the feeds have brought. The clock counts in real seconds.</summary>
        public void Tick(float now)
        {
            if (!IsInFlight) return;
            if (_before == null) SendNext();
            else if (IsDone(_acts[_sent - 1]))
            {
                _before = null;
                _waitsSince = null;
                SendNext();
            }
            if (!IsInFlight) return;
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
            string stopped = null;
            if (reason != null && (always || PendingCount > 0))
            {
                stopped = $"{reason} {_sent} of {_acts.Count} went out.";
                if (PendingCount > 0) stopped += $" Not sent: {string.Join(", ", _acts.Skip(_sent).Select(act => act.Command))}.";
            }
            End(stopped);
        }

        private void SendNext()
        {
            if (_sent == _acts.Count)
            {
                End(null);
                return;
            }
            var act = _acts[_sent];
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
