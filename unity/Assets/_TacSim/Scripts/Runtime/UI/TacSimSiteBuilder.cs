using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// What the World window shows of the site builder (doc 53 unit CL.61), from the feed `build`. The server decides what a
    /// player may do. **The brief, the questions, the findings and the names in a plan are the words of a player or of a model:
    /// they are shown, and nothing is read from them.** The twins are `web/src/lib/tacsim/siteBuilder.ts` and the terminal's
    /// `world_desk/site_builder.rs`.
    /// </summary>
    internal static class TacSimSiteBuilder
    {
        public const string Feed = "build";
        /// <summary>Whose the words are that the plan brings.</summary>
        private const string WhoseWords =
            "The names in the plan, the findings and the questions are the words of the building agent, which is a model, or of a player.";

        private static string Esc(string text) => MushProtocol.EscapeUnityRichText(text);

        /// <summary>A field in plain text. A card escapes it.</summary>
        private static string Plain(JsonNode row, string key, string whenNull = "") =>
            !row.ContainsKey(key) ? TacSimFeedWords.Unknown : row[key].IsNull ? whenNull : row[key].AsString(TacSimFeedWords.Unknown);

        private static bool IsNull(JsonNode row, string key) => row.ContainsKey(key) && row[key].IsNull;

        /// <summary>One proposal whole. The list has only the start of its brief.</summary>
        public static JsonNode OneProposal(long id)
        {
            var one = JsonNode.NewObject();
            one["proposal_id"] = JsonNode.FromLong(id);
            return one;
        }

        private static string Status(JsonNode row)
        {
            switch (row.Str("status"))
            {
                case "planning": return "<color=#88CCEE>[BEING PLANNED]</color>";
                case "needs_answers": return "<color=#FFE28A>[NEEDS ANSWERS]</color>";
                case "needs_work": return "<color=#FFE28A>[NEEDS WORK]</color>";
                case "ready": return "<color=#66EEAA>[READY TO BUILD]</color>";
                case "capped": return "<color=#FF7782>[AT ITS COST CAP]</color>";
                case "failed": return "<color=#FF7782>[FAILED]</color>";
                case "applied": return "<color=#66EEAA>[BUILT]</color>";
                case "withdrawn": return "<color=#88A0B8>[WITHDRAWN]</color>";
                default: return "<color=#88A0B8>[UNKNOWN]</color>";
            }
        }

        /// <summary>`site.park` as the player types it.</summary>
        private static string KindWord(JsonNode row)
        {
            string kind = Plain(row, "kind");
            return kind.StartsWith("site.", StringComparison.Ordinal) ? kind.Substring("site.".Length) : kind;
        }

        /// <summary>What was asked for, in the words of whoever asked.</summary>
        private static string AskedFor(JsonNode row)
        {
            var pack = row["from_pack"];
            if (!pack.IsNull) return $"Asked for: {Plain(pack, "id")}@{Plain(pack, "version")}, made anew";
            string kind = IsNull(row, "kind") ? string.Empty : $"{KindWord(row)} — ";
            return $"Asked for: {kind}{Plain(row, "brief")}{(row.Bool("brief_truncated") ? "…" : string.Empty)}";
        }

        // ---- The list, the standing and the places ------------------------------------------------------

        /// <summary>
        /// The neighborhoods that take sites, the proposals and the standing. <paramref name="choose"/> takes a place for the
        /// next request, <paramref name="open"/> a proposal and <paramref name="readTicket"/> the ticket with the words of a
        /// reviewer.
        /// </summary>
        public static List<TacSimActCard> ListCards(
            PortSectionView proposals, PortSectionView standing, PortSectionView places, JsonNode chosen, long opened,
            Action<string> choose, Action<long> open, Action<long> readTicket)
        {
            var cards = new List<TacSimActCard>();
            void Line(string words)
            {
                if (words != null) cards.Add(new TacSimActCard($"<i>{Esc(words)}</i>"));
            }

            var rows = TacSimFeedWords.Rows(places.Data);
            foreach (var row in rows)
            {
                string id = row.Str("id");
                string here = row.Bool("is_here") ? " (you are here)" : string.Empty;
                bool isChosen = ReferenceEquals(row, chosen);
                var card = new TacSimActCard(
                    $"<b>{Esc(Plain(row, "name"))}</b>{here}: {Esc(Plain(row, "used"))} of {Esc(Plain(row, "allowed"))} sites taken." +
                    (rows.Count > 1 && isChosen ? "\nYour request goes to this one." : string.Empty));
                if (!isChosen) card.Acts.Add(new TacSimAct { Label = "ASK HERE", Local = () => choose(id) });
                else card.Elsewhere.Add(TacSimAct.From("PROPOSE", PortGateButton.From(row, "can_place"), id));
                cards.Add(card);
            }
            Line(TacSimFeedWords.ListLine(places, "No neighborhood takes sites now."));

            foreach (var row in TacSimFeedWords.Rows(proposals.Data))
            {
                long id = row.Long("id");
                bool isOpen = row["id"].IsNumber && id == opened;
                cards.Add(new TacSimActCard(
                    $"{(isOpen ? "▶ " : string.Empty)}<b>Proposal #{Esc(Plain(row, "id"))}</b> {Status(row)}\n{Esc(AskedFor(row))}",
                    row["id"].IsNumber ? new TacSimAct { Label = "READ IT", Local = () => open(id) } : TacSimAct.Free("READ IT", null)));
            }
            Line(TacSimFeedWords.ListLine(proposals, "You have no proposal. Describe a site below, and the building agent plans it."));

            Line(standing.Notice);
            if (standing.Data == null) return cards;
            string none = standing.Data["cap"].IsNumber && standing.Data.Long("cap") == 0 ? " You can ask for nothing until staff set your cap anew." : string.Empty;
            cards.Add(new TacSimActCard(Esc(
                $"Requests: {Plain(standing.Data, "used")} of {Plain(standing.Data, "cap")} in use. Strikes: {Plain(standing.Data, "strikes")}.{none}")));
            var requests = standing.Data["requests"];
            foreach (var row in TacSimFeedWords.Rows(requests)) cards.Add(RequestCard(row, readTicket));
            Line(!requests["rows"].IsArray ? TacSimFeedWords.UnknownList
                : TacSimFeedWords.CutLine(requests) ?? (requests["rows"].Count == 0 ? "You have asked for nothing yet." : null));
            return cards;
        }

        private static TacSimActCard RequestCard(JsonNode row, Action<long> readTicket)
        {
            string inTicket = IsNull(row, "ticket_id") ? string.Empty : $" (ticket #{Plain(row, "ticket_id")})";
            string because = IsNull(row, "reason") ? string.Empty : $": {Plain(row, "reason")}";
            string state;
            switch (row.Str("state"))
            {
                case "generating": state = "being planned"; break;
                case "proposed": state = $"planned, in proposal #{Plain(row, "proposal_id")}"; break;
                case "activated": state = $"built, and waits for its review{inTicket}"; break;
                case "needs_changes": state = $"built, and the reviewer wants something changed{inTicket}"; break;
                case "approved": state = "built and approved"; break;
                case "withdrawn": state = $"withdrawn{because}"; break;
                case "struck": state = $"struck by staff{because}"; break;
                default: state = TacSimFeedWords.Unknown; break;
            }
            var card = new TacSimActCard(Esc($"{KindWord(row)} in {Plain(row, "place", "a place that is gone")}: {state}"));
            if (!row["ticket_id"].IsNumber) return card;
            long ticket = row.Long("ticket_id");
            card.Acts.Add(new TacSimAct { Label = $"READ TICKET #{ticket}", Local = () => readTicket(ticket) });
            return card;
        }

        /// <summary>The place that the next request goes to: the chosen one, or the first.</summary>
        public static JsonNode ChosenPlace(PortSectionView places, string chosen)
        {
            var rows = TacSimFeedWords.Rows(places.Data);
            return rows.Find(row => row.Str("id") == chosen) ?? rows.FirstOrDefault();
        }

        // ---- One proposal -------------------------------------------------------------------------------

        /// <summary>
        /// The opened proposal: what it is with its acts, each question, the plan, the findings and the feedback.
        /// <paramref name="answer"/> sends the words of the box to a question.
        /// </summary>
        /// <param name="isOut">Words are on their way to the building agent.</param>
        public static List<TacSimActCard> ProposalCards(PortSectionView view, long opened, bool isOut, Action<string> answer)
        {
            var cards = new List<TacSimActCard>();
            if (view.Notice != null) cards.Add(new TacSimActCard($"<i>{Esc(view.Notice)}</i>"));
            if (view.Data == null) return cards;
            var row = view.Data["rows"][0];
            if (row.IsNull)
            {
                cards.Add(new TacSimActCard($"You have no proposal #{opened}."));
                return cards;
            }

            string id = row["id"].IsNumber ? row.Long("id").ToString(CultureInfo.InvariantCulture) : null;
            // What staff ask for has no request behind it, and no review before it.
            bool isStaffs = IsNull(row, "request_id");
            var lines = new List<string> { AskedFor(row) };
            if (!IsNull(row, "status_text")) lines.Add($"Why: {Plain(row, "status_text")}");
            string rounds = Plain(row, "rounds");
            string cost = row["cost_usd"].IsNumber ? "$" + row.Double("cost_usd").ToString("0.00", CultureInfo.InvariantCulture) : TacSimFeedWords.Unknown;
            string model = IsNull(row, "model") ? string.Empty : $", by {Plain(row, "model")}";
            lines.Add($"Planned so far: {rounds} {(rounds == "1" ? "call" : "calls")} for {cost}{model}.");
            lines.Add(WhoseWords);
            var head = new TacSimActCard(
                $"<b>Proposal #{Esc(Plain(row, "id"))}</b> {Status(row)}\n{Esc(string.Join("\n", lines))}",
                TacSimAct.From("BUILD IT", PortGateButton.From(row, "can_build"), id == null ? null : $"+build/go {id}",
                    $"builds proposal {id}: the site stands at once{(isStaffs ? string.Empty : " and waits for its review")}, and you cannot withdraw it any more."),
                TacSimAct.From("WITHDRAW", PortGateButton.From(row, "can_withdraw"), id == null ? null : $"+build/withdraw {id}",
                    $"withdraws proposal {id} for good{(isStaffs ? string.Empty : ", and the request behind it")}."));
            head.Elsewhere.Add(TacSimAct.From("SEND FEEDBACK", PortGateButton.From(row, "can_send_feedback"), id));
            cards.Add(head);

            if (!IsNull(row, "questions"))
            {
                foreach (var question in TacSimFeedWords.Rows(row["questions"])) cards.Add(QuestionCard(question, isOut, answer));
                string cut = row["questions"]["rows"].IsArray ? TacSimFeedWords.CutLine(row["questions"]) : TacSimFeedWords.UnknownList;
                if (cut != null) cards.Add(new TacSimActCard($"<b>The Building Agent Asks</b>\n{cut}"));
            }

            var pack = row["pack"];
            if (!row.ContainsKey("pack")) cards.Add(new TacSimActCard($"<b>The plan</b>\n{TacSimFeedWords.Unknown}"));
            else if (pack.IsNull) cards.Add(new TacSimActCard("<b>The plan</b>\nThere is none yet."));
            else
            {
                Tell(cards, $"The plan: {Plain(pack, "id")}@{Plain(pack, "version")}", pack, "entries", entry =>
                    $"{Plain(entry, "kind")} {Plain(entry, "id")}{(IsNull(entry, "name") ? string.Empty : $" — {Plain(entry, "name")}")}");
            }
            Tell(cards, "What it changes of what stands", row, "changes", change => $"{Plain(change, "change")} {Plain(change, "kind")} {Plain(change, "id")}");
            int stops = TacSimFeedWords.Rows(row["findings"]).Count(finding => finding.Bool("is_blocking"));
            string blocks = stops == 0 ? string.Empty : $", of which {stops} {(stops == 1 ? "stops" : "stop")} the build";
            Tell(cards, $"What the check found{blocks}", row, "findings", finding => Plain(finding, "text"));
            Tell(cards, "What you told the building agent", row, "feedback", text => text.AsString(TacSimFeedWords.Unknown));
            return cards;
        }

        private static TacSimActCard QuestionCard(JsonNode question, bool isOut, Action<string> answer)
        {
            string number = Plain(question, "number");
            string stands = IsNull(question, "answer") ? "Not answered yet." : $"Your answer: {Plain(question, "answer")}";
            var gate = PortGateButton.From(question, "can_answer");
            var act = TacSimAct.From("ANSWER", gate, question["number"].IsNumber ? number : null);
            if (act.IsOn)
            {
                // It takes the words of the box.
                act.Command = null;
                if (!isOut) act.Local = () => answer(number);
            }
            return new TacSimActCard($"<b>{Esc($"{number}. {Plain(question, "text")}")}</b>\n{Esc(stands)}", act);
        }

        /// <summary>A list under its heading. One that the server left out as null, or that is empty, has no heading either.</summary>
        private static void Tell(List<TacSimActCard> cards, string title, JsonNode row, string key, Func<JsonNode, string> words)
        {
            if (IsNull(row, key)) return;
            var list = row[key];
            var lines = list["rows"].IsArray ? TacSimFeedWords.Rows(list).Select(words).ToList() : new List<string> { TacSimFeedWords.UnknownList };
            string cut = TacSimFeedWords.CutLine(list);
            if (cut != null) lines.Add(cut);
            if (lines.Count > 0) cards.Add(new TacSimActCard($"<b>{Esc(title)}</b>\n{Esc(string.Join("\n", lines))}"));
        }

        // ---- The words that go out ----------------------------------------------------------------------

        /// <summary>A command is one line, and the server takes the spaces off its ends.</summary>
        private static string OneLine(string text) => Regex.Replace(text ?? string.Empty, "[\r\n]+", " ").Trim();

        /// <summary>Why these words cannot go out, or null. Nothing is cut: the server counts bytes, and so does this.</summary>
        public static string TooLong(string text, JsonNode frame, string key)
        {
            int bytes = Encoding.UTF8.GetByteCount(OneLine(text));
            bool isLong = frame != null && frame[key].IsNumber && bytes > frame.Long(key);
            return isLong ? $"This is {bytes} bytes long, and the game takes {frame.Long(key)}." : null;
        }

        /// <summary>Null when the kind is not one word, or when something is missing.</summary>
        public static string PlaceCommand(string kind, JsonNode place, string brief)
        {
            string word = (kind ?? string.Empty).Trim();
            string words = OneLine(brief);
            string id = place?.Str("id");
            bool isOneWord = word.Length > 0 && !word.Any(c => char.IsWhiteSpace(c) || c == '=');
            return isOneWord && !string.IsNullOrEmpty(id) && words.Length > 0 ? $"+build/place {word} {id}={words}" : null;
        }

        public static string AnswerCommand(long id, string number, string answer) =>
            OneLine(answer).Length > 0 ? $"+build/answer {id}/{number}={OneLine(answer)}" : null;

        public static string FeedbackCommand(long id, string text) =>
            OneLine(text).Length > 0 ? $"+build/feedback {id}={OneLine(text)}" : null;

        /// <summary>The proposals with this brief. A long one has only its start in the list.</summary>
        public static List<string> ProposalsWithBrief(string brief, JsonNode proposals) => TacSimFeedWords.Rows(proposals)
            .FindAll(row => row.Str("brief") == brief || (row.Bool("brief_truncated") && brief.StartsWith(Plain(row, "brief"), StringComparison.Ordinal)))
            .ConvertAll(row => Plain(row, "id"));

        /// <summary>What went out to the one proposal: `number=answer`, or `=feedback`.</summary>
        public static List<string> RepliesWith(string words, JsonNode proposals)
        {
            var row = proposals["rows"][0];
            var found = TacSimFeedWords.Rows(row["questions"]).FindAll(q => $"{Plain(q, "number")}={Plain(q, "answer")}" == words).ConvertAll(q => Plain(q, "number"));
            var told = TacSimFeedWords.Rows(row["feedback"]);
            for (int i = 0; i < told.Count; i++)
                if ("=" + told[i].AsString() == words) found.Add($"feedback {i}");
            return found;
        }
    }
}
