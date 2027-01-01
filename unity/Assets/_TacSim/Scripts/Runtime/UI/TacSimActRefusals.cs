using System;
using System.Collections.Generic;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.UI
{
    /// <summary>
    /// What the server says against the acts of a desk, so that the row of the act can say it. The log has it too. There are two kinds. At once: the
    /// next line of an error while the act is on its way, until any act is pressed. And later: a line of the server that names by itself what it is
    /// about, which is kept under that name until its owner forgets it, whether an act is out or not.
    /// </summary>
    internal sealed class TacSimActRefusals
    {
        private const string ErrorTag = "error";

        private readonly Func<string, bool> _isOut;
        private readonly Action _changed;
        private readonly Dictionary<string, string> _late = new Dictionary<string, string>();
        private Func<string, string> _keyOf;
        private string _actId, _lines, _words;
        private int _pressesThen;
        private bool _listens, _isTurned;

        /// <param name="isOut">Whether the act with this id is still on its way: `acts.IsOut`.</param>
        /// <param name="changed">A row has something to say now.</param>
        internal TacSimActRefusals(Func<string, bool> isOut, Action changed) => (_isOut, _changed) = (isOut, changed);

        /// <summary>An act goes out now. It is called before its lines are sent, since an answer can come in the same moment. Of two that are out the last one is meant.</summary>
        /// <param name="lines">What it sends. With them another line of the client ends the wait, since the next refusal can be about that one.</param>
        internal void Went(string actId, string lines = null) => (_actId, _lines, _words, _pressesThen, _listens, _isTurned) = (actId ?? string.Empty, lines, null, TacSimKitDesk.Presses, true, false);

        /// <summary>A line of the client went to the server.</summary>
        internal void Sent(string line)
        {
            if (!_listens || _lines == null) return;
            line = line?.Trim();
            if (!Array.Exists(_lines.Split('\n'), one => one.Trim() == line)) _listens = false;
        }

        /// <returns>The id of the act that this line refuses at once, or null.</returns>
        internal string Hear(in TacSimLogLine line)
        {
            if (line.Source != LogSource.System) return null;
            string key = _keyOf?.Invoke(line.Plain);
            if (key != null)
            {
                _late[key] = line.Plain;
                _changed();
                return null;
            }
            if (!_listens || line.Topic != ErrorTag) return null;
            _listens = false;
            if (!_isOut(_actId)) return null;
            if (_isTurned) return _actId;
            _words = line.Plain;
            _changed();
            return _actId;
        }

        /// <summary>
        /// The player turned to something else, and these acts would do another thing now: another hull, another amount, another operation. What was said
        /// against the last one is not about this, and neither is what comes still. The log has both.
        /// </summary>
        /// <param name="acts">Their ids. One that ends with a colon is the beginning of several.</param>
        internal void Turned(params string[] acts)
        {
            if (_actId == null || !Array.Exists(acts, act => act.EndsWith(":", StringComparison.Ordinal) ? _actId.StartsWith(act, StringComparison.Ordinal) : _actId == act)) return;
            (_words, _isTurned) = (null, true);
        }

        /// <summary>The words for the row of this act, or null.</summary>
        internal string Of(string actId) => _words != null && _actId == actId && TacSimKitDesk.Presses == _pressesThen ? _words : null;

        /// <summary>Which lines of the server are kept that come late, whatever their topic is.</summary>
        /// <param name="key">What a line is about, such as the number of an order, or null for a line that is none of these.</param>
        internal void Later(Func<string, string> key) => _keyOf = key;

        /// <summary>What came late about this, or null.</summary>
        internal string LateOf(string key) => key != null && _late.TryGetValue(key, out string words) ? words : null;

        /// <summary>It is over, such as with the next press on that order.</summary>
        internal void Forget(string key)
        {
            if (key != null) _late.Remove(key);
        }

        /// <summary>Another character plays.</summary>
        internal void Forget()
        {
            _late.Clear();
            (_words, _listens) = (null, false);
        }
    }
}
