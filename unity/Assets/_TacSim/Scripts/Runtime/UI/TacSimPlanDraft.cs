using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.World;

namespace TacSim.UI
{
    /// <summary>One order of a plan that is about to be filed. The price limit is the player's to change, so it stands beside the order.</summary>
    public sealed class TacSimDraftOrder
    {
        /// <summary>The order without its price limit, as `+ship/order` takes it.</summary>
        public string Text = string.Empty;
        /// <summary>`max` of a buy and `min` of a sale, and nothing for an order that has no price.</summary>
        public string LimitWord = string.Empty;
        /// <summary>The limit in credits for each unit, as it was typed. Nothing is no limit.</summary>
        public string Limit = string.Empty;

        /// <param name="command">Such as `+ship/order buy metals 20 max=210 short=hold`.</param>
        public static TacSimDraftOrder Of(string command)
        {
            var words = command.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries).Skip(1).ToList();
            string limitWord = words[0] == "buy" ? "max" : words[0] == "sell" ? "min" : string.Empty;
            string limit = limitWord.Length == 0 ? null : words.Find(word => word.StartsWith(limitWord + "=", StringComparison.Ordinal));
            if (limit != null) words.Remove(limit);
            return new TacSimDraftOrder { Text = string.Join(" ", words), LimitWord = limitWord, Limit = limit?.Substring(4) ?? string.Empty };
        }

        /// <summary>Whether a limit can be sent: none, or whole credits.</summary>
        public static bool IsGoodLimit(string limit) =>
            limit.Length == 0 || (limit.Length <= 9 && limit[0] != '0' && limit.All(sign => sign >= '0' && sign <= '9'));

        public string Typed => LimitWord.Length > 0 && Limit.Length > 0 ? $"{Text} {LimitWord}={Limit}" : Text;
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
        public string From;

