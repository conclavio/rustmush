using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using TacSim.Core;

namespace TacSim.Net
{
    public sealed class MushObjRef
    {
        public string Id;
        public string Name;
    }

    public sealed class MushExitRef
    {
        public string Name;
        public List<string> Aliases = new List<string>();
    }

    public sealed class AtlasRoomAmbient
    {
        public string Pack;
        public string Entry;
        public string NeighborhoodPack;
        public string NeighborhoodEntry;
        public string SiteEntry;
        public string Surface;
        public List<string> Details = new List<string>();
    }

    public sealed class TacSimDockedHullRef
    {
        public string Id;
        public string Name;
        public string Mark;
        public string Unit;
    }

    public sealed class TacSimStowageAmbient
    {
        public long CargoKg;
        public long CargoLimitKg;
        public long CargoL;
        public long CargoLimitL;
        public long TankKg;
        public long TankLimitKg;
        public long StoresDays;
        public long StoresLimitDays;
    }

    public sealed class TacSimSimulatorSlot
    {
        public string Team;
        public int Index;
        public string PilotId;
        public string PilotName;
        public string Unit;
        public bool Seated;
    }

    public sealed class TacSimTournamentRow
    {
        public int Rank;
        public string PilotName;
        public string HullName;
        public string ShipClass;
        public int Score;
        public string Medal;
        public long ElapsedMs;
        public string Outcome;
        public string Digest;
        public int RelayDelaySeconds;
    }

    public sealed class TacSimTournamentDrill
    {
        public string Id;
        public string Title;
        public string Summary;
        public string Mode;
        public string PlayerUnit;
        public int EnemyCount;
        public int TargetSeconds;
        public int MyBestScore;
        public int MyBestRank;
        public string MyBestMedal;
        public List<TacSimTournamentRow> Leaderboard = new List<TacSimTournamentRow>();
    }

    public sealed class TacSimShipSimDebrief
    {
        public ulong MatchId;
        public string DrillId;
        public string DrillTitle;
        public string Outcome;
        public int Score;
        public string Medal;
        public string NextMedal;
        public int NextMedalScore;
        public long ElapsedMs;
        public int Kills;
        public int Hits;
        public int Shots;
        public int IntegrityPct;
        public int Rank;
        public bool IsNewPb;
        public int PreviousBestScore;
        public string Digest;
        public int RelayDelaySeconds;
        public string NextDrillId;
        public string NextDrillTitle;
        public long FinishedAtSeconds;

        public int AccuracyPct => Shots > 0 ? Math.Min(100, Math.Max(0, World.TacSimTradeAndShipState.RoundHalfUpInt(Hits * 100.0 / Shots))) : 0;

        public static TacSimShipSimDebrief TryParse(JsonNode node)
        {
            if (node == null || !node.IsObject) return null;
            string drillId = node.Str("drill_id", string.Empty);
            if (string.IsNullOrEmpty(drillId)) return null;
            long rawMatchId = node.Long("match_id", 0);
            return new TacSimShipSimDebrief
            {
                MatchId = rawMatchId > 0 ? (ulong)rawMatchId : 0UL,
                DrillId = drillId,
                DrillTitle = node.Str("drill_title", drillId),
                Outcome = node.Str("outcome", "complete"),
                Score = node.Int("score", 0),
                Medal = node["medal"].IsNull ? string.Empty : node.Str("medal", string.Empty),
                NextMedal = node["next_medal"].IsNull ? string.Empty : node.Str("next_medal", string.Empty),
                NextMedalScore = node["next_medal_score"].IsNull ? 0 : node.Int("next_medal_score", 0),
                ElapsedMs = node.Long("elapsed_ms", 0),
                Kills = node.Int("kills", 0),
                Hits = node.Int("hits", 0),
                Shots = node.Int("shots", 0),
                IntegrityPct = node.Int("integrity_pct", 0),
                Rank = node.Int("rank", 0),
                IsNewPb = node.Bool("is_new_pb", false),
                PreviousBestScore = node.Int("previous_best_score", 0),
                Digest = node.Str("digest", string.Empty),
                RelayDelaySeconds = node.Int("relay_delay_s", 0),
                NextDrillId = node.Str("next_drill_id", string.Empty),
                NextDrillTitle = node.Str("next_drill_title", string.Empty),
                FinishedAtSeconds = node.Long("finished_at_s", 0)
            };
        }
    }

    public sealed class TacSimRoomAmbient
    {
        public string Mode; // "interior" | "berth_gallery" | "simulator"
        public string HullId;
        public string HullName;
        public string Mark;
        public string Unit;
        public string ClassWord;
        public string RoomTemplateId; // "airlock" | "passage" | "bridge" | "crew" | "hold" | "engineering" | "bay"
        public bool Docked;
        public bool SettledPad;
        /// <summary>By slot, and null when the room does not say: only who commands the ship is told.</summary>
        public List<(int Slot, string State)> Rigs;
        public string Port;
        public string PortEntry;
        public int DockedCount;
        public string OwnHull;
        public string OwnHullName;
        public bool OwnHullDockedHere;
        public TacSimStowageAmbient Stowage;
        public TacSimStowageAmbient OwnStowage;
        public List<TacSimDockedHullRef> DockedHulls = new List<TacSimDockedHullRef>();

        // Onboard Ship Engineering Simulator Bay ambient (`mode == "interior"`, `room == "engineering"`)
        public bool HasShipSim;
        public string ShipSimRigName;
        public int ShipSimMaxPods;
        public int ShipSimRelayDelaySeconds;
        public TacSimShipSimDebrief ShipSimLastDebrief;

        // OOC Simulator Centre structured ambient (`mode == "simulator"`)
        public string SimRoom;       // "lobby" | "red" | "blue"
        public bool SimInPod;
        public string SimMatchState; // "idle" | "selection" | "boarding" | "running" | ...
        public int SimAiFill;
        public string SimMyTeam;     // "red" | "blue" | ""
        public int SimMySlot;
        public string SimMyUnit;
        public List<TacSimSimulatorSlot> SimSlots = new List<TacSimSimulatorSlot>();
    }

    public sealed class IcTimeAmbient
    {
        public long Unix;
        public int Hour;
        public int Minute;
        public string Season;
        public string TimeOfDay;
    }

    public sealed class MushSceneAmbient
    {
        public long Id;
        public string Title = string.Empty;
        public string Kind = string.Empty;
        public string Mode = string.Empty;
        public string Status = string.Empty;
        public int Round;
        public int Turn;
        public MushObjRef CurrentActor;
    }

    public sealed class MushNpcQuestMarker
    {
        public string NpcId = string.Empty;
        public string NpcName = string.Empty;
        public string Marker = string.Empty; // "turn_in" | "available" | "in_progress" | "passenger" | "crew_hire"
        public string Symbol = string.Empty; // "!" | "?" | "$" | "#"
        public string QuestKey = string.Empty;
        public string QuestTitle = string.Empty;
        public string Category = string.Empty;
        public int QuestCount = 1;
        /// <summary>What the mark leads to. The server made the mark from this command's own check.</summary>
        public string Command = string.Empty;

        public bool IsQuestMarker =>
            string.Equals(Marker, "turn_in", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Marker, "available", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(Marker, "in_progress", StringComparison.OrdinalIgnoreCase);

        public bool IsPassenger => string.Equals(Marker, "passenger", StringComparison.OrdinalIgnoreCase);
    }

    public sealed class MushQuestCheckpoint
    {
        public string Id = string.Empty;
        public string Title = string.Empty;
        public string Instructions = string.Empty;
        public string RoomEntry = string.Empty;
        public string RoomName = string.Empty;
        public bool Checked;
        public bool LiveReady;
        public string DetailText = string.Empty;
        /// <summary>What meets it, or null of a server that does not say.</summary>
        public MushQuestObjective Objective;
        /// <summary>The other rooms where this step can be done as well as in <see cref="RoomEntry"/>.</summary>
        public List<string> AlsoRooms = new List<string>();
        /// <summary>What the server counts of it, or null: it counts nothing here, or the server does not say.</summary>
        public MushQuestProgress Progress;
        /// <summary>Of a purchase: a run of the same quest still wants these goods from the same port. What is bought without the ship counts for the purchase, and never for the run.</summary>
        public bool IsForRun;
    }

    /// <summary>How far a step is that counts something.</summary>
    public sealed class MushQuestProgress
    {
        public int Have;
        public int Need;
        /// <summary>What is on its way: a trade that is agreed and not settled, or runs that are ordered and not collected.</summary>
        public int Pending;
        /// <summary>Of a trade `buy` or `sell`. Of the works `order`, `supply`, `working` or `collect`. Else empty.</summary>
        public string Stage = string.Empty;

        /// <summary>What the player has still to do.</summary>
        public int Left => Math.Max(0, Need - Have - Pending);
    }

