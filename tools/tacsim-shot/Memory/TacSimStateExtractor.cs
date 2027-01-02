using System.Diagnostics;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using TacSimShot.Models;

[assembly: InternalsVisibleTo("TacSimShot.Tests")]

namespace TacSimShot.Memory;

public sealed class MemoryExtractionResult
{
    public bool Attached { get; set; }
    public string Status { get; set; } = string.Empty;
    public long ElapsedMs { get; set; }
    public HudChunk? Hud { get; set; }
    public PanelsChunk? Panels { get; set; }
    public BuildManifestInfo? Build { get; set; }
    public List<string> Warnings { get; set; } = new();
}

/// <summary>
/// Extracts full HUD state, open modals, active tabs, MushWsClient._panelFeeds,
/// MushRoomView, MushQuestsPanel, and TacSimTradeAndShipState from live RustMUSH_TacSim memory.
/// </summary>
public static partial class TacSimStateExtractor
{
    // The words of the client's enums, by value. tests/ClientSourceTests.cs compares them with the client's source.
    internal static readonly string[] StageNames = ["StationWalk", "ShipInteriorWalk", "ShipHelmSeated", "PlanetarySurface", "SimulatorArena"];
    /// <summary>The same stages in the words that name a picture (`ActiveActionBarContext` of the client).</summary>
    private static readonly string[] StageWords = ["Station Walk", "Ship Deck", "Space Helm", "Surface Rig", "Ground Combat"];
    internal static readonly string[] ChatLogTabNames = ["All", "Local", "Comms", "Combat", "System"];
    internal static readonly string[] LogSourceNames =
        ["Note", "Command", "Room", "Way", "QuestWay", "Speech", "Weather", "Page", "Ooc", "Channel", "Mail", "System", "Notice", "Fight", "Cockpit"];
    internal static readonly string[] TradeTerminalTabNames = ["Exchange", "History", "Jobs", "Industry", "Sailing", "Money"];
    internal static readonly string[] CharacterSheetTabNames = ["Pilot", "ShipCargo", "SpaceFit", "GroundArena", "RulesetAndUnit"];
    internal static readonly string[] OpsDirectoryTabNames = ["DeckDirectory", "RoomPresence", "ActiveOps"];
    internal static readonly string[] SocialModalTabNames = ["OnlineWho", "Mail", "Channels", "PartySquad", "LogAndLaw", "QuartersRelay", "TravelWatch", "SeatsOrders"];
    internal static readonly string[] SceneIntelTabNames = ["RpScene", "SignalContacts", "FactionsClocks", "TerritoryChronicle", "RecordTickets", "NpcIntel", "FieldRigs", "SiteBuilder"];
    internal static readonly string[] DisplayOptionsTabNames = ["Display", "Audio", "CameraAndHud"];
    internal static readonly string[] MindTerminalTabNames = ["Market", "HoldingsAndSealing", "Workshop", "LiveTrace", "Bench"];
    internal static readonly string[] ContentStudioTabNames = ["Stations", "Npcs", "Quests", "Units", "Looks", "Components", "Corridor", "Workspace"];
    internal static readonly string[] ConnectionStateNames = ["Disconnected", "Connecting", "Online", "Reconnecting", "SessionEnded"];
    internal static readonly string[] InventoryFilterNames = ["All", "Cargo", "Supplies", "Ores", "PartsAmmo"];
    internal static readonly string[] InventorySortNames = ["Default", "Value", "Profit", "Mass", "Name"];
    internal static readonly string[] OrbitalZoneFilterNames = ["All", "Core", "Frontier"];
    internal static readonly string[] GroundSiteFilterNames = ["All", "Open", "Rich", "MyClaims"];
    internal static readonly string[] DisplayModeNames = ["Windowed", "BorderlessFullscreen", "ExclusiveFullscreen"];
    internal static readonly string[] HudDensityNames = ["Standard", "Compact", "Cinematic"];

    internal static readonly string[] PortSectionStateNames = ["Loading", "NoAnswer", "Refused", "NotHere", "Data"];
    internal static readonly string[] PlanStageNames = ["Draft", "Checking", "Checked", "Filing", "Filed", "NoAnswer"];

    /// <summary>A long session holds many sections: one for each good whose prices were looked at, for example.</summary>
    internal const int MaxPortFeedSlots = 256;
    private const int MaxPanelFeeds = 512;

    // The store of the port feeds and the whole answers are in PanelsChunk.PortFeeds.
    private static readonly HashSet<string> TradeStateSkipFields = new(StringComparer.Ordinal)
    {
        "GoodsCatalog", "<GoodsCatalog>k__BackingField", "_feedStore", "_store", "<Feeds>k__BackingField", "Frame"
    };

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex UnityRichTextRegex();

    public static MemoryExtractionResult Extract(int pid, string? exePath)
    {
        var sw = Stopwatch.StartNew();
        var result = new MemoryExtractionResult
        {
            Build = TryReadBuildManifest(exePath)
        };

        using var reader = MonoMemoryReader.TryAttach(pid, out string attachStatus);
        result.Status = attachStatus;
        if (reader == null)
        {
            sw.Stop();
            result.ElapsedMs = sw.ElapsedMilliseconds;
            return result;
        }

        result.Attached = true;

        try
        {
            ulong tacSimImg = reader.FindImage("TacSim.Client");
            if (!MonoMemoryReader.IsValidPtr(tacSimImg))
            {
                result.Warnings.Add("TacSim.Client Mono image not found in loaded assemblies.");
                sw.Stop();
                result.ElapsedMs = sw.ElapsedMilliseconds;
                return result;
            }

            ulong hudCls = reader.FindClass(tacSimImg, "TacSimHudController", "TacSim.UI");
            ulong wsCls = reader.FindClass(tacSimImg, "MushWsClient", "TacSim.Net");
            ulong mindCls = reader.FindClass(tacSimImg, "TacSimMindTerminal", "TacSim.UI");
            ulong studioCls = reader.FindClass(tacSimImg, "TacSimContentStudioModal", "TacSim.UI");

            ulong hudInst = ReadStaticPtr(reader, hudCls, "<ActiveInstance>k__BackingField");
            ulong wsInst = ReadStaticPtr(reader, wsCls, "<LatestInstance>k__BackingField");
            ulong mindInst = ReadStaticPtr(reader, mindCls, "<ActiveInstance>k__BackingField");
            ulong studioInst = ReadStaticPtr(reader, studioCls, "<ActiveInstance>k__BackingField");

            if (!MonoMemoryReader.IsValidPtr(wsInst) && MonoMemoryReader.IsValidPtr(hudInst))
                wsInst = reader.ReadObjectFieldPtr(hudInst, "_boundWs");

            ReadState(reader, hudInst, wsInst, mindInst, studioInst, result);
        }
        catch (Exception ex)
        {
            result.Warnings.Add($"Memory extraction warning: {ex.Message}");
        }

        sw.Stop();
        result.ElapsedMs = sw.ElapsedMilliseconds;
        return result;
    }

