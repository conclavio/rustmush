using System;
using System.Collections.Generic;
using TacSim.Core;

namespace TacSim.Net
{
    public enum PortSectionState
    {
        Loading,
        /// <summary>The request was sent twice, and nobody answered.</summary>
        NoAnswer,
        /// <summary>The server refused, and <see cref="PortSectionView.Trouble"/> is its line.</summary>
        Refused,
        /// <summary>The server sent `null`: it does not apply to this player, or the game is switched off.</summary>
        NotHere,
        Data
    }

    /// <summary>What a window knows about one section of a port feed.</summary>
    public sealed class PortSectionView
    {
        internal static readonly PortSectionView Loading = new PortSectionView(PortSectionState.Loading);
        internal static readonly PortSectionView NotHere = new PortSectionView(PortSectionState.NotHere);

        public readonly PortSectionState State;
        /// <summary>The section. Null in every state but Data, so that it never reads as an empty list.</summary>
        public readonly JsonNode Data;
        /// <summary>The whole answer, for its header: `now_utc`, `port` and what else the feed adds.</summary>
        public readonly JsonNode Frame;
        /// <summary>It may have changed since.</summary>
        public readonly bool Old;
        /// <summary>
        /// Why the last try failed, or null. A window offers to ask again when there is a line here. It is
        /// plain text, so escape it for a rich text label.
        /// </summary>
        public readonly string Trouble;
        /// <summary>The number of the request that failed with that trouble. Two of them can fail with the same line.</summary>
        internal readonly int FailedAsk;

        internal PortSectionView(PortSectionState state, JsonNode data = null, JsonNode frame = null, bool old = false, string trouble = null, int failedAsk = 0)
        {
            State = state;
            Data = data;
            Frame = frame;
            Old = old;
            Trouble = trouble;
            FailedAsk = failedAsk;
        }

        internal PortSectionView AsOld(int failedAsk, string trouble) => new PortSectionView(State, Data, Frame, true, trouble, failedAsk);

        /// <summary>
        /// The line that a window shows in place of the section, or above it, and null when there is nothing
        /// to say. So a lost or refused answer never looks like an empty list. Plain text.
        /// </summary>
        public string Notice
        {
            get
            {
                switch (State)
                {
                    case PortSectionState.Loading: return "Loading...";
                    case PortSectionState.NotHere: return "There is nothing here for you.";
                    case PortSectionState.Data: return Trouble == null ? null : $"This may be out of date. {Trouble}";
                    default: return Trouble;
                }
            }
        }
    }

    /// <summary>
    /// How a button that acts is drawn. **A button is drawn from its gate** (Q-53-1): `can_cancel` of a row,
    /// with its reason in `cancel_blocked_text`.
    /// </summary>
    public readonly struct PortGateButton
    {
        public const string NotSaid = "The server did not say whether you can.";

        /// <summary>Whether to draw it. The act is not for this player when the server sent `null`.</summary>
        public readonly bool Offered;
        public readonly bool Interactable;
        /// <summary>The server's reason, in the words of the command, or null. Plain text.</summary>
        public readonly string Reason;
        /// <summary>The server did not say. That is neither yes nor no, and it looks like neither.</summary>
        public bool IsUnknown => Offered && !Interactable && Reason == NotSaid;

        internal PortGateButton(bool offered, bool interactable, string reason)
        {
            Offered = offered;
            Interactable = interactable;
            Reason = reason;
        }

        /// <summary>
        /// <paramref name="gate"/> starts with `can_` or `may_`. A gate that is not there is unknown, and that
        /// is neither yes nor no.
        /// </summary>
        public static PortGateButton From(JsonNode row, string gate)
        {
            if (!row.ContainsKey(gate))
                return new PortGateButton(true, false, NotSaid);
            var allowed = row[gate];
            if (allowed.IsNull) return new PortGateButton(false, false, null);
            return allowed.AsBool()
                ? new PortGateButton(true, true, null)
                : new PortGateButton(true, false, row.Str(gate.Substring(4) + "_blocked_text"));
        }

        /// <summary>The same, but off. The server's reason stands before <paramref name="reason"/>.</summary>
        public PortGateButton Off(string reason) => new PortGateButton(Offered, false, Reason ?? reason);
    }