    /// <summary>What meets a step: its kind, and what that kind goes by.</summary>
    public sealed class MushQuestObjective
    {
        public string Kind = string.Empty;
        public string Commodity = string.Empty;
        public int Quantity;
        /// <summary>Of a trade: the port where the goods are bought.</summary>
        public string Origin = string.Empty;
        /// <summary>The port where the goods are sold, or empty when nothing is.</summary>
        public string SalePort = string.Empty;
        /// <summary>Of a survey: `scan` or `sound`.</summary>
        public string Mode = string.Empty;
        /// <summary>Of an order at the works: at which port, of what, and how often.</summary>
        public string Market = string.Empty;
        public string Recipe = string.Empty;
        public int Runs;
    }

    public sealed class MushActiveQuest
    {
        public string Key = string.Empty;
        public string Title = string.Empty;
        public string Category = string.Empty;
        public string Introduction = string.Empty;
        public string RewardSummary = string.Empty;
        public string GiverId = string.Empty;
        public string GiverName = string.Empty;
        public string TurnInId = string.Empty;
        public string TurnInName = string.Empty;
        public bool TurnInHere;
        public bool AllowRestart;
        public bool ReadyToFinish;
        public string NextStep = string.Empty;
        public string NextInstructions = string.Empty;
        public string NextRoomEntry = string.Empty;
        public string NextRoomName = string.Empty;
        public bool NextObjectiveReady;
        public bool CanCheckNow;
        public bool CanFinishNow;
        /// <summary>Not sent with the quest: the journal copies it from `tv.status`.</summary>
        public bool RigOut;
        public string CheckCmd = string.Empty;
        public string FinishCmd = string.Empty;
        public string AbandonCmd = string.Empty;
        public List<MushQuestCheckpoint> Checkpoints = new List<MushQuestCheckpoint>();
    }

    public sealed class MushAvailableQuest
    {
        public string Key = string.Empty;
        public string Title = string.Empty;
        public string Category = string.Empty;
        public string Introduction = string.Empty;
        public string RewardSummary = string.Empty;
        public string GiverId = string.Empty;
        public string GiverName = string.Empty;
        public string TurnInId = string.Empty;
        public string TurnInName = string.Empty;
        public bool AllowRestart;
        public string AcceptCmd = string.Empty;
        public string DeclineCmd = string.Empty;
        public List<MushQuestCheckpoint> Checkpoints = new List<MushQuestCheckpoint>();
    }

    public sealed class MushCompletedQuest
    {
        public string Key = string.Empty;
        public string Title = string.Empty;
        public string Category = string.Empty;
        public string GiverName = string.Empty;
        public string TurnInName = string.Empty;
        public string Completion = string.Empty;
        public string RewardSummary = string.Empty;
        public long CompletedAtUtc;
    }

    public sealed class MushQuestsPanel
    {
        public int Schema = 1;
        public string RoomId = string.Empty;
        public string RoomName = string.Empty;
        public List<MushActiveQuest> Active = new List<MushActiveQuest>();
        public List<MushAvailableQuest> Available = new List<MushAvailableQuest>();
        public List<MushCompletedQuest> Completed = new List<MushCompletedQuest>();
    }

    public sealed class MushRoomView
    {
        public string Id;
        public string Name;
        public string Desc;
        public string RichDesc;
        public List<MushObjRef> Contents = new List<MushObjRef>();
        public List<MushExitRef> Exits = new List<MushExitRef>();
        public MushObjRef Zone;
        public AtlasRoomAmbient Atlas;
        public TacSimRoomAmbient TacSim;
        public IcTimeAmbient IcTime;
        public MushSceneAmbient Scene;
        public HashSet<string> NpcIds = new HashSet<string>(StringComparer.Ordinal);
        public HashSet<string> DormantNpcIds = new HashSet<string>(StringComparer.Ordinal);
        public HashSet<string> PlayerIds = new HashSet<string>(StringComparer.Ordinal);
        public HashSet<string> ThingIds = new HashSet<string>(StringComparer.Ordinal);
        public string WeatherLine;
        public JsonNode RawAmbient;
        /// <summary>The saved looks by player, on a row of the next rooms alone. A player who is missing has none.</summary>
        public Dictionary<string, string> Looks;
    }

    public sealed class MushNarrativeEvent
    {
        public string Kind; // "say", "pose", "semi_pose", "emit", "page", "ooc", "whisper"
        public MushObjRef Actor;
        public string Text;
        public string RichMarkup;
    }

    public sealed class MushChannelEvent
    {
        public string Channel;
        public MushObjRef Actor;
        public string Title;
        public string Kind;
        public string Text;
        public string RichMarkup;
    }

    public sealed class MushComposingEvent
    {
        public MushObjRef Actor;
        public bool Active;
    }

    public sealed class MushWhoEntry
    {
        public string Name = string.Empty;
        public string Alias = string.Empty;
        public int IdleSeconds;
        public int ConnSeconds;
        public string Doing = string.Empty;
    }

    public sealed class MushRequestOption
    {
        public string Key;
        public string Label;
    }

    /// <summary>A question that the game asks (`mush_proto::Event::Request`).</summary>
    public sealed class MushServerRequest
    {
        /// <summary>The kinds. There is no other.</summary>
        public const string Confirm = "confirm", Choice = "choice", Target = "target", Text = "text";

        public string Epoch;
        public ulong Id;
        public string Kind;
        /// <summary>The words marked up for a rich text, and the same without marks. A `<` stays as it was written in the second.</summary>
        public string Prompt, PlainPrompt = string.Empty;
        /// <summary>When the game goes on without an answer, in milliseconds since 1970, or 0.</summary>
        public long DeadlineMs;
        public List<MushRequestOption> Options = new List<MushRequestOption>();
    }

    public sealed class MushEnvelope
    {
        public ulong Seq;
        public long TimestampMs;
        public string EventType;
        public JsonNode Data;
        internal bool PongAlreadySent;
    }

    public enum ViewCursorDisposition
    {
        ApplySnapshot,
        ApplyDelta,
        IgnoreDuplicateOrStale,
        NeedsResubscribe
    }

    public sealed class ViewStreamCursor
    {
        public string Generation = string.Empty;
        public ulong LastSequence;
        public bool HasSnapshot;
        public int SchemaVersion;
        public bool HasSchemaVersion;
    }

    public static class MushProtocol
    {
        public static MushEnvelope ParseEnvelope(string rawJson)
        {
            var root = JsonNode.Parse(rawJson);
            if (!root.IsObject) return null;

            string eventType = root.Str("t", string.Empty);
            JsonNode eventData = root["d"];
            if (string.IsNullOrEmpty(eventType))
            {
                var ev = root["e"];
                if (!ev.IsObject) return null;
                eventType = ev.Str("t", string.Empty);
                eventData = ev["d"];
                if (string.IsNullOrEmpty(eventType)) return null;
            }

            return new MushEnvelope
            {
                Seq = root.ULong("seq", 0),
                TimestampMs = root.Long("ts", 0),
                EventType = eventType,
                Data = eventData
            };
        }

        public static string FlattenRichText(JsonNode node)
        {
            if (node == null || node.IsNull) return string.Empty;
            if (node.Kind == JsonKind.String) return node.AsString(string.Empty);

            JsonNode spansNode = node.IsArray ? node : node["spans"];
            var arr = spansNode.AsArray();
            if (arr == null || arr.Count == 0)
                return node.Str("text", string.Empty);

            var sb = new StringBuilder(64);
            for (int i = 0; i < arr.Count; i++)
            {
                var sp = arr[i];
                if (sp.Kind == JsonKind.String)
                    sb.Append(sp.AsString(string.Empty));
                else if (sp.IsObject)
                    sb.Append(sp.Str("text", string.Empty));
            }
            return sb.ToString();
        }

        /// <summary>
        /// The tag the server puts on words another person wrote (`mush_proto::PLAYER_TEXT_TAG`).
        /// </summary>
        public const string PlayerTextTag = "player_text";

        /// <summary>The tag on a command that the game offers inside a line (`mush_proto::OFFER_TAG`).</summary>
        private const string OfferTag = "offer";

        /// <summary>The commands that the game offers inside this line, in their order, such as the one that is asked for once more. Each is whole.</summary>
        internal static List<string> OfferedCommands(JsonNode richText) =>
            richText?.AsArray()?.Where(span => span.IsObject && span.Str("tag", string.Empty) == OfferTag).Select(span => span.Str("text", string.Empty).Trim()).Where(command => command.Length > 0).ToList() ?? new List<string>();

        /// <summary>Whether another person wrote a part of this line. Their words are shown, and nothing is read from them.</summary>
        public static bool HasPlayerText(JsonNode richText) => HasTag(richText, PlayerTextTag);

        /// <summary>
        /// The tag on the line that says a notice of the arena's next frame (`tacsim::arena_bridge::NOTICE_SENTENCE_TAG`). The
        /// log shows that line, so the frame's own copy of the sentence stays out of it.
        /// </summary>
        public const string ArenaNoticeTag = "arena-notice";