    /// <summary>
    /// Reads all state from the client's root objects, and says in the warnings what it could not read. The game runs on
    /// meanwhile, so when a frame of the server came in between, it reads once more.
    /// </summary>
    internal static void ReadState(
        MonoMemoryReader reader,
        ulong hudInst,
        ulong wsInst,
        ulong mindInst,
        ulong studioInst,
        MemoryExtractionResult result)
    {
        for (bool isLast = false; ; isLast = true)
        {
            int warned = result.Warnings.Count, failed = reader.FailedReads;
            ulong? before = reader.ReadUInt64Field(wsInst, "_lastSeq");
            ReadStateOnce(reader, hudInst, wsInst, mindInst, studioInst, result);
            ulong? after = reader.ReadUInt64Field(wsInst, "_lastSeq");
            if (before != after && !isLast)
            {
                result.Warnings.RemoveRange(warned, result.Warnings.Count - warned);
                continue;
            }
            if (before != after)
                result.Warnings.Add($"The state changed while it was read (seq {before} to {after}).");
            if (reader.FailedReads > failed)
                result.Warnings.Add($"Reads of the game's memory that failed: {reader.FailedReads - failed}. A value can be 0, empty or missing.");
            break;
        }

        foreach (string field in reader.MissingFields)
            result.Warnings.Add($"This client has no {field}, so it was not read.");
    }

    private static void ReadStateOnce(
        MonoMemoryReader reader,
        ulong hudInst,
        ulong wsInst,
        ulong mindInst,
        ulong studioInst,
        MemoryExtractionResult result)
    {
        try
        {
            if (MonoMemoryReader.IsValidPtr(hudInst))
            {
                CalibrateHudGameObjects(reader, hudInst);
                result.Hud = ExtractHud(reader, hudInst, mindInst, studioInst, result.Warnings);
            }
            else
            {
                result.Warnings.Add("TacSimHudController.ActiveInstance is null.");
            }

            // The client makes both of these when it starts.
            if (!MonoMemoryReader.IsValidPtr(mindInst))
                result.Warnings.Add("TacSimMindTerminal was not found, so its window reads as closed.");
            if (!MonoMemoryReader.IsValidPtr(studioInst))
                result.Warnings.Add("TacSimContentStudioModal was not found, so its window reads as closed.");

            result.Panels = ExtractPanels(reader, wsInst, hudInst, mindInst, result.Warnings);
        }
        catch (Exception ex)
        {
            result.Warnings.Add($"Memory extraction warning: {ex.Message}");
        }
    }

    private static ulong ReadStaticPtr(MonoMemoryReader reader, ulong cls, string fieldName)
    {
        if (!MonoMemoryReader.IsValidPtr(cls)) return 0;
        ulong staticData = reader.GetStaticFieldData(cls);
        if (!MonoMemoryReader.IsValidPtr(staticData)) return 0;
        if (reader.GetFields(cls).TryGetValue(fieldName, out var f)) return reader.ReadU64(staticData + f.Offset);
        reader.MissingFields.Add($"{reader.GetClassName(cls)}.{fieldName}");
        return 0;
    }

    private static void CalibrateHudGameObjects(MonoMemoryReader reader, ulong hudInst)
    {
        // Only re-calibrate away from Unity 6000's verified +0x4E offset if all primary
        // mutually-exclusive HUD roots read false (which cannot happen on a live scene).
        ulong hudRoot = reader.ReadObjectFieldPtr(hudInst, "_hudRoot");
        ulong topStrip = reader.ReadObjectFieldPtr(hudInst, "_topStripPanel");
        ulong loginPanel = reader.ReadObjectFieldPtr(hudInst, "_loginPanel");
        bool anyPrimaryActive =
            reader.IsUnityGameObjectActive(hudRoot) ||
            reader.IsUnityGameObjectActive(topStrip) ||
            reader.IsUnityGameObjectActive(loginPanel);

        if (!anyPrimaryActive &&
            !string.IsNullOrWhiteSpace(reader.ReadUnityUiTextField(hudInst, "_locationText")) &&
            MonoMemoryReader.IsValidPtr(hudRoot) &&
            MonoMemoryReader.IsValidPtr(loginPanel))
        {
            reader.CalibrateGameObjectActiveOffset(
                new[] { hudRoot, topStrip }.Where(MonoMemoryReader.IsValidPtr),
                new[] { loginPanel });
        }
    }