    /// <summary>
    /// One part of a window, and the sections of one feed that it shows. It asks when it opens, and what it no longer
    /// shows is not asked for again.
    /// </summary>
    public sealed class PortFeedPane
    {
        private readonly string _feed;
        private readonly string[] _sections;
        private PortFeedStore _store;
        private JsonNode _params;
        private Action _close;

        public PortFeedPane(string feed, params string[] sections)
        {
            _feed = feed;
            _sections = sections;
        }

        public bool IsShown => _close != null;

        /// <summary>
        /// Opens it, or turns it to other parameters. Without a <paramref name="store"/> it stays closed: a window can be
        /// built before there is a connection.
        /// </summary>
        public void Show(PortFeedStore store, JsonNode queryParams = null)
        {
            Close();
            _store = store;
            _params = queryParams;
            _close = store?.Show(_feed, _sections, queryParams);
        }

        public void Close()
        {
            _close?.Invoke();
            _close = null;
        }

        /// <summary>
        /// Open while its part is on the screen, for a window that many places close. It may run in every frame: it asks when
        /// the part comes onto the screen, and when it turns to other parameters.
        /// </summary>
        public void Follow(bool onScreen, PortFeedStore store, JsonNode queryParams = null)
        {
            if (!onScreen || store == null) Close();
            else if (!IsShown || store != _store || !ReferenceEquals(queryParams, _params)) Show(store, queryParams);
        }

        public PortSectionView View(string section) => _store?.View(_feed, section, _params) ?? PortSectionView.Loading;

        /// <summary>
        /// Whether a section that is held has yet to be read since it was last asked for, whatever trouble it still shows from
        /// before. A request that failed has ended too.
        /// </summary>
        public bool Awaits(string section) => View(section).Old && Asks(section);

        /// <summary>Whether the section goes into the next request, or has one that is open.</summary>
        public bool Asks(string section) => _store != null && _store.IsAsking(_feed, section, _params);

        /// <summary>Asks again: after the player's own act, and for a Refresh button.</summary>
        public void Refresh() => _store?.Refresh(_feed, _sections);
    }

    /// <summary>
    /// The request layer of the port feeds (doc 53 unit CL.20b): it asks for the sections that a window shows
    /// and keeps the answers. The server's rules are in `docs/interface/08-panel-feeds.md`. The twin is
    /// `web/src/lib/stores/portFeeds.svelte.ts`.
    ///
    /// A window says what it shows, reads it with <see cref="View"/>, draws again on
    /// <see cref="OnViewsChanged"/>, and never sends the request itself. The store asks when a window opens,
    /// when `panel.changed` says that a section on the screen has changed, after a new login, and when
    /// <see cref="Refresh"/> is called. No timer asks.
    /// </summary>
    public sealed class PortFeedStore
    {
        public const string PanelChangedFeed = "panel.changed";
        /// <summary>
        /// In place of a section, for a feed that is older than the port feeds and has none: the whole answer. The
        /// feeds are `scenes`, `intel` and `tactics.contacts`.
        /// </summary>
        public const string WholeFrame = "";
        /// <summary>
        /// The player's money in `port.trade`. The header of each of its answers holds it, so no request names it, but it has
        /// a number like a section. `balance_minor` is its data.
        /// </summary>
        public const string Balance = "balance";
        /// <summary>
        /// A feed with a header and no sections: its answer is one voyage (unit CL.34). Nothing counts it, so it is as old as
        /// what it goes by: where the ship is, what is in her, and the money.
        /// </summary>
        public const string PassageFeed = "port.passage";
        private static readonly string[] PassageGoesBy = { "port.fleet/hulls", "port.trade/ship", "port.trade/balance" };
        /// <summary>How long the store collects sections before it asks (provisional).</summary>
        public const int GatherMs = 250;
        /// <summary>How long it waits for an answer.</summary>
        public const int AnswerMs = 5000;
        private const string NoAnswerLine = "No answer from the game.";

        /// <summary>One section with one set of parameters, and who shows it.</summary>
        private sealed class Slot
        {
            public string Feed;
            public string Section;
            public JsonNode Params;
            public string ParamsKey;
            public PortSectionView View = PortSectionView.Loading;
            /// <summary>How many windows show it.</summary>
            public int Shown;
            /// <summary>It goes into the next request.</summary>
            public bool Due;
            /// <summary>When a player who asked too often gets an answer again.</summary>
            public double? AsksAgainAt;
            /// <summary>The newest request for it that is still open.</summary>
            public Ask Ask;
            /// <summary>The section's number in `panel.changed` when the answer was made.</summary>
            public long Revision;
            /// <summary>When the server that made the answer began to count, and null when it did not say.</summary>
            public long? StartedUtc;
            /// <summary>The number of the newest request that brought an answer, and 0 before the first.</summary>
            public int Answered;
            /// <summary>The newest request that brought none, and its line. To be told to wait is no trouble.</summary>
            public (int Id, string Trouble) Unserved;