        public static bool IsArenaNotice(JsonNode richText) => HasTag(richText, ArenaNoticeTag);

        /// <summary>The tag of a system line: that of its first part which the game wrote. Every command and every feed of the server has its own.</summary>
        public static string SystemTag(JsonNode richText) =>
            richText?.AsArray()?.Where(span => span.IsObject).Select(span => span.Str("tag", string.Empty))
                .FirstOrDefault(tag => tag.Length > 0 && tag != PlayerTextTag && tag != OfferTag) ?? string.Empty;

        /// <summary>
        /// The reader's own words, when the line has them between two parts of the game, and else null. So the server repeats a page
        /// and a whisper to the one who sent it (`mush-core::commands::speech::echo`).
        /// </summary>
        public static string RepeatedOwnWords(JsonNode richText, string selfId)
        {
            var spans = richText?.AsArray();
            return spans != null && spans.Count == 3 && !string.IsNullOrEmpty(selfId) &&
                spans[0].Str("tag", string.Empty) == "system" && spans[2].Str("tag", string.Empty) == "system" &&
                spans[1].Str("tag", string.Empty) == PlayerTextTag && spans[1]["author"].Str("id", string.Empty) == selfId
                ? spans[1].Str("text", null) : null;
        }

        private static bool HasTag(JsonNode richText, string tag)
        {
            var spans = richText?.AsArray();
            return spans != null && spans.Exists(span => span.IsObject && span.Str("tag", string.Empty) == tag);
        }

        /// <summary>
        /// Renders mush-proto RichText spans (Span.tag, Style.fg/bold/italic, and CommandLink)
        /// into safe Unity uGUI/TMP rich-text markup while escaping literal angle brackets.
        /// </summary>
        public static string RenderRichTextToUnityMarkup(JsonNode node)
        {
            if (node == null || node.IsNull) return string.Empty;
            if (node.Kind == JsonKind.String) return EscapeUnityRichText(node.AsString(string.Empty));

            JsonNode spansNode = node.IsArray ? node : node["spans"];
            var arr = spansNode.AsArray();
            if (arr == null || arr.Count == 0)
                return EscapeUnityRichText(node.Str("text", string.Empty));

            var sb = new StringBuilder(128);
            for (int i = 0; i < arr.Count; i++)
            {
                var sp = arr[i];
                if (sp.Kind == JsonKind.String)
                {
                    sb.Append(EscapeUnityRichText(sp.AsString(string.Empty)));
                    continue;
                }
                if (!sp.IsObject) continue;

                string rawText = sp.Str("text", string.Empty);
                if (string.IsNullOrEmpty(rawText)) continue;
                string escaped = EscapeUnityRichText(rawText);

                string tag = sp.Str("tag", string.Empty);
                var style = sp["style"];
                var link = sp["link"];

                bool bold = style.IsObject && style.Bool("bold", false);
                bool italic = style.IsObject && (style.Bool("italic", false) || style.Bool("underline", false));
                string hexColor = ResolveSpanHexColor(tag, style, link);

                if (link.IsObject)
                {
                    bold = true;
                    escaped = $"[{escaped}]";
                }

                // Emit only tags supported by both legacy uGUI UnityEngine.UI.Text and TextMeshPro (<b>, <i>, <color>).
                if (!string.IsNullOrEmpty(hexColor)) sb.Append("<color=").Append(hexColor).Append('>');
                if (bold) sb.Append("<b>");
                if (italic) sb.Append("<i>");

                sb.Append(escaped);

                if (italic) sb.Append("</i>");
                if (bold) sb.Append("</b>");
                if (!string.IsNullOrEmpty(hexColor)) sb.Append("</color>");
            }
            return sb.ToString();
        }

        public static string EscapeUnityRichText(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return string.Empty;
            if (raw.IndexOf('<') < 0 && raw.IndexOf('>') < 0) return raw;
            return raw.Replace("<", "‹").Replace(">", "›");
        }

        private static string ResolveSpanHexColor(string semanticTag, JsonNode style, JsonNode link)
        {
            if (style != null && style.IsObject)
            {
                var fg = style["fg"];
                string explicitHex = ParseProtoColorHex(fg);
                if (!string.IsNullOrEmpty(explicitHex))
                    return explicitHex;
            }

            if (link != null && link.IsObject)
                return "#66EECC";

            if (!string.IsNullOrEmpty(semanticTag))
            {
                switch (semanticTag.ToLowerInvariant())
                {
                    case "actor":
                    case "player":
                    case "speaker":
                        return "#88DDFF";
                    case "exit":
                        return "#66EEBB";
                    case "object":
                    case "item":
                        return "#FFDD88";
                    case "alert":
                    case "error":
                    case "danger":
                        return "#FF7766";
                    case "muted":
                    case "dim":
                        return "#8899AA";
                }
            }
            return null;
        }

        private static readonly string[] Ansi16Palette =
        {
            "#556677", // 0: black (legible on dark terminal)
            "#CC4444", // 1: red
            "#44BB77", // 2: green
            "#DDBB44", // 3: yellow
            "#4488DD", // 4: blue
            "#CC66CC", // 5: magenta
            "#44BBBB", // 6: cyan
            "#CCCCCC", // 7: white
            "#8899AA", // 8: bright black
            "#FF6655", // 9: bright red
            "#66EE99", // 10: bright green
            "#FFDD66", // 11: bright yellow
            "#66AAFF", // 12: bright blue
            "#EE88FF", // 13: bright magenta
            "#66EEFF", // 14: bright cyan
            "#F2F6FA"  // 15: bright white
        };

        private static bool IsValidHexColor(string s)
        {
            if (string.IsNullOrEmpty(s) || s[0] != '#' || (s.Length != 7 && s.Length != 9))
                return false;
            for (int i = 1; i < s.Length; i++)
            {
                char c = s[i];
                bool isHex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!isHex) return false;
            }
            return true;
        }

        private static string Index256ToHex(int idx)
        {
            int c = Math.Clamp(idx, 0, 255);
            if (c < 16)
                return Ansi16Palette[c];
            if (c < 232)
            {
                int n = c - 16;
                int[] levels = { 0, 95, 135, 175, 215, 255 };
                int r = levels[(n / 36) % 6];
                int g = levels[(n / 6) % 6];
                int b = levels[n % 6];
                return string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", r, g, b);
            }
            int gray = 8 + (c - 232) * 10;
            return string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", gray, gray, gray);
        }

        private static string ParseProtoColorHex(JsonNode fg)
        {
            if (fg == null || fg.IsNull) return null;
            if (fg.Kind == JsonKind.String)
            {
                string s = fg.AsString(string.Empty).Trim();
                if (IsValidHexColor(s))
                    return s;
                switch (s.ToLowerInvariant())
                {
                    case "red": case "bright_red": return "#FF6655";
                    case "green": case "bright_green": return "#66EE99";
                    case "yellow": case "bright_yellow": return "#FFDD66";
                    case "blue": case "bright_blue": return "#66AAFF";
                    case "magenta": case "bright_magenta": return "#EE88FF";
                    case "cyan": case "bright_cyan": return "#66EEFF";
                    case "white": case "bright_white": return "#F2F6FA";
                    case "black": case "bright_black": return "#8899AA";
                }
            }
            else if (fg.IsObject)
            {
                if (fg.ContainsKey("ansi") && !fg["ansi"].IsNull)
                {
                    int idx = Math.Clamp(fg.Int("ansi", 7), 0, 15);
                    return Ansi16Palette[idx];
                }
                if (fg.ContainsKey("idx256") && !fg["idx256"].IsNull)
                {
                    return Index256ToHex(fg.Int("idx256", 7));
                }
                var rgb = fg["rgb"].AsArray();
                if (rgb != null && rgb.Count >= 3)
                {
                    int r = Math.Clamp(rgb[0].AsInt(255), 0, 255);
                    int g = Math.Clamp(rgb[1].AsInt(255), 0, 255);
                    int b = Math.Clamp(rgb[2].AsInt(255), 0, 255);
                    return string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", r, g, b);
                }
                if (fg.ContainsKey("r") && fg.ContainsKey("g") && fg.ContainsKey("b"))
                {
                    int r = Math.Clamp(fg.Int("r", 255), 0, 255);
                    int g = Math.Clamp(fg.Int("g", 255), 0, 255);
                    int b = Math.Clamp(fg.Int("b", 255), 0, 255);
                    return string.Format(CultureInfo.InvariantCulture, "#{0:X2}{1:X2}{2:X2}", r, g, b);
                }
            }
            return null;
        }