    private static HudChunk ExtractHud(
        MonoMemoryReader reader,
        ulong hudInst,
        ulong mindInst,
        ulong studioInst,
        List<string> warnings)
    {
        string? location = CleanUiText(reader.ReadUnityUiTextField(hudInst, "_locationText"));
        string? stageLabel = EnumName(StageWords, reader.ReadInt32Field(hudInst, "<Stage>k__BackingField"));

        bool loginVisible = reader.IsUnityGameObjectFieldActive(hudInst, "_loginPanel");
        string? loginSub = null;
        if (loginVisible)
        {
            if (reader.IsUnityGameObjectFieldActive(hudInst, "_charSelectGroup"))
                loginSub = "CharacterSelect";
            else if (reader.IsUnityGameObjectFieldActive(hudInst, "_credentialsGroup"))
                loginSub = "Credentials";
            else
                loginSub = "Login";
        }

        bool interactBannerVisible = reader.IsUnityGameObjectFieldActive(hudInst, "_interactBanner");
        bool helmFlightBarVisible = reader.IsUnityGameObjectFieldActive(hudInst, "_helmFlightBar");
        bool dockingHudVisible = reader.IsUnityGameObjectFieldActive(hudInst, "_dockingPanel");

        // How the connection is, in a word.
        ulong bar = reader.ReadObjectFieldPtr(hudInst, "<PanelBar>k__BackingField");
        var (npcs, people) = ReadRoomPeople(reader, hudInst);

        var hud = new HudChunk
        {
            LocationText = location,
            StageLabel = stageLabel,
            RoomId = ReadRoomId(reader, hudInst),
            ShipAndClockText = CleanUiText(reader.ReadUnityUiTextField(hudInst, "_shipAndClockText")),
            NetBadgeText = CleanUiText(reader.ReadUnityUiTextField(bar, "_state")),
            ActiveHullRef = NullIfBlank(reader.ReadStringField(hudInst, "_activeHullRef")),
            ActivePortHint = NullIfBlank(reader.ReadStringField(hudInst, "_activePortHint")),
            ActiveChatTab = EnumName(ChatLogTabNames, reader.ReadInt32Field(hudInst, "<ActiveChatTab>k__BackingField")),
            IsLoginOverlayVisible = loginVisible,
            LoginSubScreen = loginSub,
            IsCinematicHudActive = reader.ReadBoolField(hudInst, "_isCinematicHudActive") ?? false,
            IsInteractBannerVisible = interactBannerVisible,
            InteractTitle = interactBannerVisible ? CleanUiText(reader.ReadUnityUiTextField(hudInst, "_interactTitleText")) : null,
            InteractSubtitle = interactBannerVisible ? CleanUiText(reader.ReadUnityUiTextField(hudInst, "_interactSubText")) : null,
            IsHelmFlightBarVisible = helmFlightBarVisible,
            HelmStatus = helmFlightBarVisible ? CleanUiText(reader.ReadUnityUiTextField(hudInst, "_helmStatusLabel")) : null,
            HelmPrimarySummary = helmFlightBarVisible ? CleanUiText(reader.ReadUnityUiTextField(hudInst, "_helmPrimarySummaryText")) : null,
            IsDockingHudVisible = dockingHudVisible,
            DockingTelemetry = dockingHudVisible ? CleanUiText(reader.ReadUnityUiTextField(hudInst, "_dockingTelemetryText")) : null,
            QuickActionSlots = reader.ReadStringList(reader.ReadObjectFieldPtr(hudInst, "_quickSlotLabels"), 16),
            RoomNpcNames = npcs,
            RoomAllActorNames = people,
            RecentChatLog = ReadRecentChatLog(reader, hudInst, 25)
        };

        // Modals & Overlays
        AddModalIfRelevant(hud.Modals, ReadLoginModal(hud));
        AddModalIfRelevant(hud.Modals, ReadGenericNpcModal(reader, hudInst));
        AddModalIfRelevant(hud.Modals, ReadTradeModal(reader, hudInst));
        AddModalIfRelevant(hud.Modals, ReadQuestDialogModal(reader, hudInst));
        AddModalIfRelevant(hud.Modals, ReadQuestJournalModal(reader, hudInst));
        AddModalIfRelevant(hud.Modals, ReadSidePanelModal(reader, hudInst, "<QuestionPanel>k__BackingField", "question", "Question Of The Game"));
        AddModalIfRelevant(hud.Modals, ReadSidePanelModal(reader, hudInst, "<CoopPanel>k__BackingField", "coop_desk", "Co-op Desk"));
        AddModalIfRelevant(hud.Modals, ReadCharacterSheetModal(reader, hudInst));
        AddModalIfRelevant(hud.Modals, ReadInventoryModal(reader, hudInst));
        AddModalIfRelevant(hud.Modals, ReadOpsDirectoryModal(reader, hudInst));
        AddModalIfRelevant(hud.Modals, ReadSocialModal(reader, hudInst));
        AddModalIfRelevant(hud.Modals, ReadSceneIntelModal(reader, hudInst));
        AddModalIfRelevant(hud.Modals, ReadSolarMapModal(reader, hudInst));
        AddModalIfRelevant(hud.Modals, ReadGroundChartModal(reader, hudInst));
        AddModalIfRelevant(hud.Modals, ReadDisplayOptionsModal(reader, hudInst));
        AddModalIfRelevant(hud.Modals, ReadSimpleModal(reader, hudInst, "<CommandPalette>k__BackingField", "_modalRoot", "command_palette", "Command Palette"));
        AddModalIfRelevant(hud.Modals, ReadSimpleModal(reader, hudInst, "<KeybindHelp>k__BackingField", "_modalRoot", "keybind_help", "Keybind Help"));
        AddModalIfRelevant(hud.Modals, ReadSimpleModal(reader, hudInst, "<BugReportModal>k__BackingField", "_modalRoot", "bug_report", "Bug Report"));
        AddModalIfRelevant(hud.Modals, ReadArenaLobbyModal(reader, hudInst));
        AddModalIfRelevant(hud.Modals, ReadMindTerminalModal(reader, mindInst));
        AddModalIfRelevant(hud.Modals, ReadContentStudioModal(reader, studioInst));

        return hud;
    }

    /// <summary>
    /// The room in the last view of it, and aboard a ship the kind of compartment. The strip on the screen names the room
    /// only while the player stands at nothing that they can use.
    /// </summary>
    private static string? ReadRoomId(MonoMemoryReader reader, ulong hudInst)
    {
        ulong ops = reader.ReadObjectFieldPtr(hudInst, "<OpsDirectory>k__BackingField");
        ulong room = reader.ReadObjectFieldPtr(ops, "_lastRoomView");
        ulong atlas = reader.ReadObjectFieldPtr(room, "Atlas");
        ulong ambient = reader.ReadObjectFieldPtr(room, "TacSim");
        return NullIfBlank(reader.ReadStringField(atlas, "Entry")) ?? NullIfBlank(reader.ReadStringField(ambient, "RoomTemplateId"));
    }

    private static void AddModalIfRelevant(List<ModalSnapshot> list, ModalSnapshot? modal)
    {
        if (modal != null) list.Add(modal);
    }

    private static ModalSnapshot ReadLoginModal(HudChunk hud) => new()
    {
        Id = "login",
        DisplayName = "Login & Character Select",
        IsOpen = hud.IsLoginOverlayVisible,
        ActiveTab = hud.LoginSubScreen
    };

    private static ModalSnapshot ReadGenericNpcModal(MonoMemoryReader reader, ulong hudInst)
    {
        bool open = reader.IsUnityGameObjectFieldActive(hudInst, "_modalPanel");
        string? header = open ? CleanUiText(reader.ReadUnityUiTextField(hudInst, "_modalHeaderText")) : null;
        string? body = open ? Truncate(CleanUiText(reader.ReadUnityUiTextField(hudInst, "_modalBodyText")), 600) : null;
        return new ModalSnapshot
        {
            Id = "npc_modal",
            DisplayName = "NPC & Dialogue Modal",
            IsOpen = open,
            Title = header,
            BodyPreview = body
        };
    }

