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

    internal sealed class MushWsClient
    {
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
        public TacSimDisplayOptions? DisplayOptions { get; set; }
    }

    internal sealed class TacSimDisplayOptions
    {
        public static int CurrentHudDensity { get; set; } = 2;
        public int ActiveTab { get; set; }
        public int _selectedMode;
        public GameObject? _modalOverlay;
    }
}