        public static ViewCursorDisposition EvaluateViewCursor(ViewStreamCursor cursor, JsonNode viewFrame)
        {
            if (cursor == null || viewFrame == null || !viewFrame.IsObject)
                return ViewCursorDisposition.IgnoreDuplicateOrStale;

            string gen = viewFrame.Str("generation", string.Empty);
            ulong seq = viewFrame.ContainsKey("sequence") && !viewFrame["sequence"].IsNull
                ? viewFrame.ULong("sequence", 0)
                : viewFrame.ULong("seq", 0);
            bool hasBaseSeq = (viewFrame.ContainsKey("base_sequence") && !viewFrame["base_sequence"].IsNull) ||
                              (viewFrame.ContainsKey("base") && !viewFrame["base"].IsNull);
            ulong baseSeq = viewFrame.ContainsKey("base_sequence") && !viewFrame["base_sequence"].IsNull
                ? viewFrame.ULong("base_sequence", 0)
                : viewFrame.ULong("base", 0);
            bool hasSchemaVer = viewFrame.ContainsKey("schema_version") && !viewFrame["schema_version"].IsNull;
            int schemaVer = hasSchemaVer ? viewFrame.Int("schema_version", 0) : 0;

            // Canonical Rust ViewEnvelope distinguishes deltas by base_sequence presence (no "kind" field).
            string explicitKind = viewFrame.Str("kind", string.Empty);
            bool isDelta = hasBaseSeq || string.Equals(explicitKind, "delta", StringComparison.OrdinalIgnoreCase);
            bool isSnapshot = !isDelta;

            if (isSnapshot)
            {
                bool schemaChanged = hasSchemaVer && cursor.HasSchemaVersion && schemaVer != cursor.SchemaVersion;
                if (!schemaChanged && cursor.HasSnapshot && !string.IsNullOrEmpty(gen) && gen == cursor.Generation && seq > 0 && seq <= cursor.LastSequence)
                    return ViewCursorDisposition.IgnoreDuplicateOrStale;

                cursor.Generation = gen;
                cursor.LastSequence = seq;
                cursor.HasSnapshot = true;
                if (hasSchemaVer)
                {
                    cursor.SchemaVersion = schemaVer;
                    cursor.HasSchemaVersion = true;
                }
                return ViewCursorDisposition.ApplySnapshot;
            }

            // Delta frame: requires matching generation, schema_version, and contiguous base_sequence == LastSequence
            if (!cursor.HasSnapshot)
                return ViewCursorDisposition.NeedsResubscribe;
            if (!string.IsNullOrEmpty(gen) && !string.IsNullOrEmpty(cursor.Generation) && gen != cursor.Generation)
                return ViewCursorDisposition.NeedsResubscribe;
            if (hasSchemaVer && cursor.HasSchemaVersion && schemaVer != cursor.SchemaVersion)
                return ViewCursorDisposition.NeedsResubscribe;
            if (seq > 0 && seq <= cursor.LastSequence)
                return ViewCursorDisposition.IgnoreDuplicateOrStale;
            if (hasBaseSeq && baseSeq != cursor.LastSequence)
                return ViewCursorDisposition.NeedsResubscribe;

            cursor.LastSequence = seq > 0 ? seq : cursor.LastSequence + 1;
            return ViewCursorDisposition.ApplyDelta;
        }

        public static MushObjRef ParseObjRef(JsonNode node)
        {
            if (node == null || !node.IsObject) return null;
            string id = node.Str("id", null);
            string name = node.Str("name", null);
            if (string.IsNullOrEmpty(id) && string.IsNullOrEmpty(name)) return null;
            return new MushObjRef { Id = id ?? string.Empty, Name = name ?? string.Empty };
        }

        private static TacSimStowageAmbient ParseStowageAmbient(JsonNode s)
        {
            if (s == null || !s.IsObject) return null;
            return new TacSimStowageAmbient
            {
                CargoKg = s.Long("cargo_kg", 0),
                CargoLimitKg = s.Long("cargo_limit_kg", 100000),
                CargoL = s.Long("cargo_l", 0),
                CargoLimitL = s.Long("cargo_limit_l", 120000),
                TankKg = s.Long("tank_kg", 0),
                TankLimitKg = s.Long("tank_limit_kg", 80000),
                StoresDays = s.Long("stores_days", 0),
                StoresLimitDays = s.Long("stores_limit_days", 120)
            };
        }

        public static MushRoomView ParseRoomView(JsonNode d)
        {
            if (d == null || !d.IsObject) return null;
            var rv = new MushRoomView
            {
                Id = d.Str("id", string.Empty),
                Name = d.Str("name", string.Empty),
                Desc = FlattenRichText(d["desc"]),
                RichDesc = RenderRichTextToUnityMarkup(d["desc"]),
                Zone = ParseObjRef(d["zone"]),
                RawAmbient = d["ambient"]
            };

            ReadContents(d["contents"], rv.Contents);

            var exitsArr = d["exits"].AsArray();
            if (exitsArr != null)
            {
                for (int i = 0; i < exitsArr.Count; i++)
                {
                    var ex = exitsArr[i];
                    if (!ex.IsObject) continue;
                    var exitRef = new MushExitRef { Name = ex.Str("name", string.Empty) };
                    var aliases = ex["aliases"].AsArray();
                    if (aliases != null)
                    {
                        for (int j = 0; j < aliases.Count; j++)
                        {
                            string al = aliases[j].AsString();
                            if (!string.IsNullOrEmpty(al)) exitRef.Aliases.Add(al);
                        }
                    }
                    rv.Exits.Add(exitRef);
                }
            }

            var amb = d["ambient"];
            if (amb.IsObject)
            {
                var atlas = amb["atlas"];
                if (atlas.IsObject)
                {
                    rv.Atlas = new AtlasRoomAmbient
                    {
                        Pack = atlas.Str("pack", string.Empty),
                        Entry = atlas.Str("entry", string.Empty),
                        NeighborhoodPack = atlas.Str("neighborhood_pack", string.Empty),
                        NeighborhoodEntry = atlas.Str("neighborhood_entry", string.Empty),
                        SiteEntry = atlas.Str("site_entry", string.Empty),
                        Surface = atlas.Str("surface", string.Empty)
                    };
                    var detArr = atlas["details"].AsArray();
                    if (detArr != null)
                    {
                        for (int i = 0; i < detArr.Count; i++)
                        {
                            string kw = detArr[i].AsString();
                            if (!string.IsNullOrEmpty(kw)) rv.Atlas.Details.Add(kw);
                        }
                    }
                }

                var tac = amb["tacsim"];
                if (tac.IsObject)
                {
                    string mode = tac.Str("mode", string.Empty);
                    var parsedTac = new TacSimRoomAmbient
                    {
                        Mode = mode,
                        HullId = tac.Str("hull_id", string.Empty),
                        HullName = tac.Str("hull_name", string.Empty),
                        Mark = tac.Str("mark", string.Empty),
                        Unit = tac.Str("unit", string.Empty),
                        ClassWord = tac.Str("class", string.Empty),
                        RoomTemplateId = mode == "simulator" ? string.Empty : tac.Str("room", string.Empty),
                        Docked = tac.Bool("docked", false),
                        SettledPad = tac.Bool("settled_pad", false),
                        Rigs = tac["rigs"].AsArray()?.ConvertAll(rig => (rig.Int("slot", 0), rig.Str("state", string.Empty))),
                        Port = tac.Str("port", string.Empty),
                        PortEntry = tac.Str("port_entry", string.Empty),
                        DockedCount = tac.Int("docked_count", 0),
                        OwnHull = tac.Str("own_hull", string.Empty),
                        OwnHullName = tac.Str("own_hull_name", string.Empty),
                        OwnHullDockedHere = tac.Bool("own_hull_docked_here", false),
                        Stowage = ParseStowageAmbient(tac["stowage"]),
                        OwnStowage = ParseStowageAmbient(tac["own_stowage"]),
                        HasShipSim = tac.Bool("has_ship_sim", false),
                        ShipSimRigName = tac.Str("rig_name", string.Empty),
                        ShipSimMaxPods = tac.Int("max_pods", 2),
                        ShipSimRelayDelaySeconds = tac.Int("relay_delay_s", 0),
                        ShipSimLastDebrief = TacSimShipSimDebrief.TryParse(tac["last_debrief"]),
                        SimRoom = mode == "simulator" ? tac.Str("room", string.Empty) : string.Empty,
                        SimInPod = tac.Bool("in_pod", false),
                        SimMatchState = tac.Str("match_state", string.Empty),
                        SimAiFill = tac.Int("ai_fill", 0),
                        SimMyTeam = tac.Str("my_team", string.Empty),
                        SimMySlot = tac.Int("my_slot", 0),
                        SimMyUnit = tac.Str("my_unit", string.Empty)
                    };

                    var hullsArr = tac["docked_hulls"].AsArray();
                    if (hullsArr != null)
                    {
                        for (int i = 0; i < hullsArr.Count; i++)
                        {
                            var h = hullsArr[i];
                            if (!h.IsObject) continue;
                            parsedTac.DockedHulls.Add(new TacSimDockedHullRef
                            {
                                Id = h.Str("id", string.Empty),
                                Name = h.Str("name", string.Empty),
                                Mark = h.Str("mark", string.Empty),
                                Unit = h.Str("unit", string.Empty)
                            });
                        }
                    }

                    var slotsArr = tac["slots"].AsArray();
                    if (slotsArr != null)
                    {
                        for (int i = 0; i < slotsArr.Count; i++)
                        {
                            var sl = slotsArr[i];
                            if (!sl.IsObject) continue;
                            parsedTac.SimSlots.Add(new TacSimSimulatorSlot
                            {
                                Team = sl.Str("team", "red"),
                                Index = sl.Int("index", 1),
                                PilotId = sl.Str("pilot", string.Empty),
                                PilotName = sl.Str("pilot_name", string.Empty),
                                Unit = sl.Str("unit", "line_tank"),
                                Seated = sl.Bool("seated", false)
                            });
                        }
                    }

                    rv.TacSim = parsedTac;
                }

                var ic = amb["ic_time"];
                if (ic.IsObject)
                {
                    rv.IcTime = new IcTimeAmbient
                    {
                        Unix = ic.Long("unix", 0),
                        Hour = ic.Int("hour", 0),
                        Minute = ic.Int("minute", 0),
                        Season = ic.Str("season", string.Empty),
                        TimeOfDay = ic.Str("time_of_day", string.Empty)
                    };
                }

                ReadOccupants(amb["occupants"], rv);
                ReadIdSet(amb["npcs"], rv.NpcIds);
                ReadIdSet(amb["dormant_npcs"], rv.DormantNpcIds);
                ReadIdSet(amb["players"], rv.PlayerIds);
                ReadIdSet(amb["things"], rv.ThingIds);

                var wx = amb["weather"];
                if (wx.IsObject)
                {
                    rv.WeatherLine = wx.Str("line", string.Empty);
                }

                var sc = amb["scene"];
                if (sc.IsObject && sc.ContainsKey("id"))
                {
                    rv.Scene = new MushSceneAmbient
                    {
                        Id = sc.Long("id", 0),
                        Title = sc.Str("title", string.Empty),
                        Kind = sc.Str("kind", string.Empty),
                        Mode = sc.Str("mode", string.Empty),
                        Status = sc.Str("status", "active"),
                        Round = sc.Int("round", 1),
                        Turn = sc.Int("turn", 0),
                        CurrentActor = ParseObjRef(sc["current_actor"])
                    };
                }
            }

            return rv;
        }