            /// <summary>Whether the answer to <paramref name="ask"/> is news. It is none after the answer to a newer request.</summary>
            public bool Takes(Ask ask)
            {
                if (Ask == ask) Ask = null;
                return Answered <= ask.Id;
            }
        }

        /// <summary>One request. It keeps its number when it is sent a second time.</summary>
        private sealed class Ask
        {
            public int Id;
            public string Feed;
            public JsonNode Params;
            public List<Slot> Slots;
            /// <summary>The numbers of `panel.changed` when it was sent: the answer is at least as new.</summary>
            public JsonNode Revisions;
            public bool SentTwice;
            public double GivesUpAt;
        }

        private readonly Action<int, string, JsonNode> _send;
        private readonly Func<double> _nowMs;
        private readonly List<Slot> _slots = new List<Slot>();
        private readonly List<Ask> _asks = new List<Ask>();
        private readonly Dictionary<string, (int Id, JsonNode Frame)> _newest = new Dictionary<string, (int Id, JsonNode Frame)>();
        private int _nextAsk = 1;
        private double? _asksAt;
        /// <summary>The last `panel.changed`, and null before the first one of a connection.</summary>
        private long? _startedUtc;
        private JsonNode _revisions = JsonNode.Null;
        private bool _viewsChanged;
        /// <summary>What <see cref="Watch"/> waits for.</summary>
        private readonly List<(string Feed, string Section)> _watched = new List<(string Feed, string Section)>();

        /// <summary>A view has changed. It comes from <see cref="Tick"/>, so once a frame at most.</summary>
        public event Action OnViewsChanged;

        /// <summary>
        /// <paramref name="send"/> puts one request on the wire: its number, the feed and the parameters. The
        /// answer comes back to <see cref="Answer"/> with the same number.
        /// </summary>
        public PortFeedStore(Action<int, string, JsonNode> send, Func<double> nowMs)
        {
            _send = send;
            _nowMs = nowMs;
        }

        /// <summary>
        /// A window shows these sections until it calls what this returns, once.
        /// <paramref name="queryParams"/> are the feed's parameters besides `sections`.
        /// </summary>
        public Action Show(string feed, IReadOnlyList<string> sections, JsonNode queryParams = null)
        {
            var slots = new List<Slot>();
            foreach (string section in sections)
            {
                var slot = Find(feed, section, queryParams);
                if (slot == null)
                {
                    slot = new Slot
                    {
                        Feed = feed,
                        Section = section,
                        Params = queryParams != null ? queryParams.Clone() : JsonNode.NewObject(),
                        ParamsKey = KeyOf(queryParams)
                    };
                    _slots.Add(slot);
                }
                slot.Shown++;
                Want(slot);
                slots.Add(slot);
            }
            return () =>
            {
                foreach (var slot in slots) slot.Shown--;
            };
        }

        /// <summary>
        /// A section that the client itself goes by, whatever is on the screen. It is asked for from the first hint that names
        /// it, so nobody asks for one that never changed.
        /// </summary>
        public void Watch(string feed, string section) => _watched.Add((feed, section));

        public PortSectionView View(string feed, string section, JsonNode queryParams = null) =>
            Find(feed, section, queryParams)?.View ?? PortSectionView.Loading;

        /// <summary>Whether a section goes into the next request, or has one that is open.</summary>
        internal bool IsAsking(string feed, string section, JsonNode queryParams)
        {
            var slot = Find(feed, section, queryParams);
            return slot != null && (slot.Due || slot.Ask != null);
        }

        /// <summary>
        /// Whether a watched section is known on this connection: the first hint has come, and nothing that it names is still
        /// asked for. One that no window shows is not asked for. A lost answer ends the wait too.
        /// </summary>
        public bool IsSettled(string feed, string section)
        {
            var slot = Find(feed, section, null);
            return _startedUtc != null && (slot == null || (slot.Ask == null && (!slot.Due || slot.Shown == 0)));
        }

