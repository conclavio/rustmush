// The classes of the client that the tests of the memory walk need, with the client's own names. They hold only the
// fields that a test reads; tests/ClientSourceTests.cs checks the names against the client's source.
using System.Text.Json;

#pragma warning disable CS0649 // A field that no test sets is still a field of the client.

namespace UnityEngine
{
    internal class Object { public ulong m_CachedPtr; }
    internal sealed class GameObject : Object { public bool activeSelf; }
}

namespace UnityEngine.UI
{
    internal sealed class Text { public string? m_Text; }
}

namespace TacSim.Core
{
    internal enum JsonKind { Null, Bool, Int, Float, String, Array, Object }

    internal sealed class JsonNode
    {
        public JsonKind Kind { get; private set; }
        public bool _boolVal;
        public long _intVal;
        public ulong _ulongVal;
        public bool _hasUlongVal;
        public double _floatVal;
        public string? _strVal;
        public List<JsonNode>? _arrVal;
        public Dictionary<string, JsonNode>? _objVal;

        public JsonNode this[string key] => _objVal![key];

        public static JsonNode Parse(string json) => Of(JsonDocument.Parse(json).RootElement);

        private static JsonNode Of(JsonElement e) => e.ValueKind switch
        {
            JsonValueKind.True or JsonValueKind.False => new JsonNode { Kind = JsonKind.Bool, _boolVal = e.GetBoolean() },
            JsonValueKind.Number when e.TryGetInt64(out long n) => new JsonNode { Kind = JsonKind.Int, _intVal = n },
            JsonValueKind.Number when e.TryGetUInt64(out ulong u) =>
                new JsonNode { Kind = JsonKind.Int, _intVal = long.MaxValue, _ulongVal = u, _hasUlongVal = true },
            JsonValueKind.Number => new JsonNode { Kind = JsonKind.Float, _floatVal = e.GetDouble() },
            JsonValueKind.String => new JsonNode { Kind = JsonKind.String, _strVal = e.GetString() },
            JsonValueKind.Array => new JsonNode { Kind = JsonKind.Array, _arrVal = e.EnumerateArray().Select(Of).ToList() },
            JsonValueKind.Object => new JsonNode { Kind = JsonKind.Object, _objVal = e.EnumerateObject().ToDictionary(p => p.Name, p => Of(p.Value)) },
            _ => new JsonNode { Kind = JsonKind.Null }
        };
    }
}

namespace TacSim.Net
{
    using TacSim.Core;

    internal enum PortSectionState { Loading, NoAnswer, Refused, NotHere, Data }

    internal sealed class PortSectionView
    {
        public PortSectionState State;
        public JsonNode? Data;
        public JsonNode? Frame;
        public bool Old;
        public string? Trouble;
    }

    internal sealed class PortFeedStore
    {
        internal sealed class Slot
        {
            public string? Feed;
            public string? Section;
            public JsonNode? Params;
            public PortSectionView? View;
            public int Shown;
        }

        public List<Slot> _slots = [];
    }

    internal sealed class PanelOffers
    {
        public List<JsonNode> _offers = [];
        public HashSet<string> _dismissed = [];
    }

    internal sealed class MushAuthSession
    {
        public string? BaseHttpUrl;
        public string? Token;
    }

    internal sealed class MushRoomView
    {
        public AtlasRoomAmbient? Atlas;
        public TacSimRoomAmbient? TacSim;
        public List<MushObjRef> Contents = [];
        public HashSet<string> NpcIds = [];
        public HashSet<string> DormantNpcIds = [];
        public HashSet<string> PlayerIds = [];
    }

    internal sealed class MushObjRef
    {
        public string? Id;
        public string? Name;
    }

    internal sealed class AtlasRoomAmbient { public string? Entry; }

    internal sealed class TacSimRoomAmbient { public string? RoomTemplateId; }

    internal sealed class MushWhoEntry
    {
        public string? Name;
        public int IdleSeconds;
    }

    internal sealed class MushServerRequest
    {
        public string? Prompt;
    }

    internal sealed class MushWsClient
    {
        public PanelOffers Offers { get; } = new();
        public MushAuthSession? _activeAuth;
        public PortFeedStore PortFeeds { get; } = new();
        public Dictionary<string, JsonNode> _panelFeeds = [];
        public ulong _lastSeq;
    }
}