        private static void ReadContents(JsonNode node, List<MushObjRef> dest)
        {
            var arr = node.AsArray();
            if (arr == null) return;
            for (int i = 0; i < arr.Count; i++)
            {
                var o = ParseObjRef(arr[i]);
                if (o != null) dest.Add(o);
            }
        }

        private static void ReadOccupants(JsonNode occ, MushRoomView rv)
        {
            if (!occ.IsObject) return;
            ReadIdSet(occ["npcs"], rv.NpcIds);
            ReadIdSet(occ["dormant"], rv.DormantNpcIds);
            ReadIdSet(occ["players"], rv.PlayerIds);
            ReadIdSet(occ["things"], rv.ThingIds);
        }

        /// <summary>
        /// Puts the people of a `tacsim.people` frame into the view of their room. False when the frame has nothing
        /// for this room, as after a look at a room elsewhere.
        /// </summary>
        public static bool TryApplyPeople(JsonNode data, MushRoomView rv)
        {
            var rooms = data?["rooms"].AsArray();
            if (rooms == null || rv == null) return false;
            for (int i = 0; i < rooms.Count; i++)
            {
                var row = rooms[i];
                if (!row.IsObject || row.Str("room_id", string.Empty) != rv.Id) continue;
                rv.Contents.Clear();
                rv.NpcIds.Clear();
                rv.DormantNpcIds.Clear();
                rv.PlayerIds.Clear();
                rv.ThingIds.Clear();
                ReadContents(row["contents"], rv.Contents);
                ReadOccupants(row["occupants"], rv);
                return true;
            }
            return false;
        }

        /// <summary>
        /// The rooms beside the player's own in a `tacsim.people` frame, with whom the player sees there. These people
        /// are not present: nobody can talk to them. The place of a room is in `Atlas`, and aboard it has no pack.
        /// </summary>
        public static List<MushRoomView> ParseNextRooms(JsonNode data)
        {
            var rooms = new List<MushRoomView>();
            var arr = data?["next"].AsArray();
            if (arr == null) return rooms;
            for (int i = 0; i < arr.Count; i++)
            {
                var row = arr[i];
                if (!row.IsObject) continue;
                var room = new MushRoomView
                {
                    Id = row.Str("room_id", string.Empty),
                    Name = row.Str("name", string.Empty),
                    Atlas = new AtlasRoomAmbient { Pack = row.Str("pack", string.Empty), Entry = row.Str("entry", string.Empty) },
                    Looks = new Dictionary<string, string>(StringComparer.Ordinal)
                };
                ReadContents(row["contents"], room.Contents);
                ReadOccupants(row["occupants"], room);
                var looks = row["looks"].AsObject();
                if (looks != null)
                {
                    foreach (var kv in looks)
                        room.Looks[kv.Key] = kv.Value.AsString(string.Empty);
                }
                rooms.Add(room);
            }
            return rooms;
        }

        /// <summary>The room that the player has just left, as a row of the next rooms.</summary>
        public static MushRoomView AsNextRoom(MushRoomView view) => new MushRoomView
        {
            Id = view.Id,
            Name = view.Name,
            Atlas = string.IsNullOrEmpty(view.TacSim?.HullId) ? view.Atlas : new AtlasRoomAmbient { Entry = view.TacSim.RoomTemplateId },
            Contents = view.Contents,
            NpcIds = view.NpcIds,
            PlayerIds = view.PlayerIds
        };

        /// <summary>The `marks` of a `tacsim.marks` frame: who has something for the player in its `room_id`.</summary>
        public static List<MushNpcQuestMarker> ParseQuestMarkers(JsonNode arrNode)
        {
            var outList = new List<MushNpcQuestMarker>();
            var arr = arrNode.AsArray();
            if (arr == null) return outList;
            for (int i = 0; i < arr.Count; i++)
            {
                var o = arr[i];
                if (!o.IsObject) continue;
                string npcId = o.Str("npc_id", string.Empty);
                string npcName = o.Str("npc_name", string.Empty);
                string marker = o.Str("marker", string.Empty);
                if (string.IsNullOrEmpty(npcId) || string.IsNullOrEmpty(marker)) continue;
                if (marker != "turn_in" && marker != "available" && marker != "in_progress" &&
                    marker != "passenger" && marker != "crew_hire") continue;
                string sym = marker == "available"
                    ? "!"
                    : (marker == "passenger" ? "$" : (marker == "crew_hire" ? "#" : "?"));
                outList.Add(new MushNpcQuestMarker
                {
                    NpcId = npcId,
                    NpcName = npcName,
                    Marker = marker,
                    Symbol = sym,
                    QuestKey = o.Str("quest_key", string.Empty),
                    QuestTitle = o.Str("title", string.Empty),
                    Category = o.Str("category", "service"),
                    QuestCount = Math.Max(1, o.Int("count", 1)),
                    Command = o.Str("command", string.Empty)
                });
            }
            return outList;
        }

        private static List<MushQuestCheckpoint> ParseQuestCheckpoints(JsonNode arrNode)
        {
            var outList = new List<MushQuestCheckpoint>();
            var arr = arrNode.AsArray();
            if (arr == null) return outList;
            for (int i = 0; i < arr.Count; i++)
            {
                var o = arr[i];
                if (!o.IsObject) continue;
                outList.Add(new MushQuestCheckpoint
                {
                    Id = o.Str("id", string.Empty),
                    Title = o.Str("title", string.Empty),
                    Instructions = o.Str("instructions", string.Empty),
                    RoomEntry = o.Str("room_entry", string.Empty),
                    RoomName = o.Str("room_name", string.Empty),
                    Checked = o.Bool("checked", false),
                    LiveReady = o.Bool("live_ready", false),
                    DetailText = o.Str("detail_text", string.Empty),
                    Objective = !o["objective"].IsObject ? null : new MushQuestObjective
                    {
                        Kind = o["objective"].Str("kind", string.Empty),
                        Commodity = o["objective"].Str("commodity", string.Empty),
                        Quantity = o["objective"].Int("quantity", 0),
                        Origin = o["objective"].Str("origin", string.Empty),
                        SalePort = o["objective"].Str("kind", string.Empty) switch
                        {
                            "trade" => o["objective"].Str("destination", string.Empty),
                            "market_sale" => o["objective"].Str("market", string.Empty),
                            _ => string.Empty
                        },
                        Mode = o["objective"].Str("mode", string.Empty),
                        Market = o["objective"].Str("market", string.Empty),
                        Recipe = o["objective"].Str("recipe", string.Empty),
                        Runs = o["objective"].Int("runs", 0)
                    },
                    AlsoRooms = o["also_rooms"].AsArray()?.ConvertAll(room => room.AsString(string.Empty)) ?? new List<string>(),
                    Progress = !o["progress"].IsObject ? null : new MushQuestProgress
                    {
                        Have = o["progress"].Int("have", 0),
                        Need = o["progress"].Int("need", 0),
                        Pending = o["progress"].Int("pending", 0),
                        Stage = o["progress"].Str("stage", string.Empty)
                    }
                });
            }
            foreach (var step in outList)
                step.IsForRun = step.Objective?.Kind == "market_purchase" && outList.Exists(run =>
                    run.Objective?.Kind == "trade" && run.Progress?.Stage == "buy" && run.Progress.Left > 0 && run.Objective.Origin == step.Objective.Market && run.Objective.Commodity == step.Objective.Commodity);
            return outList;
        }