    private static ModalSnapshot ReadTradeModal(MonoMemoryReader reader, ulong hudInst)
    {
        bool open = reader.IsUnityGameObjectFieldActive(hudInst, "_tradePanel");
        string? tab = EnumName(TradeTerminalTabNames, reader.ReadInt32Field(hudInst, "<ActiveTradeTab>k__BackingField"));
        Dictionary<string, object?>? extra = null;
        ulong econ = reader.ReadObjectFieldPtr(hudInst, "<EconomyPanels>k__BackingField");
        if (open && MonoMemoryReader.IsValidPtr(econ))
        {
            var openSubs = OpenSubPanels(reader, hudInst, econ, tab);
            if (openSubs.Count > 0)
                extra = new Dictionary<string, object?> { ["openSubPanels"] = openSubs };
        }
        return new ModalSnapshot
        {
            Id = "trade_terminal",
            DisplayName = "Trade & Port Terminal",
            IsOpen = open,
            ActiveTab = tab,
            Title = open ? CleanUiText(reader.ReadUnityUiTextField(hudInst, "_tradeHeaderText")) : null,
            Subtitle = open ? CleanUiText(reader.ReadUnityUiTextField(hudInst, "_tradeCreditsText")) : null,
            Extra = extra
        };
    }

    /// <summary>
    /// The desks that are open on this tab of the trade terminal, the one in front first, and where the tab is a desk with a sidebar its open section. A desk stays open when the
    /// player turns to another tab, where nobody sees it. Of the History desks only one shows, and the others wait behind it.
    /// </summary>
    private static List<string> OpenSubPanels(MonoMemoryReader reader, ulong hudInst, ulong econ, string? tab)
    {
        var open = new List<string>();
        void Add(string name, ulong panel)
        {
            if (reader.IsUnityGameObjectActive(panel)) open.Add(name);
        }
        // One section is open at a time, by the name that the client gives it. Until each section of the prices has its page, their tab shows the older desks.
        ulong desk = tab == "Money" ? reader.ReadObjectFieldPtr(hudInst, "<Money>k__BackingField") : tab == "History" ? reader.ReadObjectFieldPtr(hudInst, "<Prices>k__BackingField") : 0;
        if (MonoMemoryReader.IsValidPtr(desk) && reader.ReadBoolField(desk, "<IsOffered>k__BackingField") == true)
        {
            if (reader.ReadStringField(desk, "<OpenSection>k__BackingField") is { Length: > 0 } shown) open.Add(shown);
        }
        else if (tab == "History")
        {
            ulong front = reader.ReadObjectFieldPtr(econ, "_frontDesk");
            // Without a front desk that is open, the client shows the last of these.
            var desks = new List<(string Name, ulong Panel)>
            {
                ("Vaults", reader.ReadObjectFieldPtr(econ, "_vaultsPanel")),
                ("Assets", reader.ReadObjectFieldPtr(econ, "_assetsPanel")),
                ("TreasuryDesk", reader.ReadObjectFieldPtr(econ, "_treasuryDeskPanel")),
                ("LotInspector", reader.ReadObjectFieldPtr(econ, "_lotInspectorPanel"))
            };
            foreach (var (name, panel) in desks.OrderByDescending(desk => desk.Panel == front)) Add(name, panel);
            Add("PostAsk", reader.ReadObjectFieldPtr(econ, "_postAskPanel"));
            Add("PostBid", reader.ReadObjectFieldPtr(econ, "_postBidPanel"));
        }
        else if (tab == "Industry")
        {
            // The works has one section open at a time, by the name that the client gives it.
            ulong works = reader.ReadObjectFieldPtr(hudInst, "<Works>k__BackingField");
            if (MonoMemoryReader.IsValidPtr(works) && reader.ReadStringField(works, "<OpenSection>k__BackingField") is { Length: > 0 } section) open.Add(section);
        }
        return open;
    }

    private static ModalSnapshot ReadQuestDialogModal(MonoMemoryReader reader, ulong hudInst)
    {
        ulong qj = reader.ReadObjectFieldPtr(hudInst, "<QuestJournal>k__BackingField");
        bool open = MonoMemoryReader.IsValidPtr(qj) && reader.IsUnityGameObjectFieldActive(qj, "_questDialogRoot");
        return new ModalSnapshot
        {
            Id = "quest_dialog",
            DisplayName = "Quest Dialog",
            IsOpen = open,
            Title = open ? CleanUiText(reader.ReadUnityUiTextField(qj, "_dlgTitleText")) : null,
            Subtitle = open ? CleanUiText(reader.ReadUnityUiTextField(qj, "_dlgSubtitleText")) : null
        };
    }

    private static ModalSnapshot ReadQuestJournalModal(MonoMemoryReader reader, ulong hudInst)
    {
        ulong qj = reader.ReadObjectFieldPtr(hudInst, "<QuestJournal>k__BackingField");
        bool open = MonoMemoryReader.IsValidPtr(qj) && reader.IsUnityGameObjectFieldActive(qj, "_modalRoot");
        return new ModalSnapshot
        {
            Id = "quest_journal",
            DisplayName = "Quest Journal",
            IsOpen = open,
            SecondaryHeader = MonoMemoryReader.IsValidPtr(qj) ? CleanUiText(reader.ReadUnityUiTextField(qj, "_trackerHeaderText")) : null
        };
    }

    /// <summary>A side panel that no older field of the HUD names. It has a page as long as it is open.</summary>
    private static ModalSnapshot ReadSidePanelModal(MonoMemoryReader reader, ulong hudInst, string field, string id, string name)
    {
        ulong panel = reader.ReadObjectFieldPtr(hudInst, field);
        ulong page = reader.ReadObjectFieldPtr(panel, "<Page>k__BackingField");
        bool open = MonoMemoryReader.IsValidPtr(page);
        ulong head = open ? reader.ReadObjectFieldPtr(page, "Head") : 0;
        return new ModalSnapshot
        {
            Id = id,
            DisplayName = name,
            IsOpen = open,
            Title = open ? CleanUiText(reader.ReadStringField(head, "Title")) : null,
            Subtitle = open ? CleanUiText(reader.ReadStringField(head, "Line")) : null,
            BodyPreview = open ? Truncate(CleanUiText(reader.ReadUnityUiTextField(panel, "<WordsText>k__BackingField")), 600) : null
        };
    }