namespace TacSim.UI
{
    using UnityEngine;

    internal sealed class TacSimHudController
    {
        public GameObject? _tradePanel;
        public int ActiveTradeTab { get; set; }
        public TacSimEconomyPanels? EconomyPanels { get; set; }
        public TacSimWorksTab? Works { get; set; }
        public TacSimDeskTab? Money { get; set; }
        public TacSimDeskTab? Prices { get; set; }
        public TacSimOpsDirectory? OpsDirectory { get; set; }
        public int Stage { get; set; }
        public TacSimDisplayOptions? DisplayOptions { get; set; }
        public TacSimSocialAndMailModal? SocialModal { get; set; }
        public TacSimPlanDraft? _planDraft;
        public Net.MushServerRequest? _activeServerRequest;
        public TacSimPanelBar? PanelBar { get; set; }
        public TacSimSidePanel? QuestionPanel { get; set; }
        public TacSimSidePanel? CoopPanel { get; set; }
        public TacSimCommsLog? CommsLog { get; set; }
    }

    internal sealed class TacSimPanelHead { public string? Title, Line; }
    internal sealed class TacSimPanelPage { public TacSimPanelHead? Head; }
    internal sealed class TacSimSidePanel
    {
        public TacSimPanelPage? Page { get; set; }
        public UnityEngine.UI.Text? WordsText { get; set; }
    }

    internal sealed class TacSimPanelBar { public UnityEngine.UI.Text? _state; }

    internal enum LogSource : byte { Note, Command, Room, Way, QuestWay, Speech, Weather, Page, Ooc, Channel, Mail, System, Notice, Fight, Cockpit }

    internal struct TacSimLogLine
    {
        public LogSource Source;
        public string? Topic;
        public string? Markup;
        public long AtMs;
    }

    internal sealed class TacSimCommsLog { public List<(TacSimLogLine line, string shown)> _lines = []; }

    internal sealed class TacSimPlanDraft
    {
        public enum Stage { Draft, Checking, Checked, Filing, Filed, NoAnswer }

        public Action<string>? _send;
        public string Label { get; set; } = "";
        public List<TacSimDraftOrder> Orders { get; } = [];
        public TacSimPlanAnswer? Answer { get; set; }
        public Stage State { get; set; }
    }

    internal sealed class TacSimDraftOrder
    {
        public string? Text;
        public string? Limit;
    }

    internal sealed class TacSimPlanAnswer
    {
        public bool Good;
        public List<(string Head, string Note, bool Refused)> Rows = [];
        public long? Rev;
    }

    internal sealed class TacSimSocialAndMailModal
    {
        public List<Net.MushWhoEntry> _whoEntries = [];
        public string? _activeMailFolder;
        public string? _selectedChannelName;
    }

    internal sealed class TacSimMindTerminal
    {
        public string? LoadedMindName { get; set; }
        public Core.JsonNode? LoadedDraft { get; set; }
        public string? StatusBanner { get; set; }
        public List<string> _libraryNames = [];
        public List<MindDiagnosticView> _lastDiagnostics = [];
        public List<MindPictureReportView> _lastReports = [];
    }

    internal sealed class MindDiagnosticView
    {
        public string? Message;
        public int? Line;
    }

    internal sealed class MindPictureReportView
    {
        public string? Picture;
        public List<string> Intents = [];
    }

    internal sealed class TacSimOpsDirectory { public Net.MushRoomView? _lastRoomView; }

    internal sealed class TacSimWorksTab { public string OpenSection { get; set; } = string.Empty; }

    internal sealed class TacSimDeskTab
    {
        public string OpenSection { get; set; } = string.Empty;
        public bool IsOffered { get; set; }
    }

    internal sealed class TacSimEconomyPanels
    {
        public GameObject _lotInspectorPanel = new(), _treasuryDeskPanel = new(), _assetsPanel = new(), _vaultsPanel = new();
        public GameObject _postAskPanel = new(), _postBidPanel = new();
        public GameObject? _frontDesk;
    }

    internal sealed class TacSimDisplayOptions
    {
        public static int CurrentHudDensity { get; set; } = 2;
        public int ActiveTab { get; set; }
        public int _selectedMode;
        public GameObject? _modalOverlay;
    }
}