        public static MushQuestsPanel ParseQuestsPanel(JsonNode d)
        {
            if (d == null || !d.IsObject) return null;
            var panel = new MushQuestsPanel
            {
                Schema = d.Int("schema", 1),
                RoomId = d.Str("room_id", string.Empty),
                RoomName = d.Str("room_name", string.Empty)
            };

            var actArr = d["active"].AsArray();
            if (actArr != null)
            {
                for (int i = 0; i < actArr.Count; i++)
                {
                    var o = actArr[i];
                    if (!o.IsObject) continue;
                    string key = o.Str("key", string.Empty);
                    if (string.IsNullOrEmpty(key)) continue;
                    panel.Active.Add(new MushActiveQuest
                    {
                        Key = key,
                        Title = o.Str("title", key),
                        Category = o.Str("category", "optional"),
                        Introduction = o.Str("introduction", string.Empty),
                        RewardSummary = o.Str("reward_summary", string.Empty),
                        GiverId = o.Str("giver_id", string.Empty),
                        GiverName = o.Str("giver_name", string.Empty),
                        TurnInId = o.Str("turn_in_id", string.Empty),
                        TurnInName = o.Str("turn_in_name", string.Empty),
                        TurnInHere = o.Bool("turn_in_here", false),
                        AllowRestart = o.Bool("allow_restart", false),
                        ReadyToFinish = o.Bool("ready_to_finish", false),
                        NextStep = o.Str("next_step", string.Empty),
                        NextInstructions = o.Str("next_instructions", string.Empty),
                        NextRoomEntry = o.Str("next_room_entry", string.Empty),
                        NextRoomName = o.Str("next_room_name", string.Empty),
                        NextObjectiveReady = o.Bool("next_objective_ready", false),
                        CanCheckNow = o.Bool("can_check_now", false),
                        CanFinishNow = o.Bool("can_finish_now", false),
                        CheckCmd = o.Str("check_cmd", string.Empty),
                        FinishCmd = o.Str("finish_cmd", string.Empty),
                        AbandonCmd = o.Str("abandon_cmd", string.Empty),
                        Checkpoints = ParseQuestCheckpoints(o["checkpoints"])
                    });
                }
            }

            var avArr = d["available"].AsArray();
            if (avArr != null)
            {
                for (int i = 0; i < avArr.Count; i++)
                {
                    var o = avArr[i];
                    if (!o.IsObject) continue;
                    string key = o.Str("key", string.Empty);
                    if (string.IsNullOrEmpty(key)) continue;
                    panel.Available.Add(new MushAvailableQuest
                    {
                        Key = key,
                        Title = o.Str("title", key),
                        Category = o.Str("category", "optional"),
                        Introduction = o.Str("introduction", string.Empty),
                        RewardSummary = o.Str("reward_summary", string.Empty),
                        GiverId = o.Str("giver_id", string.Empty),
                        GiverName = o.Str("giver_name", string.Empty),
                        TurnInId = o.Str("turn_in_id", string.Empty),
                        TurnInName = o.Str("turn_in_name", string.Empty),
                        AllowRestart = o.Bool("allow_restart", false),
                        AcceptCmd = o.Str("accept_cmd", string.Empty),
                        DeclineCmd = o.Str("decline_cmd", string.Empty),
                        Checkpoints = ParseQuestCheckpoints(o["checkpoints"])
                    });
                }
            }

            var compArr = d["completed"].AsArray();
            if (compArr != null)
            {
                for (int i = 0; i < compArr.Count; i++)
                {
                    var o = compArr[i];
                    if (!o.IsObject) continue;
                    string key = o.Str("key", string.Empty);
                    if (string.IsNullOrEmpty(key)) continue;
                    panel.Completed.Add(new MushCompletedQuest
                    {
                        Key = key,
                        Title = o.Str("title", key),
                        Category = o.Str("category", "optional"),
                        GiverName = o.Str("giver_name", string.Empty),
                        TurnInName = o.Str("turn_in_name", string.Empty),
                        Completion = o.Str("completion", string.Empty),
                        RewardSummary = o.Str("reward_summary", string.Empty),
                        CompletedAtUtc = o.Long("completed_at_utc", 0)
                    });
                }
            }

            return panel;
        }

        private static void ReadIdSet(JsonNode node, HashSet<string> dest)
        {
            var arr = node.AsArray();
            if (arr == null) return;
            for (int i = 0; i < arr.Count; i++)
            {
                string id = arr[i].AsString();
                if (!string.IsNullOrEmpty(id))
                    dest.Add(id);
            }
        }

        /// <summary>
        /// A line of the log for what somebody said or did, as `narrativeLine` of the web writes it. The name and the words are
        /// escaped already. An emit names nobody: it is the words alone.
        /// </summary>
        public static string NarrativeLine(string kind, string name, string words)
        {
            kind = (kind ?? string.Empty).ToLowerInvariant();
            if (kind == "emit") return words;
            if (string.IsNullOrEmpty(name)) return kind == "ooc" ? $"‹OOC› {words}" : words;
            string who = $"<b>{name}</b>";
            return kind switch
            {
                "say" => $"{who} says, \"{words}\"",
                "semi_pose" => $"{who}{words}",
                "spoof" => $"[{who}] {words}",
                "page" => $"{who} pages: {words}",
                "whisper" => $"{who} whispers, \"{words}\"",
                "ooc" => $"‹OOC› {who} says, \"{words}\"",
                _ => $"{who} {words}",
            };
        }

        public static MushNarrativeEvent ParseNarrative(JsonNode d)
        {
            if (d == null || !d.IsObject) return null;
            return new MushNarrativeEvent
            {
                Kind = d.Str("kind", "say"),
                Actor = ParseObjRef(d["actor"]),
                Text = FlattenRichText(d["text"]),
                RichMarkup = RenderRichTextToUnityMarkup(d["text"])
            };
        }

        public static MushChannelEvent ParseChannel(JsonNode d)
        {
            if (d == null || !d.IsObject) return null;
            return new MushChannelEvent
            {
                Channel = d.Str("channel", string.Empty),
                Actor = ParseObjRef(d["actor"]),
                Title = d.Str("title", string.Empty),
                Kind = d.Str("kind", "say"),
                Text = FlattenRichText(d["text"]),
                RichMarkup = RenderRichTextToUnityMarkup(d["text"])
            };
        }

        public static MushComposingEvent ParseComposing(JsonNode d)
        {
            if (d == null || !d.IsObject) return null;
            var actor = ParseObjRef(d["actor"]);
            if (actor == null) return null;
            return new MushComposingEvent
            {
                Actor = actor,
                Active = d.Bool("active", false)
            };
        }

        public static MushServerRequest ParseRequest(JsonNode d)
        {
            if (d == null || !d.IsObject) return null;
            var req = new MushServerRequest
            {
                Epoch = d.Str("epoch", string.Empty),
                Id = d.ULong("id", 0),
                Kind = d["kind"].IsObject ? d["kind"].Str("t", "choice") : d.Str("kind", "choice"),
                Prompt = RenderRichTextToUnityMarkup(d["prompt"]),
                PlainPrompt = FlattenRichText(d["prompt"]),
                DeadlineMs = d.Long("deadline_ms", 0)
            };
            var opts = d["options"].AsArray();
            if (opts != null)
            {
                for (int i = 0; i < opts.Count; i++)
                {
                    var o = opts[i];
                    if (!o.IsObject) continue;
                    req.Options.Add(new MushRequestOption
                    {
                        Key = o.Str("id", o.Str("key", i.ToString())),
                        Label = FlattenRichText(o["label"].IsNull ? o["text"] : o["label"])
                    });
                }
            }
            return req;
        }

        public static string BuildCapsCommand(int width = 120, int height = 40)
        {
            var obj = JsonNode.NewObject();
            obj["t"] = JsonNode.FromString("caps");
            var d = JsonNode.NewObject();
            d["kind"] = JsonNode.FromString("web");
            d["color"] = JsonNode.FromString("true_color");
            d["width"] = JsonNode.FromLong(Math.Max(40, width));
            d["height"] = JsonNode.FromLong(Math.Max(20, height));
            d["utf8"] = JsonNode.FromBool(true);
            d["structured"] = JsonNode.FromBool(true);
            obj["d"] = d;
            return obj.ToJson();
        }

