using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// One letter of the player's own mailbox, from `message` of the feed `mail` (docs/interface/08-panel-feeds.md). It says
    /// what `@mail id:&lt;n&gt;` prints, which is what the web and the terminal show in the log.
    /// </summary>
    internal static class TacSimMailLetter
    {
        public const string Feed = "mail";
        public const string NotInTheBox = "That letter is not in your mailbox.";
        private const string NotSent = "The game did not send that letter.";

        /// <summary>The parameters that ask for the letter with this number.</summary>
        public static JsonNode ParamsOf(long id)
        {
            var asks = JsonNode.NewObject();
            asks["message_id"] = JsonNode.FromLong(id);
            return asks;
        }

        /// <summary>What the reader shows, as rich text.</summary>
        public static string Words(PortSectionView view)
        {
            var lines = new List<string>();
            if (view.Notice != null) lines.Add($"<i>{MushProtocol.EscapeUnityRichText(view.Notice)}</i>");
            if (view.State == PortSectionState.Data) lines.AddRange(Letter(view.Data));
            return string.Join("\n", lines);
        }

        private static IEnumerable<string> Letter(JsonNode frame)
        {
            // A game that is older than the parameter leaves the key out.
            if (!frame.ContainsKey("message")) return new[] { NotSent };
            var letter = frame["message"];
            if (letter.IsNull) return new[] { NotInTheBox };
            var lines = new List<string>
            {
                Heading("From", TacSimFeedWords.Of(letter["from"], "name")),
                Heading("To", letter["to"].AsArray() is { } to ? string.Join(", ", to.Select(one => TacSimFeedWords.Of(one, "name"))) : TacSimFeedWords.Unknown),
                Heading("Date", letter["sent_utc"].IsNumber ? Date(letter.Long("sent_utc")) : TacSimFeedWords.Unknown),
                Heading("Subject", TheirWords(TacSimFeedWords.Of(letter, "subject")))
            };
            // Null when it answers none, and null for everybody but the sender.
            if (!letter.ContainsKey("reply_to") || !letter["reply_to"].IsNull) lines.Add(Heading("In-Reply-To", $"message id {TacSimFeedWords.Of(letter, "reply_to")}"));
            if (!letter.ContainsKey("delivery_text") || !letter["delivery_text"].IsNull) lines.Add(Heading("Transit", TacSimFeedWords.Of(letter, "delivery_text")));
            lines.Add("----");
            // Each line has the color by itself, because the pane can go on in a further block. The body has no way out of it,
            // so a heading that somebody writes into a letter does not look like one.
            lines.AddRange(TacSimFeedWords.Of(letter, "body").Split('\n').Select(line => TheirWords(line.TrimEnd('\r'))));
            return lines;
        }

        private static string Heading(string label, string words) => $"<color=#66EECC><b>{label}:</b></color> {words}";

        private static string TheirWords(string escaped) => escaped.Length == 0 ? string.Empty : $"<color=#BBD8EE>{escaped}</color>";

        /// <summary>As the command prints it: Aug 27 2026 14:03 UTC.</summary>
        private static string Date(long utc) =>
            DateTimeOffset.FromUnixTimeSeconds(utc).UtcDateTime.ToString("MMM dd yyyy HH:mm", CultureInfo.InvariantCulture) + " UTC";
    }
}
