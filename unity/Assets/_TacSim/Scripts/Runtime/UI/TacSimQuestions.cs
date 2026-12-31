using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>A question of the game, with what the player has written to it so far.</summary>
    internal sealed class TacSimQuestion
    {
        internal enum End
        {
            /// <summary>The game still waits.</summary>
            None,
            /// <summary>The time was up, and the game went on by itself.</summary>
            TimeIsUp,
            /// <summary>The game was started anew, and nobody there knows of it any more.</summary>
            IsForgotten
        }

        internal TacSimQuestion(MushServerRequest asked, long sentMs)
        {
            Asked = asked;
            SentMs = sentMs;
        }

        public MushServerRequest Asked { get; internal set; }
        /// <summary>When the server sent it, by its own clock, or 0.</summary>
        internal long SentMs;
        /// <summary>The words in the field. They stay while the question waits on its card.</summary>
        public string Draft = string.Empty;
        public End Ended { get; internal set; }
        public string Key => $"question:{Asked.Epoch}:{Asked.Id}";

        /// <summary>The kind takes a line that the player writes.</summary>
        public bool WantsWords => Asked.Kind == MushServerRequest.Text || Asked.Kind == MushServerRequest.Target;

        /// <param name="now">The time of the server in seconds since 1970, or null while nobody has said it.</param>
        /// <returns>Null for one without an end.</returns>
        public double? SecondsLeft(double? now) => Asked.DeadlineMs > 0 && now is double at ? Asked.DeadlineMs / 1000.0 - at : (double?)null;

        /// <summary>How much of its time is left, from 1 down to 0. The whole time is said nowhere, so it is a length and no figure.</summary>
        public float PartLeft(double? now)
        {
            double whole = (Asked.DeadlineMs - SentMs) / 1000.0;
            return SecondsLeft(now) is double left && whole > 0.0 ? Mathf.Clamp01((float)(left / whole)) : 0f;
        }

        /// <summary>`12 min left`, or empty.</summary>
        public string TimeLeft(double? now) => SecondsLeft(now) is double left ? TacSimOfferTime.Words((long)left) : string.Empty;
    }

    /// <summary>
    /// The questions of the game that wait for the player, the one whose time ends first in front. Nothing answers one but the player,
    /// and nothing takes one away but an answer, its time, a new start of the game, and another character. A new connection does not: the
    /// server sends no question again that this client has had.
    /// </summary>
    internal sealed class TacSimQuestions
    {
        /// <summary>The server keeps no more of them for a player (`mush_core::request`).</summary>
        public const int Most = 32;

        private readonly Func<MushServerRequest, MushAnswer, bool> _send;
        private readonly Func<double?> _now;
        private readonly List<TacSimQuestion> _waiting = new List<TacSimQuestion>();

        /// <param name="send">Sends an answer, and says whether it went out.</param>
        /// <param name="now">The time of the server in seconds since 1970, or null.</param>
        public TacSimQuestions(Func<MushServerRequest, MushAnswer, bool> send, Func<double?> now) => (_send, _now) = (send, now);

        public event Action OnChanged;

        public IReadOnlyList<TacSimQuestion> Waiting => _waiting;

        /// <param name="sentMs">When the server sent it, by its own clock, or 0 when it did not say so.</param>
        public void Hear(MushServerRequest asked, long sentMs)
        {
            if (asked == null) return;
            if (sentMs <= 0 && _now() is double now) sentMs = (long)(now * 1000.0);
            foreach (var old in _waiting.Where(one => one.Asked.Epoch != asked.Epoch)) old.Ended = TacSimQuestion.End.IsForgotten;
            _waiting.RemoveAll(one => one.Ended != TacSimQuestion.End.None);
            var same = _waiting.Find(one => one.Asked.Id == asked.Id);
            if (same != null) (same.Asked, same.SentMs) = (asked, sentMs);
            else if (_waiting.Count < Most) _waiting.Add(new TacSimQuestion(asked, sentMs));
            _waiting.Sort(Order);
            OnChanged?.Invoke();
        }

        private static int Order(TacSimQuestion one, TacSimQuestion other)
        {
            long EndOf(TacSimQuestion question) => question.Asked.DeadlineMs > 0 ? question.Asked.DeadlineMs : long.MaxValue;
            int byEnd = EndOf(one).CompareTo(EndOf(other));
            return byEnd != 0 ? byEnd : one.Asked.Id.CompareTo(other.Asked.Id);
        }

        /// <returns>False when it did not go out. The question still waits then.</returns>
        public bool Answer(TacSimQuestion one, MushAnswer answer)
        {
            if (one == null || one.Ended != TacSimQuestion.End.None || !_waiting.Contains(one) || !_send(one.Asked, answer)) return false;
            _waiting.Remove(one);
            OnChanged?.Invoke();
            return true;
        }

        /// <summary>Takes out those whose time is up. The server says nothing of them.</summary>
        public IReadOnlyList<TacSimQuestion> TakeOver()
        {
            var now = _now();
            var over = _waiting.FindAll(one => one.SecondsLeft(now) <= 0.0);
            if (over.Count == 0) return over;
            foreach (var one in over) one.Ended = TacSimQuestion.End.TimeIsUp;
            _waiting.RemoveAll(over.Contains);
            OnChanged?.Invoke();
            return over;
        }

        /// <summary>Another character plays.</summary>
        public void Forget()
        {
            if (_waiting.Count == 0) return;
            _waiting.Clear();
            OnChanged?.Invoke();
        }
    }
}