        public static string BuildComposingCommand(bool active)
        {
            var obj = JsonNode.NewObject();
            obj["t"] = JsonNode.FromString("composing");
            var d = JsonNode.NewObject();
            d["active"] = JsonNode.FromBool(active);
            obj["d"] = d;
            return obj.ToJson();
        }

        public static bool ContainsControlChars(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch < 0x20 || (ch >= 0x7f && ch <= 0x9f))
                    return true;
            }
            return false;
        }

        public static string StripControlChars(string s)
        {
            if (string.IsNullOrEmpty(s)) return string.Empty;
            if (!ContainsControlChars(s)) return s;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = s[i];
                if (ch >= 0x20 && !(ch >= 0x7f && ch <= 0x9f))
                    sb.Append(ch);
            }
            return sb.ToString();
        }

        /// <summary>
        /// Strict single-token allowlist (<c>^[A-Za-z0-9._-]+$</c>, rejecting leading switches/dots or traversal)
        /// for telemetry IDs interpolated into commands (<c>rock</c>, <c>designator</c>, <c>letter</c>, <c>session_id</c>).
        /// </summary>
        public static bool TryValidateSafeCommandToken(string raw, out string token, int maxLen = 64)
        {
            token = null;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            if (ContainsControlChars(raw)) return false;
            string s = raw.Trim();
            if (s.Length == 0 || s.Length > maxLen) return false;
            if (s[0] == '-' || s[0] == '.' || s.Contains("..", StringComparison.Ordinal)) return false;
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                bool ok = (c >= 'A' && c <= 'Z') ||
                          (c >= 'a' && c <= 'z') ||
                          (c >= '0' && c <= '9') ||
                          c == '.' || c == '_' || c == '-';
                if (!ok) return false;
            }
            token = s;
            return true;
        }

        /// <summary>
        /// Validates a room detail keyword or actor display name before interpolating it into
        /// <c>look &lt;keyword&gt;</c> or <c>say &lt;name&gt;, ...</c>, rejecting control chars and leading switches/prefixes.
        /// </summary>
        public static bool TryValidateSafeKeywordOrName(string raw, out string cleaned, int maxLen = 80)
        {
            cleaned = null;
            if (string.IsNullOrWhiteSpace(raw)) return false;
            if (ContainsControlChars(raw)) return false;
            string s = raw.Trim();
            if (s.Length == 0 || s.Length > maxLen) return false;
            char first = s[0];
            if (first == '-' || first == '/' || first == '@' || first == '+' ||
                first == '"' || first == ':' || first == ';' || first == '\\')
                return false;
            cleaned = s;
            return true;
        }

        public static string BuildLineCommand(string commandLine)
        {
            string clean = StripControlChars(commandLine ?? string.Empty);
            var obj = JsonNode.NewObject();
            obj["t"] = JsonNode.FromString("line");
            obj["d"] = JsonNode.FromString(clean);
            return obj.ToJson();
        }

        public static string NormalizeListingCode(string raw)
        {
            if (string.IsNullOrWhiteSpace(raw))
                return null;
            string s = raw.Trim().ToLowerInvariant();
            if (s.Length != 8)
                return null;
            for (int i = 0; i < 8; i++)
            {
                char c = s[i];
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f')))
                    return null;
            }
            return s;
        }

        public static string BuildPongCommand(ulong nonce)
        {
            var obj = JsonNode.NewObject();
            obj["t"] = JsonNode.FromString("pong");
            var d = JsonNode.NewObject();
            d["nonce"] = JsonNode.FromULong(nonce);
            obj["d"] = d;
            return obj.ToJson();
        }

        public static List<MushWhoEntry> ParseWhoEntries(JsonNode d)
        {
            var result = new List<MushWhoEntry>();
            if (d == null) return result;
            // The server sends `OutputEvent::Who(Vec<WhoEntry>)`: `d` is the array itself.
            var entries = d.IsArray
                ? d.AsArray()
                : (d.IsObject ? (d["entries"].AsArray() ?? d["players"].AsArray()) : null);
            if (entries == null) return result;
            for (int i = 0; i < entries.Count; i++)
            {
                var e = entries[i];
                if (e == null || e.IsNull) continue;
                if (e.Kind == JsonKind.String)
                {
                    string s = e.AsString(string.Empty).Trim();
                    if (!string.IsNullOrEmpty(s))
                        result.Add(new MushWhoEntry { Name = s });
                    continue;
                }
                if (!e.IsObject) continue;
                string nm = e.Str("name", e.Str("character", string.Empty)).Trim();
                if (string.IsNullOrEmpty(nm)) continue;
                result.Add(new MushWhoEntry
                {
                    Name = nm,
                    Alias = e.Str("alias", string.Empty).Trim(),
                    IdleSeconds = Math.Max(0, e.Int("idle_s", e.Int("idle", 0))),
                    ConnSeconds = Math.Max(0, e.Int("conn_s", e.Int("conn", 0))),
                    Doing = e.Str("doing", string.Empty).Trim()
                });
            }
            return result;
        }

        public static string BuildWhoQueryCommand(ulong id)
        {
            var obj = JsonNode.NewObject();
            obj["t"] = JsonNode.FromString("req");
            var d = JsonNode.NewObject();
            d["id"] = JsonNode.FromULong(id);
            var q = JsonNode.NewObject();
            q["t"] = JsonNode.FromString("who");
            d["q"] = q;
            obj["d"] = d;
            return obj.ToJson();
        }

        public static string BuildMailListQueryCommand(ulong id, string folder = null)
        {
            var obj = JsonNode.NewObject();
            obj["t"] = JsonNode.FromString("req");
            var d = JsonNode.NewObject();
            d["id"] = JsonNode.FromULong(id);
            var q = JsonNode.NewObject();
            q["t"] = JsonNode.FromString("mail_list");
            var qd = JsonNode.NewObject();
            qd["folder"] = !string.IsNullOrWhiteSpace(folder)
                ? JsonNode.FromString(folder.Trim().ToLowerInvariant())
                : JsonNode.Null;
            q["d"] = qd;
            d["q"] = q;
            obj["d"] = d;
            return obj.ToJson();
        }

        /// <summary>
        /// Builds canonical ClientCommand::Req with Query::Commands (`commands.list` panel keyframe):
        /// {"t":"req","d":{"id":1,"q":{"t":"commands"}}}
        /// </summary>
        public static string BuildCommandsQueryCommand(ulong id)
        {
            var obj = JsonNode.NewObject();
            obj["t"] = JsonNode.FromString("req");
            var d = JsonNode.NewObject();
            d["id"] = JsonNode.FromULong(id);
            var q = JsonNode.NewObject();
            q["t"] = JsonNode.FromString("commands");
            d["q"] = q;
            obj["d"] = d;
            return obj.ToJson();
        }

        /// <summary>
        /// Builds canonical ClientCommand::Req with Query::Sheet (`<ruleset>.sheet` keyframe):
        /// {"t":"req","d":{"id":1,"q":{"t":"sheet"}}}
        /// </summary>
        public static string BuildSheetQueryCommand(ulong id)
        {
            var obj = JsonNode.NewObject();
            obj["t"] = JsonNode.FromString("req");
            var d = JsonNode.NewObject();
            d["id"] = JsonNode.FromULong(id);
            var q = JsonNode.NewObject();
            q["t"] = JsonNode.FromString("sheet");
            d["q"] = q;
            obj["d"] = d;
            return obj.ToJson();
        }

        /// <summary>
        /// Builds canonical ClientCommand::Req with Query::ChannelBacklog (`comsys` panel delta with `backlog`):
        /// {"t":"req","d":{"id":1,"q":{"t":"channel_backlog","d":{"channel":"Public","before_seq":null,"limit":40}}}}
        /// </summary>
        public static string BuildChannelBacklogQueryCommand(ulong id, string channel, ulong? beforeSeq = null, int limit = 40)
        {
            var obj = JsonNode.NewObject();
            obj["t"] = JsonNode.FromString("req");
            var d = JsonNode.NewObject();
            d["id"] = JsonNode.FromULong(id);
            var q = JsonNode.NewObject();
            q["t"] = JsonNode.FromString("channel_backlog");
            var qd = JsonNode.NewObject();
            qd["channel"] = JsonNode.FromString((channel ?? string.Empty).Trim());
            if (beforeSeq.HasValue)
                qd["before_seq"] = JsonNode.FromULong(beforeSeq.Value);
            qd["limit"] = JsonNode.FromLong(Math.Max(1, Math.Min(200, limit)));
            q["d"] = qd;
            d["q"] = q;
            obj["d"] = d;
            return obj.ToJson();
        }

        /// <summary>
        /// Builds canonical ClientCommand::Req with Query::NarrativeBacklog (`narrative` panel delta with `backlog`):
        /// {"t":"req","d":{"id":1,"q":{"t":"narrative_backlog","d":{"before_seq":42,"limit":30}}}}
        /// </summary>
        public static string BuildNarrativeBacklogQueryCommand(ulong id, ulong? beforeSeq = null, int limit = 30)
        {
            var obj = JsonNode.NewObject();
            obj["t"] = JsonNode.FromString("req");
            var d = JsonNode.NewObject();
            d["id"] = JsonNode.FromULong(id);
            var q = JsonNode.NewObject();
            q["t"] = JsonNode.FromString("narrative_backlog");
            var qd = JsonNode.NewObject();
            if (beforeSeq.HasValue)
                qd["before_seq"] = JsonNode.FromULong(beforeSeq.Value);
            qd["limit"] = JsonNode.FromLong(Math.Max(1, Math.Min(200, limit)));
            q["d"] = qd;
            d["q"] = q;
            obj["d"] = d;
            return obj.ToJson();
        }

        /// <summary>
        /// Builds canonical ClientCommand::Req with Query::PanelSubscribe:
        /// {"t":"req","d":{"id":1,"q":{"t":"panel_subscribe","d":{"feed":"space.cockpit"}}}}
        /// </summary>
        public static string BuildPanelSubscribeCommand(ulong id, string feed, JsonNode queryParams = null)
        {
            var obj = JsonNode.NewObject();
            obj["t"] = JsonNode.FromString("req");
            var d = JsonNode.NewObject();
            d["id"] = JsonNode.FromULong(id);

            var q = JsonNode.NewObject();
            q["t"] = JsonNode.FromString("panel_subscribe");
            var qd = JsonNode.NewObject();
            qd["feed"] = JsonNode.FromString(feed ?? string.Empty);
            if (queryParams != null && queryParams.IsObject)
                qd["params"] = queryParams.Clone();
            q["d"] = qd;

            d["q"] = q;
            obj["d"] = d;
            return obj.ToJson();
        }

        /// <summary>
        /// Builds canonical ClientCommand::Req with Query::MindMarket (`kind == "listings"` or `"holdings"`):
        /// {"t":"req","d":{"id":1,"q":{"t":"mind_market","d":{"kind":"listings","after":null}}}}
        /// </summary>
        public static string BuildMindMarketQueryCommand(
            ulong id,
            string kind,
            string section = null,
            string afterListingCode = null,
            long? afterHoldingNumber = null,
            long? organization = null)
        {
            var obj = JsonNode.NewObject();
            obj["t"] = JsonNode.FromString("req");
            var d = JsonNode.NewObject();
            d["id"] = JsonNode.FromULong(id);

            var q = JsonNode.NewObject();
            q["t"] = JsonNode.FromString("mind_market");
            var qd = JsonNode.NewObject();
            if (string.Equals(kind, "holdings", StringComparison.OrdinalIgnoreCase))
            {
                qd["kind"] = JsonNode.FromString("holdings");
                qd["section"] = JsonNode.FromString(
                    string.Equals(section, "owner", StringComparison.OrdinalIgnoreCase) ? "owner" : "paid");
                qd["after"] = afterHoldingNumber.HasValue
                    ? JsonNode.FromLong(afterHoldingNumber.Value)
                    : JsonNode.Null;
            }
            else
            {
                qd["kind"] = JsonNode.FromString("listings");
                qd["after"] = !string.IsNullOrWhiteSpace(afterListingCode)
                    ? JsonNode.FromString(afterListingCode.Trim())
                    : JsonNode.Null;
            }
            if (organization.HasValue) qd["organization"] = JsonNode.FromLong(organization.Value);
            q["d"] = qd;
            d["q"] = q;
            obj["d"] = d;
            return obj.ToJson();
        }

        /// <summary>
        /// Builds canonical ClientCommand::Invoke for a closed service (`"mind"`, `"content_studio"`, `"unit_design"`):
        /// {"t":"invoke","d":{"id":2,"request":{"service":"...","request":{...}}}}
        /// </summary>
        public static string BuildInvokeCommand(ulong id, string service, JsonNode requestPayload)
        {
            var obj = JsonNode.NewObject();
            obj["t"] = JsonNode.FromString("invoke");
            var d = JsonNode.NewObject();
            d["id"] = JsonNode.FromULong(id);

            var reqWrap = JsonNode.NewObject();
            reqWrap["service"] = JsonNode.FromString(service ?? string.Empty);
            reqWrap["request"] = requestPayload != null ? requestPayload.Clone() : JsonNode.NewObject();
            d["request"] = reqWrap;
            obj["d"] = d;
            return obj.ToJson();
        }

        /// <summary>
        /// Builds canonical ClientCommand::Invoke for `InvokeRequest::Mind`:
        /// {"t":"invoke","d":{"id":2,"request":{"service":"mind","request":{...}}}}
        /// </summary>
        public static string BuildMindInvokeCommand(ulong id, JsonNode mindRequest)
        {
            return BuildInvokeCommand(id, "mind", mindRequest);
        }

        /// <summary>
        /// Builds canonical ClientCommand::Invoke for `InvokeRequest::ContentStudio`.
        /// </summary>
        public static string BuildContentStudioInvokeCommand(ulong id, JsonNode studioRequest)
        {
            return BuildInvokeCommand(id, "content_studio", studioRequest);
        }

        /// <summary>
        /// Builds canonical ClientCommand::Invoke for `InvokeRequest::UnitDesign`.
        /// </summary>
        public static string BuildUnitDesignInvokeCommand(ulong id, JsonNode designRequest)
        {
            return BuildInvokeCommand(id, "unit_design", designRequest);
        }

        public static JsonNode BuildContentStudioCatalogRequest()
        {
            var req = JsonNode.NewObject();
            req["op"] = JsonNode.FromString("catalog");
            return req;
        }

        public static JsonNode BuildContentStudioReadRequest(string documentId)
        {
            var req = JsonNode.NewObject();
            req["op"] = JsonNode.FromString("read");
            req["id"] = JsonNode.FromString(documentId ?? string.Empty);
            return req;
        }

        public static JsonNode BuildContentStudioCheckRequest(string documentId, JsonNode content, bool liveCheck = true)
        {
            var req = JsonNode.NewObject();
            req["op"] = JsonNode.FromString("check");
            req["id"] = JsonNode.FromString(documentId ?? string.Empty);
            req["content"] = content != null ? content.Clone() : JsonNode.NewObject();
            req["live_check"] = JsonNode.FromBool(liveCheck);
            return req;
        }

        public static JsonNode BuildContentStudioPublishRequest(
            string documentId,
            JsonNode content,
            IReadOnlyList<string> relocateNpcs = null)
        {
            var req = JsonNode.NewObject();
            req["op"] = JsonNode.FromString("publish");
            req["id"] = JsonNode.FromString(documentId ?? string.Empty);
            req["content"] = content != null ? content.Clone() : JsonNode.NewObject();
            var arr = JsonNode.NewArray();
            if (relocateNpcs != null)
            {
                for (int i = 0; i < relocateNpcs.Count; i++)
                {
                    if (!string.IsNullOrWhiteSpace(relocateNpcs[i]))
                        arr.Add(JsonNode.FromString(relocateNpcs[i].Trim()));
                }
            }
            req["relocate_npcs"] = arr;
            return req;
        }

        public static JsonNode BuildContentStudioAssistRequest(
            string family,
            string scope,
            string brief,
            JsonNode context)
        {
            var req = JsonNode.NewObject();
            req["op"] = JsonNode.FromString("assist");
            req["family"] = JsonNode.FromString(family ?? string.Empty);
            req["scope"] = JsonNode.FromString(scope ?? string.Empty);
            req["brief"] = JsonNode.FromString(brief ?? string.Empty);
            req["context"] = context != null ? context.Clone() : JsonNode.NewObject();
            return req;
        }

        public static JsonNode BuildUnitDesignPublishRequest(string unitId, uint version, JsonNode rules, JsonNode look)
        {
            var req = JsonNode.NewObject();
            req["op"] = JsonNode.FromString("publish");
            req["id"] = JsonNode.FromString(unitId ?? string.Empty);
            req["version"] = JsonNode.FromULong(version == 0 ? 1u : version);
            req["rules"] = rules != null ? rules.Clone() : JsonNode.NewObject();
            req["look"] = look != null ? look.Clone() : JsonNode.NewObject();
            return req;
        }

        /// <summary>`ClientCommand::Respond`, such as {"t":"respond","d":{"epoch":"...","id":1,"choice":{"t":"choose","d":"pass"}}}.</summary>
        public static string BuildAnswer(ulong id, string epoch, MushAnswer answer)
        {
            var d = JsonNode.NewObject();
            d["epoch"] = JsonNode.FromString(epoch ?? string.Empty);
            d["id"] = JsonNode.FromULong(id);
            d["choice"] = answer.ToJson();
            var obj = JsonNode.NewObject();
            obj["t"] = JsonNode.FromString("respond");
            obj["d"] = d;
            return obj.ToJson();
        }
    }
}