    private static ModalSnapshot ReadCharacterSheetModal(MonoMemoryReader reader, ulong hudInst)
    {
        ulong cs = reader.ReadObjectFieldPtr(hudInst, "<CharacterSheet>k__BackingField");
        bool open = MonoMemoryReader.IsValidPtr(cs) && reader.IsUnityGameObjectFieldActive(cs, "_modalRoot");
        return new ModalSnapshot
        {
            Id = "character_sheet",
            DisplayName = "Character & Vessel Sheet",
            IsOpen = open,
            ActiveTab = MonoMemoryReader.IsValidPtr(cs) ? EnumName(CharacterSheetTabNames, reader.ReadInt32Field(cs, "<ActiveTab>k__BackingField")) : null,
            Title = open ? CleanUiText(reader.ReadUnityUiTextField(cs, "_titleText")) : null,
            Subtitle = open ? CleanUiText(reader.ReadUnityUiTextField(cs, "_subtitleText")) : null
        };
    }

    private static ModalSnapshot ReadInventoryModal(MonoMemoryReader reader, ulong hudInst)
    {
        ulong inv = reader.ReadObjectFieldPtr(hudInst, "<InventoryModal>k__BackingField");
        bool open = MonoMemoryReader.IsValidPtr(inv) && reader.IsUnityGameObjectFieldActive(inv, "_modalRoot");
        Dictionary<string, object?>? extra = null;
        if (open)
        {
            extra = new Dictionary<string, object?>
            {
                ["categoryFilter"] = EnumName(InventoryFilterNames, reader.ReadInt32Field(inv, "_activeFilter")),
                ["sortMode"] = EnumName(InventorySortNames, reader.ReadInt32Field(inv, "_sortMode")),
                ["inspectorTitle"] = CleanUiText(reader.ReadUnityUiTextField(inv, "_inspectorTitleText")),
                ["inspectorSubtitle"] = CleanUiText(reader.ReadUnityUiTextField(inv, "_inspectorSubtitleText"))
            };
        }
        return new ModalSnapshot
        {
            Id = "inventory",
            DisplayName = "Cargo Hold & Inventory",
            IsOpen = open,
            Title = open ? CleanUiText(reader.ReadUnityUiTextField(inv, "_titleText")) : null,
            Extra = extra
        };
    }

    private static ModalSnapshot ReadOpsDirectoryModal(MonoMemoryReader reader, ulong hudInst)
    {
        ulong ops = reader.ReadObjectFieldPtr(hudInst, "<OpsDirectory>k__BackingField");
        bool open = MonoMemoryReader.IsValidPtr(ops) && reader.IsUnityGameObjectFieldActive(ops, "_modalRoot");
        return new ModalSnapshot
        {
            Id = "ops_directory",
            DisplayName = "Nav & Ops Directory",
            IsOpen = open,
            ActiveTab = MonoMemoryReader.IsValidPtr(ops) ? EnumName(OpsDirectoryTabNames, reader.ReadInt32Field(ops, "<ActiveTab>k__BackingField")) : null,
            Title = open ? CleanUiText(reader.ReadUnityUiTextField(ops, "_modalTitleText")) : null
        };
    }

    private static ModalSnapshot ReadSocialModal(MonoMemoryReader reader, ulong hudInst)
    {
        ulong soc = reader.ReadObjectFieldPtr(hudInst, "<SocialModal>k__BackingField");
        bool open = MonoMemoryReader.IsValidPtr(soc) && reader.IsUnityGameObjectFieldActive(soc, "_modalRoot");
        return new ModalSnapshot
        {
            Id = "social_mail",
            DisplayName = "Social & Mail",
            IsOpen = open,
            ActiveTab = MonoMemoryReader.IsValidPtr(soc) ? EnumName(SocialModalTabNames, reader.ReadInt32Field(soc, "<ActiveTab>k__BackingField")) : null,
            Title = open ? CleanUiText(reader.ReadUnityUiTextField(soc, "_headerText")) : null,
            SecondaryHeader = open ? CleanUiText(reader.ReadUnityUiTextField(soc, "_activeChanHeaderText")) : null
        };
    }

    private static ModalSnapshot ReadSceneIntelModal(MonoMemoryReader reader, ulong hudInst)
    {
        ulong sc = reader.ReadObjectFieldPtr(hudInst, "<SceneIntelModal>k__BackingField");
        bool open = MonoMemoryReader.IsValidPtr(sc) && reader.IsUnityGameObjectFieldActive(sc, "_modalRoot");
        return new ModalSnapshot
        {
            Id = "scene_intel",
            DisplayName = "Scene & Intel",
            IsOpen = open,
            ActiveTab = MonoMemoryReader.IsValidPtr(sc) ? EnumName(SceneIntelTabNames, reader.ReadInt32Field(sc, "<ActiveTab>k__BackingField")) : null,
            Title = open ? CleanUiText(reader.ReadUnityUiTextField(sc, "_sceneTitleText")) : null
        };
    }

    private static ModalSnapshot ReadSolarMapModal(MonoMemoryReader reader, ulong hudInst)
    {
        ulong map = reader.ReadObjectFieldPtr(hudInst, "<SolarMap>k__BackingField");
        bool open = MonoMemoryReader.IsValidPtr(map) && reader.IsUnityGameObjectFieldActive(map, "_overlay");
        return new ModalSnapshot
        {
            Id = "solar_map",
            DisplayName = "Solar System Map",
            IsOpen = open,
            Extra = open ? new Dictionary<string, object?> { ["zoneFilter"] = EnumName(OrbitalZoneFilterNames, reader.ReadInt32Field(map, "<ClusterZoneFilter>k__BackingField")) } : null
        };
    }

    private static ModalSnapshot ReadGroundChartModal(MonoMemoryReader reader, ulong hudInst)
    {
        ulong chart = reader.ReadObjectFieldPtr(hudInst, "<GroundChart>k__BackingField");
        bool open = MonoMemoryReader.IsValidPtr(chart) && reader.IsUnityGameObjectFieldActive(chart, "_overlay");
        return new ModalSnapshot
        {
            Id = "ground_chart",
            DisplayName = "Ground Chart",
            IsOpen = open,
            Extra = open ? new Dictionary<string, object?> { ["siteFilter"] = EnumName(GroundSiteFilterNames, reader.ReadInt32Field(chart, "_siteFilter")) } : null
        };
    }

