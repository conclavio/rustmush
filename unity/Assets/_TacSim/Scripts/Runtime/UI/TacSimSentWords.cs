using System;
using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// Words that went out from a box. They stay in the box until the list of the feed has them, because the server can
    /// refuse them, and its line is all that says so. The twin of `web/src/lib/tacsim/sentWords.svelte.ts`.
    /// </summary>
    internal sealed class TacSimSentWords
    {
        /// <summary>The numbers of the rows that have these words.</summary>
        private readonly Func<string, JsonNode, List<string>> _rowsWith;
        /// <summary>The words name their row, as a note's category does. One that has them already is what was asked for.</summary>
        private readonly bool _nameTheirRow;
        private string _words;
        /// <summary>Rows with the same words that were there before. They do not say that these were taken.</summary>
        private List<string> _before;
        /// <summary>The request that had failed when they went out, or 0. Its trouble is from before.</summary>
        private int _failedAtSend;
        private Action _taken;

        public TacSimSentWords(Func<string, JsonNode, List<string>> rowsWith, bool nameTheirRow = false)
        {
            _rowsWith = rowsWith;
            _nameTheirRow = nameTheirRow;
        }

        /// <summary>The words of a command that is `+name what=words`, as they went out.</summary>
        public static string Of(string command) => command.Substring(command.IndexOf('=') + 1);

        /// <summary>
        /// Call it after the command and the request that follows it. <paramref name="taken"/> empties the box.
        /// </summary>
        public void Send(string words, PortSectionView view, Action taken)
        {
            // The list has them as they went out.
            words = MushWsClient.WithoutTabs(words);
            _words = words;
            _before = view.Data != null && !_nameTheirRow ? _rowsWith(words, view.Data) : new List<string>();
            _failedAtSend = view.FailedAsk;
            _taken = taken;
        }

        public void Forget() => _words = null;

        /// <summary>Reads what the list says now.</summary>
        public void Settle(PortSectionView view)
        {
            if (_words == null || view.Old || view.State == PortSectionState.Loading) return;
            bool taken = view.Data != null && _rowsWith(_words, view.Data).Exists(row => !_before.Contains(row));
            _words = null;
            if (taken) _taken();
        }

        /// <summary>
        /// Whether they are still on the way. The button is off until then, so that they go out once. They can go out again
        /// when a read after them failed. The answer to an older read says nothing of that.
        /// </summary>
        public bool IsOut(PortSectionView view) => _words != null && (view.Trouble == null || view.FailedAsk == _failedAtSend);
    }

    /// <summary>
    /// The purchases and sales of every window that are on their way, until the board of the port has been read again. A button
    /// whose command is among them says so and does nothing.
    /// </summary>
    internal sealed class TacSimSentTrades
    {
        private readonly TacSimSentWords _sent = new TacSimSentWords((_, _) => new List<string>());
        private readonly List<string> _commands = new List<string>();

        public bool IsOut(string sends, PortSectionView board) =>
            _sent.IsOut(board) && !string.IsNullOrEmpty(sends) && Array.Exists(sends.Split('\n'), _commands.Contains);

        /// <summary>The same by the listing that each command trades: 5 of a lot are on their way, so nobody sells all of it.</summary>
        public bool IsSent(string sends, PortSectionView board) =>
            _sent.IsOut(board) && !string.IsNullOrEmpty(sends) && Array.Exists(sends.Split('\n'), line => _commands.Exists(sent => TacSimTradeActs.ListingOf(sent) == TacSimTradeActs.ListingOf(line)));

        public string All(PortSectionView board) => _sent.IsOut(board) ? string.Join("\n", _commands) : string.Empty;

        public void Send(string sends, PortSectionView board)
        {
            if (board.State != PortSectionState.Data) return;
            if (!_sent.IsOut(board)) _commands.Clear();
            _commands.AddRange(sends.Split('\n'));
            _sent.Send(sends, board, () => { });
        }

        /// <summary>True when they were on their way until now.</summary>
        public bool Settle(PortSectionView board)
        {
            _sent.Settle(board);
            if (_commands.Count == 0 || _sent.IsOut(board)) return false;
            _commands.Clear();
            return true;
        }
    }
}