        /// <summary>
        /// The answer to the newest request for this feed, whichever sections it named, or null. Read the header of the feed
        /// from it: every answer has the whole of it.
        /// </summary>
        public JsonNode NewestAnswer(string feed) => _newest.TryGetValue(feed, out var held) ? held.Frame : null;

        /// <summary>
        /// Ask again, whatever the parameters: after the player's own act, once when a time on the screen has
        /// passed, and for a Refresh button.
        /// </summary>
        public void Refresh(string feed, params string[] sections)
        {
            foreach (var slot in _slots)
            {
                if (slot.Feed == feed && Array.IndexOf(sections, slot.Section) >= 0) Outdated(slot);
            }
        }

        /// <summary>A frame of a feed without sections that the server sent by itself, as it does with `scenes`.</summary>
        public void Pushed(string feed, JsonNode frame)
        {
            var slot = Find(feed, WholeFrame, null);
            if (slot != null) SetView(slot, ViewOf(frame, false, slot));
        }

        /// <summary>The answer to request <paramref name="id"/>: a frame, or the server's line of refusal.</summary>
        public void Answer(int id, string type, JsonNode d)
        {
            var ask = _asks.Find(a => a.Id == id);
            if (ask == null) return;
            if (type == "sys")
            {
                Fail(ask, PortSectionState.Refused, MushProtocol.FlattenRichText(d));
                return;
            }
            var frame = type == "panel" ? d["data"] : JsonNode.Null;
            var schema = frame["schema"];
            bool passage = ask.Feed == PassageFeed;
            bool whole = ask.Slots[0].Section == WholeFrame && !passage;
            if ((whole ? d : schema).Str(whole ? "feed" : "id") != ask.Feed) return;
            // Of the feeds without sections only `tactics.contacts` has a version.
            if (!(whole && schema.IsNull) && schema.StrictInt("version", -1) != VersionOf(ask.Feed))
            {
                Fail(ask, PortSectionState.Refused, "This client is older than the game. Update it to read this.");
                return;
            }
            bool off = !frame.Bool("enabled", true);
            if (!off && !whole && KeyOf(frame["params"]) != KeyOf(ask.Params)) return;
            _asks.Remove(ask);
            if (!off && (!_newest.TryGetValue(ask.Feed, out var held) || held.Id < ask.Id)) _newest[ask.Feed] = (ask.Id, frame);
            var revisions = frame["revisions"].IsObject && !passage ? frame["revisions"] : ask.Revisions;
            double? wait = !off && passage ? WaitOf(frame) : null;
            foreach (var slot in ask.Slots)
            {
                if (!slot.Takes(ask)) continue;
                slot.StartedUtc = frame["started_utc"].IsNumber ? frame.Long("started_utc") : (long?)null;
                bool isNewest = slot.Unserved.Id < ask.Id;
                // The number of a newer request that brought nothing stays.
                if (isNewest) slot.Revision = NumberOf(GoesBy(slot) != null ? ask.Revisions : revisions, slot);
                if (wait == null) slot.Answered = ask.Id;
                else if (ToldToWait(slot, ask, wait.Value)) continue;
                var view = ViewOf(frame, off, slot, ask.Id);
                if (isNewest) SetView(slot, view);
                // Such an answer is old, and only data can be marked so.
                else if (view.State == PortSectionState.Data) SetView(slot, view.AsOld(slot.Unserved.Id, slot.Unserved.Trouble));
            }
        }

        /// <summary>
        /// Who asks for passages too often gets none until `ask_again_utc`. Then it is asked for once more, and what is held stays
        /// on the screen, marked old. True when something is held. An answer to an older request can still come and be shown, and
        /// one that says to wait changes nothing after a newer request.
        /// </summary>
        private bool ToldToWait(Slot slot, Ask ask, double waitMs)
        {
            bool isNewest = slot.Unserved.Id < ask.Id;
            if (isNewest)
            {
                slot.Unserved = (ask.Id, null);
                slot.AsksAgainAt = _nowMs() + waitMs;
            }
            if (slot.View.State != PortSectionState.Data || slot.View.Frame["passage"].IsNull) return false;
            if (isNewest) SetView(slot, slot.View.AsOld(ask.Id, null));
            return true;
        }

