using System;
using System.Collections.Generic;
using TacSim.Net;
using UnityEngine;

namespace TacSim.UI
{
    /// <summary>What a line of the log is. The frame of the server says it, or the place in the client that writes the line.</summary>
    public enum LogSource : byte
    {
        /// <summary>The client's own word on itself: the connection, an update, the sound, a trade.</summary>
        Note,
        /// <summary>What the player sent.</summary>
        Command,
        Room,
        /// <summary>The client's own word on the way on foot.</summary>
        Way,
        /// <summary>The same, for the way that the tracked quest asks for.</summary>
        QuestWay,
        /// <summary>Somebody in the room says or does something. The topic is the kind of the frame.</summary>
        Speech,
        Weather,
        Page,
        Ooc,
        Channel,
        Mail,
        /// <summary>A line of the server. The topic is its tag.</summary>
        System,
        /// <summary>A notice of the server. The topic is its category.</summary>
        Notice,
        /// <summary>What the arena says of a fight.</summary>
        Fight,
        /// <summary>The client's own word at the controls of a ship or a unit.</summary>
        Cockpit
    }

    /// <summary>Who is hit in an event of a fight, when the event says so.</summary>
    public enum LogSide : byte { None, Incoming, Outgoing }

    /// <summary>
    /// One line of the log with what its frame says about it. The type chooses the tab and the look, and nobody reads the
    /// words for that. It is a value, so that the log makes no object for a line.
    /// </summary>
    public readonly struct TacSimLogLine
    {
        // The same as in `TacSimPalette`, as the markup of a text wants them. A test holds them together.
        public const string TextHex = "#E6EDF5";
        public const string SecondaryHex = "#C3CEDB";
        public const string MutedHex = "#93A4B8";
        public const string BodyHex = "#D5DEE9";
        public const string CyanHex = "#6CC7E6";
        public const string RedHex = "#F0776B";
        public const string AmberHex = "#F2B544";
        public static readonly Color TextColor = TacSimPalette.Text;

        /// <summary>The tags of the arena and of the tactical grid (`tacsim::arena_bridge::NOTICE_CATEGORY`).</summary>
        private const string ArenaTag = "arena";
        private const string TacticsTag = "tactics";
        /// <summary>The tag of what the channels answer (`mush-comsys`).</summary>
        private const string ChannelTag = "channel";
        /// <summary>A page comes as a line of its own, and beside it as a notice for clients that show one elsewhere.</summary>
        public const string PageCategory = "page";

        public readonly LogSource Source;
        public readonly LogSide Side;
        /// <summary>What the frame adds to its type: the kind of a speech, the channel, a tag or a category. Never null.</summary>
        public readonly string Topic;
        /// <summary>Who speaks or writes, as plain text, or nothing.</summary>
        public readonly string Speaker;
        /// <summary>The words alone, without marks. The frame of a fight finds its line by them.</summary>
        public readonly string Plain;
        /// <summary>The line as the log draws it, without the time.</summary>
        public readonly string Markup;
        /// <summary>When the server sent it, by its own clock. 0 is now, and below that nobody knows.</summary>
        public readonly long AtMs;
        /// <summary>The number of its frame when somebody speaks in it, or 0. The server gives older speech by the number.</summary>
        public readonly ulong Seq;
        /// <summary>The ways out of a room, or null.</summary>
        public readonly IReadOnlyList<MushExitRef> Exits;

        private TacSimLogLine(LogSource source, string topic, string speaker, string plain, string markup, long atMs = 0, LogSide side = LogSide.None, ulong seq = 0, IReadOnlyList<MushExitRef> exits = null)
        {
            Source = source;
            Side = side;
            Topic = topic ?? string.Empty;
            Speaker = speaker ?? string.Empty;
            Plain = plain ?? string.Empty;
            Markup = markup ?? string.Empty;
            AtMs = atMs;
            Seq = seq;
            Exits = exits;
        }

        public ChatLogTab Tab => Source switch
        {
            LogSource.Room or LogSource.Way or LogSource.QuestWay or LogSource.Speech or LogSource.Weather => ChatLogTab.Local,
            LogSource.Page or LogSource.Ooc or LogSource.Channel or LogSource.Mail => ChatLogTab.Comms,
            LogSource.Fight or LogSource.Cockpit => ChatLogTab.Combat,
            LogSource.System when Topic is ChannelTag or TacSimTypedLine.Page => ChatLogTab.Comms,
            LogSource.System when Topic == TacSimTypedLine.Whisper => ChatLogTab.Local,
            _ => ChatLogTab.System,
        };

        // ---- What the server sends ----------------------------------------------------------------------------

        /// <param name="words">Marked up and escaped, as in every line below.</param>
        public static TacSimLogLine Narrative(string kind, string speaker, string plain, string words, long atMs = 0)
        {
            kind = (kind ?? string.Empty).ToLowerInvariant();
            string name = MushProtocol.EscapeUnityRichText(speaker);
            return kind switch
            {
                "page" => new TacSimLogLine(LogSource.Page, kind, speaker, plain, MushProtocol.NarrativeLine(kind, Cyan(name), words), atMs),
                "ooc" => new TacSimLogLine(LogSource.Ooc, kind, speaker, plain, $"{Cyan("OOC")} {MushProtocol.NarrativeLine("say", name, words)}", atMs),
                _ => new TacSimLogLine(LogSource.Speech, kind, speaker, plain, MushProtocol.NarrativeLine(kind, name, words), atMs),
            };
        }

        public static TacSimLogLine OnChannel(string channel, string kind, string speaker, string plain, string words, long atMs = 0)
        {
            string name = MushProtocol.EscapeUnityRichText(speaker);
            // Who says something on a channel is named with a colon, as in the other clients.
            string said = kind is "pose" or "semi_pose" or "emit" or "spoof" || name.Length == 0
                ? MushProtocol.NarrativeLine(kind is "pose" or "semi_pose" ? kind : "emit", name, words)
                : $"<b>{name}</b>: {words}";
            return new TacSimLogLine(LogSource.Channel, channel, speaker, plain, $"{Cyan($"<b>{MushProtocol.EscapeUnityRichText(channel)}</b>")} {said}", atMs);
        }

        /// <param name="tag">
        /// The tag of the first part that the game itself wrote. The server's word that a page or a whisper of the player went out
        /// has the kind of that line here, so that both halves of a talk stand in one tab.
        /// </param>
        public static TacSimLogLine OfServer(string tag, string plain, string words, long atMs = 0) =>
            new TacSimLogLine(tag is ArenaTag or MushProtocol.ArenaNoticeTag or TacticsTag ? LogSource.Fight : LogSource.System, tag, null, plain, words, atMs);

        public static TacSimLogLine Notice(string category, string severity, string plain, string words, long atMs = 0) =>
            new TacSimLogLine(LogSource.Notice, category, null, plain,
                $"{(severity == "urgent" ? $"<color={RedHex}><b>Notice</b></color>" : Label("Notice"))} {words}", atMs);

        /// <summary>A letter has come. Older servers name neither the sender nor the subject.</summary>
        public static TacSimLogLine Mail(string from, string subject, int unread, long atMs = 0)
        {
            string many = unread == 1 ? "1 unread letter" : $"{unread} unread letters";
            string rest = !string.IsNullOrEmpty(from) ? $": {subject}{(unread > 0 ? $" ({many})" : string.Empty)}"
                : unread > 0 ? $": {many}." : ": a new letter.";
            string who = string.IsNullOrEmpty(from) ? string.Empty : " from ";
            return new TacSimLogLine(LogSource.Mail, null, from, $"Mail{who}{from}{rest}",
                $"{Cyan("<b>Mail</b>")}{who}{(who.Length > 0 ? $"<b>{MushProtocol.EscapeUnityRichText(from)}</b>" : string.Empty)}{MushProtocol.EscapeUnityRichText(rest)}", atMs);
        }

        public static TacSimLogLine OfWeather(string zone, string plain, string words, long atMs = 0) =>
            new TacSimLogLine(LogSource.Weather, zone, null, plain, words, atMs);

        public static TacSimLogLine OfRoom(string name, string plain, string words, long atMs = 0, IReadOnlyList<MushExitRef> exits = null) =>
            new TacSimLogLine(LogSource.Room, name, null, plain,
                $"{Cyan($"<b>{MushProtocol.EscapeUnityRichText(name)}</b>")} <color={BodyHex}>{words}</color>", atMs, exits: exits);

        // ---- What the client writes ---------------------------------------------------------------------------

        public static TacSimLogLine Sent(string command) =>
            new TacSimLogLine(LogSource.Command, null, null, command, Cyan($"> {MushProtocol.EscapeUnityRichText(command)}"));

        /// <param name="about">The word in front of the line, or nothing when the sentence says enough.</param>
        public static TacSimLogLine Note(string about, string words) => Own(LogSource.Note, about, words);

        public static TacSimLogLine OnTheWay(string words, bool forQuest = false) =>
            forQuest ? Own(LogSource.QuestWay, "Quest", words) : Own(LogSource.Way, null, words);

        public static TacSimLogLine AtTheControls(string about, string words) => Own(LogSource.Cockpit, about, words);

        private static TacSimLogLine Own(LogSource source, string about, string words) =>
            new TacSimLogLine(source, about, null, null,
                string.IsNullOrEmpty(about) ? words
                : source == LogSource.QuestWay ? $"<color={AmberHex}><b>{about}</b></color> {words}" : $"{Label(about)} {words}");

        // ---- The look -----------------------------------------------------------------------------------------

        /// <summary>The same line of a fight, now that its frame has said who was hit.</summary>
        public TacSimLogLine On(LogSide side) => side == LogSide.None ? this
            : new TacSimLogLine(Source, Topic, Speaker, Plain,
                $"<color={(side == LogSide.Incoming ? RedHex : CyanHex)}><b>{side}</b></color> {Markup}", AtMs, side, Seq, Exits);

        /// <summary>An older line that was fetched. It is a shade quieter than what comes in now.</summary>
        public TacSimLogLine Older() => new TacSimLogLine(Source, Topic, Speaker, Plain, $"<color={SecondaryHex}>{Markup}</color>", AtMs, Side, Seq, Exits);

        /// <summary>The same line with the number of its frame.</summary>
        public TacSimLogLine Numbered(ulong seq) => new TacSimLogLine(Source, Topic, Speaker, Plain, Markup, AtMs, Side, seq, Exits);

        /// <summary>
        /// A line without a time gets the present one, when the log takes it in. The log is drawn again later, and would then give
        /// it another.
        /// </summary>
        public TacSimLogLine Dated() => AtMs != 0 ? this
            : new TacSimLogLine(Source, Topic, Speaker, Plain, Markup, new DateTimeOffset(Time.Now).ToUnixTimeMilliseconds(), Side, Seq, Exits);

        /// <summary>The time in the column beside the line, by the clock of the player, or nothing for a line that has none.</summary>
        public string Clock => AtMs <= 0 ? string.Empty
            : DateTimeOffset.FromUnixTimeMilliseconds(AtMs).ToLocalTime().ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture);

        /// <summary>Whose hit an event is, by its kind in the frame of the cockpit (`tacsim::arena::perception::NoticeKind`).</summary>
        public static LogSide SideOf(string noticeKind) => noticeKind switch
        {
            "hit" or "miss" or "kill" or "target_section_lost" or "slot_fired" => LogSide.Outgoing,
            "struck" or "struck_spent" or "section_lost" or "destroyed" or "disabled" => LogSide.Incoming,
            _ => LogSide.None,
        };

        private static string Cyan(string words) => string.IsNullOrEmpty(words) ? string.Empty : $"<color={CyanHex}>{words}</color>";

        private static string Label(string word) => $"<color={SecondaryHex}><b>{word}</b></color>";
    }
}
