namespace TacSim.UI
{
    /// <summary>
    /// What the player has pressed on the page of a quest and what became of it. Each press ends: the next frame of the quests has what was
    /// asked for, or the server refuses it with a line, or nobody answers. The owner sends, and says what it hears.
    /// </summary>
    internal sealed class TacSimQuestCheck
    {
        /// <summary>How long the game has to answer a command.</summary>
        internal const float AnswerSeconds = 5f;
        /// <summary>A refusal can still come for a command that has left so short a time before.</summary>
        private const float OverlapSeconds = 1.5f;
        /// <summary>The tag of a line with which the server refuses.</summary>
        private const string RefusalTag = "error";

        internal enum What
        {
            None, Accept, Decline, Verify, Finish, Abandon, Recover,
            /// <summary>An act of one step, such as the purchase of the license.</summary>
            Step
        }

        internal enum End
        {
            None, Refused, NoAnswer,
            /// <summary>Something was refused, and it cannot be told which of two commands it was.</summary>
            Unclear
        }

        private float _until;
        private bool _hasLeft, _isMixed, _heardRefusal;
        private float _otherLeftAt = float.MinValue;

        internal What Is { get; private set; }
        /// <summary>The quest, the act on the page, and the line that went out.</summary>
        internal string Key { get; private set; } = string.Empty;
        internal string Id { get; private set; } = string.Empty;
        internal string Command { get; private set; } = string.Empty;
        internal bool Runs { get; private set; }
        internal End Ended { get; private set; }
        /// <summary>The refusal of the server, whole.</summary>
        internal string Line { get; private set; } = string.Empty;

        internal bool RunsAs(What what, string key) => Runs && Is == what && Key == key;

        /// <summary>What stands on the page when it has ended without the answer, in plain words. Empty while nothing has.</summary>
        internal string Says => Ended switch
        {
            End.Refused => Line,
            End.NoAnswer => "No answer from the game.",
            End.Unclear => "The game refused something. Its answer is in the log.",
            _ => string.Empty,
        };

        /// <summary>Before the command goes out.</summary>
        /// <param name="hasLeft">The same command is on its way already, so that it does not go out again.</param>
        internal void Begin(What what, string key, string id, string command, float now, bool hasLeft = false)
        {
            Stop();
            (Is, Key, Id, Command) = (what, key ?? string.Empty, id ?? string.Empty, (command ?? string.Empty).Trim());
            Runs = true;
            _until = now + AnswerSeconds;
            _hasLeft = hasLeft;
            _isMixed = !hasLeft && now - _otherLeftAt < OverlapSeconds;
        }

        /// <summary>A command has left the client, whoever sent it.</summary>
        internal void NoteSent(string command, float now)
        {
            if (Runs && !_hasLeft && command == Command)
            {
                _hasLeft = true;
                return;
            }
            _otherLeftAt = now;
            _isMixed |= Runs;
        }

        /// <summary>The server says something. It does not say which command it answers, so a refusal counts only when no other one went out.</summary>
        /// <returns>Whether the press has ended with it.</returns>
        internal bool NoteAnswer(in TacSimLogLine said)
        {
            if (!Runs || !_hasLeft || said.Source != LogSource.System || said.Topic != RefusalTag) return false;
            _heardRefusal = true;
            if (_isMixed) return false;
            Line = said.Plain;
            return Finish(End.Refused);
        }

        /// <summary>In each frame.</summary>
        /// <returns>Whether the time is up just now.</returns>
        internal bool Tick(float now) => Runs && now >= _until && Finish(_heardRefusal ? End.Unclear : End.NoAnswer);

        private bool Finish(End end)
        {
            Runs = false;
            Ended = end;
            return true;
        }

        /// <summary>It is answered, or nobody waits for it any more.</summary>
        internal void Stop()
        {
            (Is, Key, Id, Command, Line) = (What.None, string.Empty, string.Empty, string.Empty, string.Empty);
            Runs = _hasLeft = _isMixed = _heardRefusal = false;
            Ended = End.None;
        }
    }
}