    private static ModalSnapshot ReadDisplayOptionsModal(MonoMemoryReader reader, ulong hudInst)
    {
        ulong opt = reader.ReadObjectFieldPtr(hudInst, "<DisplayOptions>k__BackingField");
        bool open = MonoMemoryReader.IsValidPtr(opt) && reader.IsUnityGameObjectFieldActive(opt, "_modalOverlay");
        return new ModalSnapshot
        {
            Id = "display_options",
            DisplayName = "Display & Options",
            IsOpen = open,
            ActiveTab = MonoMemoryReader.IsValidPtr(opt) ? EnumName(DisplayOptionsTabNames, reader.ReadInt32Field(opt, "<ActiveTab>k__BackingField")) : null,
            Extra = open ? new Dictionary<string, object?>
            {
                ["displayMode"] = EnumName(DisplayModeNames, reader.ReadInt32Field(opt, "_selectedMode")),
                ["hudDensity"] = EnumName(HudDensityNames, reader.ReadStaticInt32Field(opt, "<CurrentHudDensity>k__BackingField"))
            } : null
        };
    }

    private static ModalSnapshot ReadSimpleModal(MonoMemoryReader reader, ulong hudInst, string propField, string rootField, string id, string displayName)
    {
        ulong obj = reader.ReadObjectFieldPtr(hudInst, propField);
        bool open = MonoMemoryReader.IsValidPtr(obj) && reader.IsUnityGameObjectFieldActive(obj, rootField);
        return new ModalSnapshot { Id = id, DisplayName = displayName, IsOpen = open };
    }

    private static ModalSnapshot ReadArenaLobbyModal(MonoMemoryReader reader, ulong hudInst)
    {
        ulong ov = reader.ReadObjectFieldPtr(hudInst, "<Overlays>k__BackingField");
        bool open = MonoMemoryReader.IsValidPtr(ov) && reader.IsUnityGameObjectFieldActive(ov, "_arenaLobbyModal");
        return new ModalSnapshot
        {
            Id = "arena_lobby",
            DisplayName = "Arena Simulator Lobby",
            IsOpen = open,
            Title = open ? CleanUiText(reader.ReadUnityUiTextField(ov, "_arenaLobbyTitleText")) : null
        };
    }

    private static ModalSnapshot ReadMindTerminalModal(MonoMemoryReader reader, ulong mindInst)
    {
        bool open = MonoMemoryReader.IsValidPtr(mindInst) && reader.IsUnityGameObjectFieldActive(mindInst, "_windowRoot");
        return new ModalSnapshot
        {
            Id = "mind_terminal",
            DisplayName = "Minds & Sealing Terminal",
            IsOpen = open,
            ActiveTab = MonoMemoryReader.IsValidPtr(mindInst)
                ? EnumName(MindTerminalTabNames, reader.ReadInt32Field(mindInst, "<ActiveTab>k__BackingField"))
                : null
        };
    }

    private static ModalSnapshot ReadContentStudioModal(MonoMemoryReader reader, ulong studioInst)
    {
        bool open = MonoMemoryReader.IsValidPtr(studioInst) && reader.IsUnityGameObjectFieldActive(studioInst, "_windowRoot");
        return new ModalSnapshot
        {
            Id = "content_studio",
            DisplayName = "Content Studio",
            IsOpen = open,
            ActiveTab = MonoMemoryReader.IsValidPtr(studioInst)
                ? EnumName(ContentStudioTabNames, reader.ReadInt32Field(studioInst, "<ActiveTab>k__BackingField"))
                : null,
            Title = open ? CleanUiText(reader.ReadUnityUiTextField(studioInst, "_docHeaderText")) : null,
            Subtitle = open ? CleanUiText(reader.ReadUnityUiTextField(studioInst, "_inspectorTitleText")) : null,
            Extra = open ? new Dictionary<string, object?> { ["showRawJson"] = reader.ReadBoolField(studioInst, "<ShowRawJson>k__BackingField") } : null
        };
    }

