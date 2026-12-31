using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>What an entry of a talk is.</summary>
    internal enum TacSimTalkKind
    {
        /// <summary>What the player asked, or the act that they pressed. Plain text.</summary>
        Asked,
        /// <summary>What the person says or does, as the log draws it.</summary>
        Said,
        /// <summary>A line of the server that answers an act of the panel, as the log draws it.</summary>
        Answer,
        /// <summary>The server refuses an act of the panel, plain. It stands where the player looks, and not in the log alone.</summary>
        Refused
    }

    internal readonly struct TacSimTalkEntry
    {
        public readonly TacSimTalkKind Kind;
        public readonly string Words;

        public TacSimTalkEntry(TacSimTalkKind kind, string words)
        {
            Kind = kind;
            Words = words;
        }

        /// <summary>How many lines it has of its own, before it wraps.</summary>
        internal int Lines => Words.Count(letter => letter == '\n') + 1;
    }

    /// <summary>
    /// What was said in one talk, or what a thing or a small desk has answered. A command that goes out takes nothing away. Speech of
    /// others and the player's own line stand in the log alone. It reads no words: who speaks and what is an answer come from the frames.
    /// </summary>
    internal sealed class TacSimTalk
    {
        internal const int MostLines = 30;
        /// <summary>When a person has answered nothing for so long, they are taken to think no more: a lost connection tells of no end.</summary>
        internal const float ThinkSeconds = 20f;
        /// <summary>How long the lines of the server are taken for the answer to an act.</summary>
        internal const float AnswerSeconds = 10f;

        private readonly List<TacSimTalkEntry> _entries = new List<TacSimTalkEntry>();
        /// <summary>The tag of a line with which the server refuses something.</summary>
        private const string RefusalTag = "error";
        private float _thinksUntil = float.MinValue, _answersUntil = float.MinValue, _refusedUntil = float.MinValue;
        private bool _thinks;
        private string _asked;

        internal TacSimTalk(string personId = null, string personName = null)
        {
            PersonId = personId;
            PersonName = personName?.Trim() ?? string.Empty;
        }

        /// <summary>Null for a talk that knows the name alone, and for a thing.</summary>
        internal string PersonId { get; }
        internal string PersonName { get; }
        internal IReadOnlyList<TacSimTalkEntry> Entries => _entries;
        internal bool Thinks => _thinks;

        /// <summary>Whether this is the person. Without an id on both sides it goes by the whole name.</summary>
        internal bool IsWith(string id, string name) =>
            !string.IsNullOrEmpty(PersonId) && !string.IsNullOrEmpty(id) ? string.Equals(PersonId, id, StringComparison.Ordinal)
            : PersonName.Length > 0 && string.Equals(PersonName, name?.Trim(), StringComparison.OrdinalIgnoreCase);

        /// <summary>An act of the panel sends this line now. For a while the server can refuse it.</summary>
        internal void Pressed(string command)
        {
            _asked = command?.Trim();
            _answersUntil = float.MinValue;
            _refusedUntil = Time.unscaledTime + AnswerSeconds;
        }

        /// <summary>The player asks something, or presses an act. The answer to the one before it is over.</summary>
        /// <param name="command">The line that the server answers with lines, or null when it does not.</param>
        internal void Asked(string plain, string command = null)
        {
            if (command != null) _asked = command.Trim();
            _answersUntil = command != null ? Time.unscaledTime + AnswerSeconds : float.MinValue;
            if (!string.IsNullOrWhiteSpace(plain)) Add(TacSimTalkKind.Asked, plain.Trim());
        }

        /// <summary>The answer to this line belongs here too, and nobody has to be told that it was asked for.</summary>
        internal void Awaits(string command) => Asked(null, command);

        /// <summary>A line left the client. When it is another one than that which is waited for, what comes now can be the answer to it.</summary>
        internal void Sent(string command)
        {
            if (_asked != null && !string.Equals(_asked, command?.Trim(), StringComparison.Ordinal)) _answersUntil = _refusedUntil = float.MinValue;
        }

        /// <returns>False when it is not this person who speaks.</returns>
        internal bool Said(string id, string name, string markup)
        {
            if (string.IsNullOrWhiteSpace(markup) || !IsWith(id, name)) return false;
            _thinks = false;
            Add(TacSimTalkKind.Said, markup);
            return true;
        }

        /// <summary>A line of the server that nobody else asked for.</summary>
        /// <param name="stands">The text that stands there already, plain. The answer to a look at a thing is often the same.</param>
        internal bool Hear(in TacSimLogLine line, string stands = null)
        {
            if (line.Source != LogSource.System || string.IsNullOrWhiteSpace(line.Plain)) return false;
            if (line.Topic == RefusalTag && Time.unscaledTime < _refusedUntil)
            {
                Add(TacSimTalkKind.Refused, line.Plain.Trim());
                return true;
            }
            if (Time.unscaledTime >= _answersUntil) return false;
            string says = line.Plain.Trim();
            // The text of a thing stands there with other brackets, so that nobody writes markup into it.
            if (stands != null && (stands.Trim() == says || stands.Trim() == MushProtocol.EscapeUnityRichText(says))) return false;
            Add(TacSimTalkKind.Answer, line.Markup.TrimEnd());
            return true;
        }

        /// <returns>Whether something has changed.</returns>
        internal bool Thinking(string id, string name, bool active)
        {
            if (!IsWith(id, name)) return false;
            if (active) _thinksUntil = Time.unscaledTime + ThinkSeconds;
            if (_thinks == active) return false;
            _thinks = active;
            return true;
        }

        /// <summary>In each frame.</summary>
        /// <returns>Whether the person thinks no more.</returns>
        internal bool Tick()
        {
            if (!_thinks || Time.unscaledTime < _thinksUntil) return false;
            _thinks = false;
            return true;
        }

        private void Add(TacSimTalkKind kind, string words)
        {
            _entries.Add(new TacSimTalkEntry(kind, words));
            // The newest stands whole, also when it alone is longer.
            while (_entries.Count > 1 && _entries.Sum(entry => entry.Lines) > MostLines) _entries.RemoveAt(0);
        }
    }
}