        /// <summary>How long the server says to wait before the next request, or null.</summary>
        private static double? WaitOf(JsonNode frame) =>
            frame["ask_again_utc"].IsNumber && frame["now_utc"].IsNumber
                ? Math.Max(1L, frame.Long("ask_again_utc") - frame.Long("now_utc")) * 1000.0
                : (double?)null;

        /// <summary>A `panel.changed` frame: ask again for what is on the screen, and mark the rest old.</summary>
        public void Changed(JsonNode frame)
        {
            var schema = frame["schema"];
            var revisions = frame["revisions"];
            if (schema.Str("id") != PanelChangedFeed || schema.StrictInt("version", -1) != VersionOf(PanelChangedFeed)) return;
            if (!frame["started_utc"].IsNumber || !revisions.IsObject) return;
            long started = frame.Long("started_utc");
            if (_startedUtc != null && _startedUtc != started) Clear();
            _startedUtc = started;
            _revisions = revisions;
            foreach (var slot in _slots)
            {
                long held = slot.Ask != null ? NumberOf(slot.Ask.Revisions, slot) : slot.Revision;
                // An answer from before the first hint can be of an earlier count.
                bool isOfAnother = slot.StartedUtc != null && slot.StartedUtc != started;
                if (!isOfAnother && NumberOf(revisions, slot) == held) continue;
                slot.StartedUtc = null;
                Outdated(slot);
            }
            foreach (var (feed, section) in _watched.FindAll(w => revisions.ContainsKey($"{w.Feed}/{w.Section}")))
            {
                _watched.Remove((feed, section));
                Show(feed, new[] { section });
            }
        }

        /// <summary>A new login. The requests of the last one are never answered, and what is held may be old.</summary>
        public void Connected()
        {
            _asks.Clear();
            _startedUtc = null;
            _revisions = JsonNode.Null;
            foreach (var slot in _slots)
            {
                slot.Ask = null;
                slot.StartedUtc = null;
                Outdated(slot);
            }
        }

        /// <summary>Another character, or a server that counts anew: nothing that is held is good.</summary>
        public void Clear()
        {
            foreach (var slot in _slots) SetView(slot, PortSectionView.Loading);
            _newest.Clear();
            Connected();
        }

        /// <summary>
        /// Once a frame, after the client has read what the server sent: ask for what is due, give up on what
        /// nobody answered, and tell the windows.
        /// </summary>
        public void Tick()
        {
            double now = _nowMs();
            foreach (var slot in _slots)
            {
                if (!(slot.AsksAgainAt <= now)) continue;
                slot.AsksAgainAt = null;
                Want(slot);
            }
            if (_asksAt <= now) AskForAllDue();
            for (int i = _asks.Count - 1; i >= 0; i--)
            {
                var ask = _asks[i];
                if (ask.GivesUpAt > now) continue;
                bool wanted = ask.Slots.Exists(slot => slot.Ask == ask && slot.Shown > 0);
                if (wanted && !ask.SentTwice)
                {
                    ask.SentTwice = true;
                    Transmit(ask);
                }
                else
                {
                    Fail(ask, PortSectionState.NoAnswer, NoAnswerLine);
                }
            }
            if (!_viewsChanged) return;
            _viewsChanged = false;
            OnViewsChanged?.Invoke();
        }

        /// <summary>The version of each feed that this client reads.</summary>
        private static int VersionOf(string feed) => feed == "port.trade" ? 2 : 1;

        private Slot Find(string feed, string section, JsonNode queryParams)
        {
            string key = KeyOf(queryParams);
            return _slots.Find(slot => slot.Feed == feed && slot.Section == section && slot.ParamsKey == key);
        }

        private void SetView(Slot slot, PortSectionView view)
        {
            slot.View = view;
            _viewsChanged = true;
        }

        private void Outdated(Slot slot)
        {
            if (slot.View.State == PortSectionState.Data && !slot.View.Old)
                SetView(slot, slot.View.AsOld(slot.View.FailedAsk, slot.View.Trouble));
            Want(slot);
        }

        /// <summary>
        /// Put it into the next request, if a window shows it then. What is held stays on the screen until the
        /// answer comes.
        /// </summary>
        private void Want(Slot slot)
        {
            slot.Due = true;
            if (slot.View.State != PortSectionState.Data && slot.View.State != PortSectionState.NotHere)
                SetView(slot, PortSectionView.Loading);
            _asksAt ??= _nowMs() + GatherMs;
        }

