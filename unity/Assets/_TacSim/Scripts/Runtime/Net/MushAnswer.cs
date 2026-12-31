using System;
using TacSim.Core;

namespace TacSim.Net
{
    /// <summary>
    /// What the player answers to a question of the game (`mush_proto::RespondChoice`). It is a value of its own and no word, so that
    /// nothing that a player types can be taken for another answer.
    /// </summary>
    public readonly struct MushAnswer : IEquatable<MushAnswer>
    {
        private enum Kind { None, Confirm, Choose, Text }

        /// <summary>The longest text that the server takes (`mush_proto::MAX_REQUEST_TEXT_BYTES`). It drops a longer one without a word.</summary>
        public const int MostTextBytes = 2048;

        private readonly Kind _kind;
        private readonly bool _yes;
        private readonly string _words;

        private MushAnswer(Kind kind, bool yes = false, string words = null) => (_kind, _yes, _words) = (kind, yes, words);

        public static readonly MushAnswer Yes = new MushAnswer(Kind.Confirm, true), No = new MushAnswer(Kind.Confirm);
        /// <summary>The player does not answer. The game goes on at once, as it would at the end of the time.</summary>
        public static readonly MushAnswer None = default;
        /// <param name="id">The id of one of the options that were sent.</param>
        public static MushAnswer Choose(string id) => new MushAnswer(Kind.Choose, words: id ?? string.Empty);
        public static MushAnswer Words(string text) => new MushAnswer(Kind.Text, words: text ?? string.Empty);

        /// <summary>Whether a question of this kind takes it. The server drops any other without a word, and still waits.</summary>
        public bool Fits(string kind) => _kind switch
        {
            Kind.Confirm => kind == MushServerRequest.Confirm,
            Kind.Choose => kind == MushServerRequest.Choice,
            Kind.Text => kind == MushServerRequest.Text || kind == MushServerRequest.Target,
            _ => true,
        };

        internal JsonNode ToJson()
        {
            var choice = JsonNode.NewObject();
            choice["t"] = JsonNode.FromString(_kind switch { Kind.Confirm => "confirm", Kind.Choose => "choose", Kind.Text => "text", _ => "cancel" });
            if (_kind == Kind.Confirm) choice["d"] = JsonNode.FromBool(_yes);
            else if (_kind != Kind.None) choice["d"] = JsonNode.FromString(_words);
            return choice;
        }

        public bool Equals(MushAnswer other) => _kind == other._kind && _yes == other._yes && _words == other._words;
        public override bool Equals(object other) => other is MushAnswer answer && Equals(answer);
        public override int GetHashCode() => (_kind, _yes, _words).GetHashCode();
        public override string ToString() => ToJson().ToJson();
    }
}