    private static PanelsChunk ExtractPanels(MonoMemoryReader reader, ulong wsInst, ulong hudInst, ulong mindInst, List<string> warnings)
    {
        var panels = new PanelsChunk();

        if (MonoMemoryReader.IsValidPtr(wsInst))
        {
            ulong activeChar = reader.ReadObjectFieldPtr(wsInst, "<ActiveCharacter>k__BackingField");
            ulong activeAuth = reader.ReadObjectFieldPtr(wsInst, "_activeAuth");

            ulong panelFeeds = reader.ReadObjectFieldPtr(wsInst, "_panelFeeds");
            var panelFeedsMap = reader.ReadStringPtrDictionary(panelFeeds, MaxPanelFeeds);
            if (reader.CountEntries(panelFeeds) > panelFeedsMap.Count)
                warnings.Add($"Only {panelFeedsMap.Count} of {reader.CountEntries(panelFeeds)} panel feeds were read.");
            var advertised = reader.ReadStringHashSet(reader.ReadObjectFieldPtr(wsInst, "_advertisedPanels"), 256);
            advertised.Sort(StringComparer.Ordinal);
            panels.AdvertisedPanels = advertised;

            foreach (var kv in panelFeedsMap.OrderBy(k => k.Key, StringComparer.Ordinal))
            {
                try
                {
                    panels.PanelFeeds[kv.Key] = reader.ReadTacSimJsonNode(kv.Value);
                }
                catch (Exception ex)
                {
                    warnings.Add($"Failed reading panelFeed '{kv.Key}': {ex.Message}");
                }
            }

            ReadPortFeeds(reader, wsInst, panels, warnings);

            ulong offers = reader.ReadObjectFieldPtr(wsInst, "<Offers>k__BackingField");
            if (MonoMemoryReader.IsValidPtr(offers))
            {
                panels.Offers = new JsonObject
                {
                    ["offers"] = reader.SerializeManagedObject(reader.ReadObjectFieldPtr(offers, "_offers")),
                    ["dismissed"] = reader.SerializeManagedObject(reader.ReadObjectFieldPtr(offers, "_dismissed"))
                };
            }

            panels.Connection = new ConnectionSnapshot
            {
                ConnectedServer = NullIfBlank(reader.ReadStringField(wsInst, "<ConnectedServer>k__BackingField")),
                BaseHttpUrl = MonoMemoryReader.IsValidPtr(activeAuth)
                    ? NullIfBlank(reader.ReadStringField(activeAuth, "BaseHttpUrl"))
                    : null,
                State = EnumName(ConnectionStateNames, reader.ReadInt32Field(wsInst, "<State>k__BackingField")),
                LastSeq = reader.ReadUInt64Field(wsInst, "_lastSeq") ?? 0,
                ActiveCharacterId = MonoMemoryReader.IsValidPtr(activeChar) ? NullIfBlank(reader.ReadStringField(activeChar, "Id")) : null,
                ActiveCharacterName = MonoMemoryReader.IsValidPtr(activeChar) ? NullIfBlank(reader.ReadStringField(activeChar, "Name")) : null,
                PanelFeedCount = panels.PanelFeeds.Count
            };
        }
        else
        {
            warnings.Add("MushWsClient.LatestInstance is null; panelFeeds unavailable.");
        }

        if (MonoMemoryReader.IsValidPtr(hudInst))
        {
            // OpsDirectory._lastRoomView (MushRoomView)
            ulong ops = reader.ReadObjectFieldPtr(hudInst, "<OpsDirectory>k__BackingField");
            ulong roomViewPtr = MonoMemoryReader.IsValidPtr(ops) ? reader.ReadObjectFieldPtr(ops, "_lastRoomView") : 0;
            if (MonoMemoryReader.IsValidPtr(roomViewPtr))
                panels.RoomView = reader.SerializeManagedObject(roomViewPtr, maxDepth: 5);

            // QuestJournal.LatestPanel (MushQuestsPanel)
            ulong qj = reader.ReadObjectFieldPtr(hudInst, "<QuestJournal>k__BackingField");
            ulong questsPanelPtr = MonoMemoryReader.IsValidPtr(qj) ? reader.ReadObjectFieldPtr(qj, "<LatestPanel>k__BackingField") : 0;
            if (MonoMemoryReader.IsValidPtr(questsPanelPtr))
                panels.QuestsPanel = reader.SerializeManagedObject(questsPanelPtr, maxDepth: 5);

            // _boundTradeState (TacSimTradeAndShipState)
            ulong tradeStatePtr = reader.ReadObjectFieldPtr(hudInst, "_boundTradeState");
            if (MonoMemoryReader.IsValidPtr(tradeStatePtr))
                panels.TradeAndShipState = reader.SerializeManagedObject(tradeStatePtr, maxDepth: 4, skipFieldNames: TradeStateSkipFields);

            panels.ServerRequest = reader.SerializeManagedObject(reader.ReadObjectFieldPtr(hudInst, "_activeServerRequest"));
            panels.PlanDraft = reader.SerializeManagedObject(reader.ReadObjectFieldPtr(hudInst, "_planDraft"));
            if (panels.PlanDraft is JsonObject plan && plan["state"] is JsonValue state && state.TryGetValue(out int stage))
                plan["state"] = EnumName(PlanStageNames, stage);

            ulong soc = reader.ReadObjectFieldPtr(hudInst, "<SocialModal>k__BackingField");
            if (MonoMemoryReader.IsValidPtr(soc))
            {
                panels.Social = new JsonObject
                {
                    ["who"] = reader.SerializeManagedObject(reader.ReadObjectFieldPtr(soc, "_whoEntries")),
                    ["mailFolder"] = reader.ReadStringField(soc, "_activeMailFolder"),
                    ["channel"] = reader.ReadStringField(soc, "_selectedChannelName")
                };
            }
        }

        if (MonoMemoryReader.IsValidPtr(mindInst))
        {
            panels.MindWorkshop = new JsonObject
            {
                ["library"] = reader.SerializeManagedObject(reader.ReadObjectFieldPtr(mindInst, "_libraryNames")),
                ["loadedMindName"] = reader.ReadStringField(mindInst, "<LoadedMindName>k__BackingField"),
                ["loadedDraft"] = reader.ReadTacSimJsonNode(reader.ReadObjectFieldPtr(mindInst, "<LoadedDraft>k__BackingField")),
                ["statusBanner"] = reader.ReadStringField(mindInst, "<StatusBanner>k__BackingField"),
                ["diagnostics"] = reader.SerializeManagedObject(reader.ReadObjectFieldPtr(mindInst, "_lastDiagnostics")),
                ["reports"] = reader.SerializeManagedObject(reader.ReadObjectFieldPtr(mindInst, "_lastReports"))
            };
        }

        return panels;
    }

    /// <summary>
    /// The sections of the port feeds. The client hands the answer to such a request to its PortFeedStore, and never
    /// puts it into _panelFeeds.
    /// </summary>
    private static void ReadPortFeeds(MonoMemoryReader reader, ulong wsInst, PanelsChunk panels, List<string> warnings)
    {
        ulong store = reader.ReadObjectFieldPtr(wsInst, "<PortFeeds>k__BackingField");
        var rows = reader.ReadObjectPtrList(reader.ReadObjectFieldPtr(store, "_slots"))
            .Select(slot => (Slot: slot, Row: new PortFeedSnapshot
            {
                Feed = reader.ReadStringField(slot, "Feed") ?? string.Empty,
                Section = NullIfBlank(reader.ReadStringField(slot, "Section")),
                Shown = reader.ReadInt32Field(slot, "Shown") ?? 0
            }))
            .OrderByDescending(row => row.Row.Shown > 0)
            .ToList();
        if (rows.Count > MaxPortFeedSlots)
        {
            warnings.Add($"Only {MaxPortFeedSlots} of {rows.Count} sections of the port feeds were read.");
            rows.RemoveRange(MaxPortFeedSlots, rows.Count - MaxPortFeedSlots);
        }

        // An answer holds the data of all the sections that were asked for at once. Its header is written once, without them.
        var sections = rows.ToLookup(row => row.Row.Feed, row => row.Row.Section ?? string.Empty);
        var answers = new Dictionary<ulong, string>();
        foreach (var (slot, row) in rows)
        {
            try
            {
                if (reader.ReadTacSimJsonNode(reader.ReadObjectFieldPtr(slot, "Params")) is JsonObject { Count: > 0 } queryParams)
                    row.Params = queryParams;
                ulong view = reader.ReadObjectFieldPtr(slot, "View");
                row.State = EnumName(PortSectionStateNames, reader.ReadInt32Field(view, "State"));
                row.Old = reader.ReadBoolField(view, "Old") ?? false;
                row.Trouble = NullIfBlank(reader.ReadStringField(view, "Trouble"));
                ulong data = reader.ReadObjectFieldPtr(view, "Data");
                row.Data = reader.ReadTacSimJsonNode(data);
                ulong frame = reader.ReadObjectFieldPtr(view, "Frame");
                if (MonoMemoryReader.IsValidPtr(frame) && frame != data)
                {
                    if (!answers.TryGetValue(frame, out string? key))
                    {
                        answers[frame] = key = $"{row.Feed}#{answers.Count + 1}";
                        panels.PortFeedAnswers[key] = reader.ReadTacSimJsonNode(frame, skipKeys: sections[row.Feed].ToHashSet());
                    }
                    row.Answer = key;
                }
            }
            catch (Exception ex)
            {
                warnings.Add($"Failed reading port feed '{row.Key}': {ex.Message}");
            }
            panels.PortFeeds.Add(row);
        }
    }

