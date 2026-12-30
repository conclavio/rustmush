using System;
using System.Collections.Generic;
using System.Linq;

namespace TacSim.UI
{
    /// <summary>What the player's line is when nothing in it says so.</summary>
    public enum LogInputMode : byte { Command, Say, Pose, Page }

    /// <summary>
    /// Makes the line that goes to the server from the words in the field and the mode beside it, and the other way around for a line
    /// that a window or the history puts there. The rules are those of the web client (`web/src/lib/composer.ts`): the marks
    /// `"`, `:`, `;` and `\` and the word of a channel win over the mode. A line with `+`, `@` or `/` is always a command. The web has
    /// no mode for a page. Here only a command wins over it, or private words that begin with a mark would go to the room.
    /// </summary>
    public static class TacSimInputMode
    {
        private const string SayWord = "say ", PoseWord = "pose ", PageWord = "page ";

        /// <summary>Whether the line is a command in every mode.</summary>
        public static bool IsCommand(string typed)
        {
            typed = (typed ?? string.Empty).TrimStart();
            return typed.Length > 0 && "/@+".IndexOf(typed[0]) >= 0;
        }

        /// <summary>The mode that the line in the field really has.</summary>
        public static LogInputMode Lit(LogInputMode mode, string typed) => IsCommand(typed) ? LogInputMode.Command : mode;

        /// <summary>The line to send, or nothing for an empty field.</summary>
        /// <param name="to">Who gets the page. Without a name the player writes it in the field, as `name = message`.</param>
        /// <param name="channels">The words with which this player speaks on a channel.</param>
        public static string LineOf(LogInputMode mode, string to, string typed, IEnumerable<string> channels = null)
        {
            string words = (typed ?? string.Empty).Trim();
            if (words.Length == 0 || mode == LogInputMode.Command || Wins(words, mode, channels)) return words;
            if (mode != LogInputMode.Page || !string.IsNullOrEmpty(to)) return Before(mode, to) + words;
            int at = words.IndexOf('=');
            return at < 0 ? PageWord + words : $"{PageWord}{words.Substring(0, at).Trim()}={words.Substring(at + 1).Trim()}";
        }

        /// <summary>What the mode puts before the words. In a field without words it is all of the line.</summary>
        public static string Before(LogInputMode mode, string to) => mode switch
        {
            LogInputMode.Say => SayWord,
            LogInputMode.Pose => PoseWord,
            LogInputMode.Page => string.IsNullOrEmpty(to) ? PageWord : $"{PageWord}{to}=",
            _ => string.Empty,
        };

        /// <summary>
        /// The mode for a line that a window or the history brings, and what then stands in the field. Any line but speech is a command,
        /// or an order to a unit would be spoken aloud. A command that says so itself, and a mark of speech, leave the mode as it is,
        /// but in a page a mark makes the line a command, or what is for the room would go to one person.
        /// </summary>
        public static (LogInputMode mode, string to, string words) Of(string line, LogInputMode now, string toNow, IEnumerable<string> channels = null)
        {
            line = (line ?? string.Empty).TrimStart();
            if (line.Length == 0 || IsCommand(line)) return (now, toNow, line);
            if (HasMark(line)) return (now == LogInputMode.Page ? LogInputMode.Command : now, toNow, line);
            var (mode, to, words) = Speech(line);
            // The words may begin with a mark or with the word of a channel. In the mode they would be another line.
            if (mode == LogInputMode.Command || words.Trim().Length > 0 && Wins(words.Trim(), mode, channels)) return (LogInputMode.Command, toNow, line);
            return (mode, mode == LogInputMode.Page ? to : toNow, words);
        }

        /// <summary>Whether others see that the player is writing. Only what the room will hear does that.</summary>
        public static bool Composes(LogInputMode mode, string typed, IEnumerable<string> channels = null)
        {
            string words = (typed ?? string.Empty).Trim();
            return words.Length > 0 && (mode == LogInputMode.Say || mode == LogInputMode.Pose) && !IsCommand(words) && !IsOnChannel(words, channels);
        }

        /// <summary>Who gets the page that this line is, or null.</summary>
        public static string PagedIn(string line)
        {
            if (TacSimTypedLine.PrivateTalk(line).kind != TacSimTypedLine.Page) return null;
            var (_, to, _) = Speech(line.Trim());
            return to;
        }

        private static (LogInputMode mode, string to, string words) Speech(string line)
        {
            if (Begins(line, SayWord)) return (LogInputMode.Say, null, line.Substring(SayWord.Length));
            if (Begins(line, PoseWord)) return (LogInputMode.Pose, null, line.Substring(PoseWord.Length));
            string rest = Begins(line, PageWord) ? line.Substring(PageWord.Length) : Begins(line, "p ") ? line.Substring(2) : null;
            if (rest == null) return (LogInputMode.Command, null, line);
            int at = rest.IndexOf('=');
            string to = at < 0 ? string.Empty : rest.Substring(0, at).Trim();
            return to.Length == 0 ? (LogInputMode.Page, null, rest) : (LogInputMode.Page, to, rest.Substring(at + 1));
        }

        private static bool Begins(string line, string word) => line.StartsWith(word, StringComparison.OrdinalIgnoreCase);

        private static bool HasMark(string words) => "\":;\\".IndexOf(words[0]) >= 0;

        private static bool IsOnChannel(string words, IEnumerable<string> channels)
        {
            int end = words.IndexOf(' ');
            return (channels ?? Array.Empty<string>()).Contains(end < 0 ? words : words.Substring(0, end), StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>Whether the words are a line of their own in this mode, and get nothing before them.</summary>
        private static bool Wins(string words, LogInputMode mode, IEnumerable<string> channels) =>
            IsCommand(words) || mode != LogInputMode.Page && (HasMark(words) || IsOnChannel(words, channels));
    }
}