        /// <summary>
        /// One request for each feed. Sections with other parameters go in one of their own, because a
        /// parameter can change what another window reads.
        /// </summary>
        private void AskForAllDue()
        {
            _asksAt = null;
            var requests = new List<List<Slot>>();
            foreach (var slot in _slots)
            {
                // One that no window shows stays due, so that the answer to an earlier request does not pass for this one.
                if (!slot.Due || slot.Shown == 0) continue;
                slot.Due = false;
                var request = requests.Find(r => r[0].Feed == slot.Feed && r[0].ParamsKey == slot.ParamsKey);
                if (request == null) requests.Add(request = new List<Slot>());
                request.Add(slot);
            }
            foreach (var slots in requests)
            {
                var queryParams = slots[0].Params.Clone();
                if (slots[0].Section != WholeFrame)
                {
                    var sections = JsonNode.NewArray();
                    foreach (var slot in slots)
                    {
                        if (slot.Section != Balance) sections.Add(JsonNode.FromString(slot.Section));
                    }
                    queryParams["sections"] = sections;
                }
                var ask = new Ask
                {
                    Id = _nextAsk++,
                    Feed = slots[0].Feed,
                    Params = queryParams,
                    Slots = slots,
                    Revisions = _revisions
                };
                foreach (var slot in slots) slot.Ask = ask;
                _asks.Add(ask);
                Transmit(ask);
            }
        }

        private void Transmit(Ask ask)
        {
            _send(ask.Id, ask.Feed, ask.Params);
            ask.GivesUpAt = _nowMs() + AnswerMs;
        }

        /// <summary>There is no answer. A section with a newer request waits for that one, also when it is only due.</summary>
        private void Fail(Ask ask, PortSectionState state, string trouble)
        {
            _asks.Remove(ask);
            foreach (var slot in ask.Slots)
            {
                if (slot.Ask != ask) continue;
                slot.Ask = null;
                if (slot.Due) continue;
                slot.Unserved = (ask.Id, trouble);
                // A refusal is the answer until the section changes. A lost answer is none.
                if (state == PortSectionState.Refused) slot.Revision = NumberOf(ask.Revisions, slot);
                SetView(slot, slot.View.State == PortSectionState.Data
                    ? slot.View.AsOld(ask.Id, trouble)
                    : new PortSectionView(state, trouble: trouble, failedAsk: ask.Id));
            }
        }

        private static PortSectionView ViewOf(JsonNode frame, bool off, Slot slot, int askId = 0)
        {
            bool whole = slot.Section == WholeFrame;
            string key = slot.Section == Balance ? "balance_minor" : slot.Section;
            // An answer without a section that was asked for does not say that it is empty.
            if (!off && !whole && !frame.ContainsKey(key))
                return new PortSectionView(PortSectionState.NoAnswer, trouble: NoAnswerLine, failedAsk: askId);
            var data = whole ? frame : frame[key];
            if (off || data.IsNull) return PortSectionView.NotHere;
            // With a newer request out, this answer may already be old.
            return new PortSectionView(PortSectionState.Data, data, frame, old: slot.Due || slot.Ask != null);
        }

        /// <summary>
        /// The section's number. One that is not there has not changed, and its number is 0. The header of an
        /// answer may leave out the feed's name.
        /// </summary>
        private static long NumberOf(JsonNode revisions, Slot slot)
        {
            if (slot.Feed == PassageFeed)
            {
                long sum = 0;
                foreach (string goesBy in PassageGoesBy) sum += revisions[goesBy].AsStrictLong();
                return sum;
            }
            var told = revisions[GoesBy(slot) ?? $"{slot.Feed}/{slot.Section}"];
            return (told.IsNull ? revisions[slot.Section] : told).AsStrictLong();
        }

        /// <summary>
        /// The number that a section goes by when nothing counts it, or null. Which work of the operation the player may take
        /// depends on where their ship is docked. An answer's header has only the numbers of its own feed, so that one is
        /// not there. Whether they may ask for a site depends on their standing.
        /// </summary>
        private static string GoesBy(Slot slot)
        {
            switch ($"{slot.Feed}/{slot.Section}")
            {
                case "port.network/isidis_operation": return "port.trade/ship";
                case "build/places": return "build/standing";
                default: return null;
            }
        }

        private static string KeyOf(JsonNode queryParams) =>
            (queryParams != null && queryParams.IsObject ? queryParams : JsonNode.NewObject()).ToPrettyJson(0);
    }
}