    /// <summary>The newest lines of the log, each with its tab. The log holds what a line is, and its tab follows from that.</summary>
    private static List<ChatLogEntrySnapshot> ReadRecentChatLog(MonoMemoryReader reader, ulong hudInst, int maxEntries)
    {
        var result = new List<ChatLogEntrySnapshot>();
        ulong log = reader.ReadObjectFieldPtr(hudInst, "<CommsLog>k__BackingField");
        var (arr, total) = reader.ReadListArray(reader.ReadObjectFieldPtr(log, "_lines"));
        if (total == 0) return result;

        // List<(TacSimLogLine line, string shown)>. The offsets of the fields of a value count its header, which it has not here.
        ulong pair = reader.ReadU64(reader.GetObjectClass(arr));
        int stride = reader.GetInstanceSize(pair) - 0x10;
        var ofPair = reader.GetFields(pair);
        if (stride <= 0 || !ofPair.TryGetValue("Item1", out var line) || !ofPair.TryGetValue("Item2", out var shown)) return result;
        ulong lineCls = line.TypeDataPtr;
        if (reader.ReadFieldOffset(lineCls, "Source") is not { } source || reader.ReadFieldOffset(lineCls, "Topic") is not { } topic) return result;

        for (int i = Math.Max(0, total - maxEntries); i < total; i++)
        {
            ulong at = arr + (ulong)reader.Offsets.ArrayDataOffset + (ulong)i * (ulong)stride - 0x10;
            string? clean = CleanUiText(reader.ReadMonoString(reader.ReadU64(at + shown.Offset)));
            if (string.IsNullOrEmpty(clean)) continue;
            result.Add(new ChatLogEntrySnapshot
            {
                Tab = TabOfLine(EnumName(LogSourceNames, reader.ReadU8(at + line.Offset - 0x10 + source)), reader.ReadMonoString(reader.ReadU64(at + line.Offset - 0x10 + topic))),
                Line = clean
            });
        }
        return result;
    }

    /// <summary>`TacSimLogLine.Tab` of the client.</summary>
    internal static string TabOfLine(string? source, string? topic) => source switch
    {
        "Room" or "Way" or "QuestWay" or "Speech" or "Weather" => "Local",
        "Page" or "Ooc" or "Channel" or "Mail" => "Comms",
        "Fight" or "Cockpit" => "Combat",
        "System" when topic is "channel" or "page" => "Comms",
        "System" when topic == "whisper" => "Local",
        _ => "System"
    };

    /// <summary>The people of the last frame of the room: those of the game who are awake, and all of them with the players.</summary>
    private static (List<string> Npcs, List<string> All) ReadRoomPeople(MonoMemoryReader reader, ulong hudInst)
    {
        var (npcs, all) = (new List<string>(), new List<string>());
        ulong ops = reader.ReadObjectFieldPtr(hudInst, "<OpsDirectory>k__BackingField");
        ulong room = reader.ReadObjectFieldPtr(ops, "_lastRoomView");
        var ofGame = reader.ReadStringHashSet(reader.ReadObjectFieldPtr(room, "NpcIds"));
        var asleep = reader.ReadStringHashSet(reader.ReadObjectFieldPtr(room, "DormantNpcIds"));
        var players = reader.ReadStringHashSet(reader.ReadObjectFieldPtr(room, "PlayerIds"));
        foreach (ulong who in reader.ReadObjectPtrList(reader.ReadObjectFieldPtr(room, "Contents")))
        {
            string? id = reader.ReadStringField(who, "Id"), name = NullIfBlank(reader.ReadStringField(who, "Name"));
            if (id == null || name == null) continue;
            bool isOfGame = ofGame.Contains(id);
            if ((isOfGame || players.Contains(id)) && all.Count < 64) all.Add(name);
            if (isOfGame && !asleep.Contains(id) && npcs.Count < 64) npcs.Add(name);
        }
        return (npcs, all);
    }

    [GeneratedRegex(@"\s+(?:\||[Il])\s+(?=Room:|Ship:|Sector:|Site:|Arena:)", RegexOptions.IgnoreCase)]
    private static partial Regex ContextStripSeparatorRegex();

    public static (string? stage, string? roomId) ParseContextFocusStrip(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return (null, null);
        // Normalize OCR pipe-as-I/l glitches before "Room:" etc.
        string normalized = ContextStripSeparatorRegex().Replace(text, " | ");
        string? stage = null;
        string? roomId = null;
        var parts = normalized.Split('|', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length >= 1) stage = parts[0];
        foreach (var part in parts)
        {
            if (part.StartsWith("Room:", StringComparison.OrdinalIgnoreCase))
            {
                string rawRoom = part["Room:".Length..].Trim();
                // Repair common OCR 'I' for 'l' in lowercase snake_case room IDs (e.g. room.c03_arrivaIs -> room.c03_arrivals)
                roomId = rawRoom.Replace('I', 'l').ToLowerInvariant();
            }
        }
        return (stage, roomId);
    }

    private static BuildManifestInfo? TryReadBuildManifest(string? exePath)
    {
        if (string.IsNullOrEmpty(exePath)) return null;
        try
        {
            string? dir = Path.GetDirectoryName(exePath);
            if (string.IsNullOrEmpty(dir)) return null;
            string manifestPath = Path.Combine(dir, "build-manifest.json");
            if (!File.Exists(manifestPath)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(manifestPath));
            var r = doc.RootElement;
            return new BuildManifestInfo
            {
                Product = GetJsonStr(r, "product"),
                Target = GetJsonStr(r, "target"),
                Commit = GetJsonStr(r, "commit"),
                ShortCommit = GetJsonStr(r, "short_commit"),
                Branch = GetJsonStr(r, "branch"),
                UnityVersion = GetJsonStr(r, "unity_version"),
                BuiltAtUtc = GetJsonStr(r, "built_at_utc")
            };
        }
        catch
        {
            return null;
        }
    }

    private static string? GetJsonStr(JsonElement root, string prop) =>
        root.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.String ? el.GetString() : null;

    private static string? EnumName(string[] names, int? value) =>
        value.HasValue && value.Value >= 0 && value.Value < names.Length ? names[value.Value] : value?.ToString();

    public static string? CleanUiText(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return null;
        string stripped = UnityRichTextRegex().Replace(raw, string.Empty).Trim();
        return string.IsNullOrWhiteSpace(stripped) ? null : stripped;
    }

    private static string? NullIfBlank(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();

    private static string? Truncate(string? s, int maxLen) =>
        s == null || s.Length <= maxLen ? s : s[..maxLen] + "...";
}