        public static TacSimPlanAnswer Read(JsonNode frame)
        {
            var schema = frame["schema"];
            if (schema.Str("id") != TacSimPlanDraft.Feed || schema.StrictInt("version", -1) != 1) return null;
            var orders = frame["orders"].AsArray() ?? new List<JsonNode>();
            long? refused = frame["refused_count"].IsNumber ? frame.Long("refused_count") : (long?)null;
            string whole = frame.Str("refused_text") ?? string.Empty;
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
                Leaves = departs >= 0 ? LeavesFor(orders[departs]["what"], departs == 0) : null,
                Rev = frame["rev"].IsNumber ? frame.Long("rev") : (long?)null,
                From = frame["from"].Str("venue")
            };
            it.Summary = whole.Length > 0 ? whole
                : it.Good ? it.DoesWords(frame)
                : $"{refused?.ToString() ?? "Some"} of {orders.Count} orders are refused, so none is filed.";
            foreach (var row in orders)
            {
                string why = row.Str("refused_text") ?? string.Empty;
                string words = row.Str("summary") ?? string.Empty;
                if (words.Length == 0) words = row.Str("typed_text") ?? TacSimFeedWords.Unknown;
                it.Rows.Add(($"{row.Str("number")}. {words}", why.Length > 0 ? why : row["forecast"].IsNull ? string.Empty : TacSimSailingPlan.ForecastWords(row), why.Length > 0));
            }
            return it;
        }

        private static TacSimDeparting LeavesFor(JsonNode what, bool first)
        {
            string to = what["to"].Str("venue");
            if (string.IsNullOrEmpty(to)) return null;
            return new TacSimDeparting
            {
                To = to,
                Via = what["via"].IsNull ? null : what.Str("via"),
                Throttle = what["throttle_permille"].IsNumber ? (int)what.Long("throttle_permille") : 1000,
                HasHour = what.Str("when") != "now",
                Filed = true,
                Name = what["to"].Str("port_name") ?? TacSimFeedWords.Unknown,
                First = first
            };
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
    /// A sailing plan that is filed whole (doc 53 units CL.7 and CL.34, ruling Q-53-8). A button puts a run of orders here, the
    /// player sees and changes its price limits, and the game takes all of them or none.
    ///
    /// The server says what a plan would spend (`+ship/order check`), and its answer comes as the pushed frame `port.plan`. The
    /// second press is this client's own (Q-53-7): a plan that neither buys nor departs is filed as soon as the check is good.
    /// The twins are the web's `planDraft.svelte.ts`, and `fixtures/plan_draft.json` has the words of both. The terminal files no runs.
    /// </summary>
    public sealed class TacSimPlanDraft
    {
        public const string Feed = "port.plan";
        /// <summary>No answer to the last orders that were sent to be filed was seen, and the sailing plan is another one now.</summary>
        public const string MayBeFiled = "The sailing plan has changed since orders were last sent to be filed, so those may be filed already. Look at the plan before you file these.";
        /// <summary>How long it waits for the frame.</summary>
        public const float AnswerSecs = 5f;

        public enum Stage { Draft, Checking, Checked, Filing, Filed, NoAnswer }

        private readonly Action<string> _send;
        private readonly Func<float> _now;
        private readonly Action _changed;
        private List<string> _sent = new List<string>();
        private float _givesUpAt;
        /// <summary>Orders were filed for <see cref="_lostRev"/>, and no answer to them was seen yet. It outlives the run itself, since the same button makes the same run again. It holds until the server says what became of them.</summary>
        private bool _lost;
        private long? _lostRev;

        public string Label { get; private set; } = string.Empty;
        public List<TacSimDraftOrder> Orders { get; private set; } = new List<TacSimDraftOrder>();
        public TacSimPlanAnswer Answer { get; private set; }
        public Stage State { get; private set; }

        /// <param name="changed">Draws it anew.</param>
        public TacSimPlanDraft(Action<string> send, Func<float> now, Action changed)
        {
            _send = send;
            _now = now;
            _changed = changed;
        }

        public bool IsOpen => Orders.Count > 0;
        public bool IsBusy => State == Stage.Checking || State == Stage.Filing;
        /// <summary>Whether the next press files it.</summary>
        public bool CanFile => State == Stage.Checked && Answer != null && Answer.Good;
        public bool HasBadLimit => Orders.Exists(order => !TacSimDraftOrder.IsGoodLimit(order.Limit));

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
                    case Stage.Draft: return HasBadLimit ? "A price limit is a whole number of credits, or nothing." : "Nothing is filed yet.";
                    default: return (_lost ? MayBeFiled + " " : string.Empty) + (Answer?.Summary ?? string.Empty);
                }
            }
        }

        /// <summary>Puts a run of `+ship/order` commands here and asks what it would do.</summary>
        public void Start(string label, IReadOnlyList<string> commands)
        {
            if (commands.Count == 0) return;
            Label = label;
            Orders = commands.Select(TacSimDraftOrder.Of).ToList();
            State = Stage.Draft;
            Check();
        }

        public void SetLimit(int index, string limit)
        {
            limit = (limit ?? string.Empty).Trim();
            if (index >= Orders.Count || IsBusy || State == Stage.Filed || Orders[index].Limit == limit) return;
            Orders[index].Limit = limit;
            Answer = null;
            State = Stage.Draft;
            _changed();
        }

        public void Check()
        {
            if (!IsOpen || IsBusy || HasBadLimit) return;
            Answer = null;
            Transmit(Stage.Checking, "check");
        }

        public void File()
        {
            if (!CanFile) return;
            (_lost, _lostRev) = (true, Answer.Rev);
            Transmit(Stage.Filing, $"file{(Answer.Rev.HasValue ? $" rev={Answer.Rev}" : string.Empty)}{(string.IsNullOrEmpty(Answer.From) ? string.Empty : $" from={Answer.From}")}");
        }

        /// <summary>Another character can come: nothing that was filed counts for them.</summary>
        public void Forget()
        {
            _lost = false;
            Close();
        }

        public void Close()
        {
            Orders = new List<TacSimDraftOrder>();
            Answer = null;
            Label = string.Empty;
            State = Stage.Draft;
            _changed();
        }

        /// <summary>Once a frame.</summary>
        public void Tick()
        {
            if (!IsBusy || _now() < _givesUpAt) return;
            State = Stage.NoAnswer;
            _changed();
        }

        /// <summary>A `port.plan` frame. One that answers another command than the last of this draft is not taken.</summary>
        public void Observe(JsonNode frame)
        {
            var answer = TacSimPlanAnswer.Read(frame);
            string act = frame.Str("act");
            // The answer to a plan that was filed counts even when it comes late.
            bool late = State == Stage.NoAnswer && _lost;
            if (answer == null || !(IsBusy || late) || act != (State == Stage.Checking ? "check" : "file")) return;
            var typed = frame["orders"].AsArray()?.ConvertAll(row => row.Str("typed_text")) ?? new List<string>();
            if (typed.Count > 0 && !typed.SequenceEqual(_sent)) return;
            Answer = answer;
            State = answer.Filed ? Stage.Filed : Stage.Checked;
            if (act == "file" || _lostRev == answer.Rev) _lost = false;
            // A plan that neither spends nor departs needs no second press, unless it may be filed already.
            if (act == "check" && answer.Good && !answer.Asks && !_lost) File();
            _changed();
        }

        private void Transmit(Stage state, string act)
        {
            State = state;
            _sent = Orders.ConvertAll(order => order.Typed);
            _givesUpAt = _now() + AnswerSecs;
            _send($"+ship/order {act} {string.Join("; ", _sent)}");
            _changed();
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
            if (!IsOpen) return cards;
            // What is bought first changes what the voyage takes.
            if (figures.Length > 0) figures = $"\n{(Leaves.First ? string.Empty : "At her load now: ")}{figures}";
            var head = new TacSimActCard($"<color=#FFDF9E><b>TO FILE: {Esc(Label)}</b></color>\n{Esc(Words + figures)}");
            if (CanFile) head.Acts.Add(new TacSimAct { Label = Answer.Departs ? "Confirm Departure" : $"File All {Orders.Count}", Local = File });
            else if (State != Stage.Filed && !IsBusy) head.Acts.Add(new TacSimAct { Label = "Check", Local = Check });
            head.Acts.Add(new TacSimAct { Label = State == Stage.Filed ? "Close" : "Drop", Local = Close });
            cards.Add(head);
            for (int i = 0; i < Orders.Count; i++)
            {
                int at = i;
                var order = Orders[i];
                bool answered = Answer != null && i < Answer.Rows.Count;
                string color = answered && Answer.Rows[i].Refused ? "#FF9A8A" : "#D8E8F4";
                string note = answered && Answer.Rows[i].Note.Length > 0 ? $"\n<color=#9FB4C6>{Esc(Answer.Rows[i].Note)}</color>" : string.Empty;
                var card = new TacSimActCard($"<color={color}>{Esc(answered ? Answer.Rows[i].Head : $"{i + 1}. {order.Text}")}</color>{note}");
                if (order.LimitWord.Length > 0 && !IsBusy && State != Stage.Filed)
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
