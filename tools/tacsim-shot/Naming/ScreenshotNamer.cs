using System.Text;
using System.Text.RegularExpressions;
using TacSimShot.Memory;
using TacSimShot.Models;

namespace TacSimShot.Naming;

public sealed record NamingDecision(
    string FileName,
    string Slug,
    string HumanTitle,
    string Location,
    string? RoomId,
    string? Stage,
    string ActiveScreen,
    List<string> OpenModals,
    Dictionary<string, string> ActiveTabs,
    List<string> Tags,
    string NamingSource);

/// <summary>
/// Infers concise, deterministic, human-readable screenshot names and tags from live TacSim
/// memory state (primary) and WinRT OCR + Computer Vision layout analysis (cross-check / fallback).
/// </summary>
public static partial class ScreenshotNamer
{
    private static readonly string[] ModalPriority =
    [
        "login",
        "content_studio",
        "mind_terminal",
        "bug_report",
        "command_palette",
        "keybind_help",
        "display_options",
        "quest_dialog",
        "npc_modal",
        "trade_terminal",
        "character_sheet",
        "inventory",
        "quest_journal",
        "ops_directory",
        "social_mail",
        "scene_intel",
        "solar_map",
        "ground_chart",
        "arena_lobby"
    ];

    [GeneratedRegex(@"\s*\[FLOOR\s+\d+\]\s*$", RegexOptions.IgnoreCase)]
    private static partial Regex FloorSuffixRegex();

    [GeneratedRegex(@"^\[[^\]]+\]\s*")]
    private static partial Regex LeadingBracketTagRegex();

    public static NamingDecision Infer(int sequence, HudChunk? hud, VisionChunk? vision)
    {
        var tags = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var openModals = new List<string>();
        var activeTabs = new Dictionary<string, string>(StringComparer.Ordinal);
        bool hasMemory = hud != null;

        // 1. Resolve location (Memory primary -> OCR fallback)
        string rawLocation = FirstNonEmpty(
            hud?.LocationText,
            vision?.InferredLocationOcr,
            "Unknown Location")!;

        string namingSource = hud?.LocationText != null
            ? (vision?.OcrAvailable == true ? "memory+vision" : "memory")
            : (vision?.InferredLocationOcr != null ? "vision-ocr" : "fallback");

        // Resolve stage + roomId (Memory primary -> OCR context strip fallback)
        string? stage = hud?.StageLabel;
        string? roomId = hud?.RoomId;
        if ((stage == null || roomId == null) && !string.IsNullOrWhiteSpace(vision?.InferredContextStripOcr))
        {
            var (ocrStage, ocrRoom) = TacSimStateExtractor.ParseContextFocusStrip(vision.InferredContextStripOcr);
            stage ??= ocrStage;
            roomId ??= ocrRoom;
        }

        if (!string.IsNullOrWhiteSpace(stage)) tags.Add(Slugify(stage, 30));
        if (!string.IsNullOrWhiteSpace(roomId)) tags.Add(roomId.Trim());

        // 2. Collect open modals and active tabs from memory
        ModalSnapshot? primaryModal = null;
        if (hud != null)
        {
            var openList = hud.Modals.Where(m => m.IsOpen).ToList();
            foreach (var m in openList)
            {
                openModals.Add(m.Id);
                tags.Add(m.Id.Replace('_', '-'));
                if (!string.IsNullOrWhiteSpace(m.ActiveTab))
                    activeTabs[m.Id] = m.ActiveTab;
            }

            foreach (string prioId in ModalPriority)
            {
                primaryModal = openList.FirstOrDefault(m => m.Id == prioId);
                if (primaryModal != null) break;
            }
            primaryModal ??= openList.FirstOrDefault();
        }

        // 3. Determine foreground screen / context slug & human label
        string locSlug = Slugify(FloorSuffixRegex().Replace(rawLocation, string.Empty).Trim(), 36);
        string locTitle = ToTitleLabel(FloorSuffixRegex().Replace(rawLocation, string.Empty).Trim());
        string screenSlug;
        string screenTitle;

        if (primaryModal != null)
        {
            (screenSlug, screenTitle) = DescribeModal(primaryModal);
            if (primaryModal.Id == "login")
            {
                locSlug = "login";
                locTitle = "Login";
                rawLocation = "Login";
            }
        }
        else if (hud?.IsDockingHudVisible == true)
        {
            screenSlug = "docking-hud";
            screenTitle = "Docking HUD";
            tags.Add("docking");
        }
        else if (hud?.IsHelmFlightBarVisible == true)
        {
            screenSlug = "helm-flight";
            screenTitle = "Bridge Helm";
            tags.Add("helm");
        }
        else if (hud?.IsArrivalWelcomeVisible == true)
        {
            screenSlug = "welcome-tour";
            screenTitle = "Welcome Tour";
            tags.Add("welcome-card");
            if (hud.IsRoomQuestBannerVisible) tags.Add("quest-offer");
        }
        else if (hud?.IsInteractBannerVisible == true && !string.IsNullOrWhiteSpace(hud.InteractTitle))
        {
            string targetSlug = Slugify(hud.InteractTitle, 24);
            screenSlug = $"interact-{targetSlug}";
            screenTitle = $"Interact: {hud.InteractTitle}";
            tags.Add("interact-prompt");
        }
        else if (hud?.IsRoomQuestBannerVisible == true && !string.IsNullOrWhiteSpace(hud.RoomQuestBannerText))
        {
            string bannerSummary = ExtractQuestBannerSummary(hud.RoomQuestBannerText);
            screenSlug = $"quest-{Slugify(bannerSummary, 30)}";
            screenTitle = $"Quest Banner ({bannerSummary})";
            tags.Add("quest-banner");
        }
        else if (!hasMemory && vision?.HasVisualModalOverlay == true)
        {
            string modalHint = FirstNonEmpty(vision.InferredModalTitleOcr, "modal")!;
            screenSlug = $"modal-{Slugify(modalHint, 30)}";
            screenTitle = $"Modal: {ToTitleLabel(modalHint)}";
            tags.Add("visual-modal");
        }
        else if (!hasMemory && HasWelcomeCardInOcr(vision))
        {
            screenSlug = "welcome-tour";
            screenTitle = "Welcome Tour";
            tags.Add("welcome-card");
        }
        else if (!string.IsNullOrWhiteSpace(stage))
        {
            screenSlug = Slugify(stage, 26);
            screenTitle = stage.Trim();
        }
        else
        {
            screenSlug = "hud";
            screenTitle = "HUD View";
        }

        if (hud?.IsCinematicHudActive == true)
            tags.Add("cinematic-hud");

        if (string.IsNullOrEmpty(locSlug)) locSlug = "tacsim";
        if (string.IsNullOrEmpty(screenSlug)) screenSlug = "view";

        string combinedSlug = locSlug.Equals(screenSlug, StringComparison.OrdinalIgnoreCase)
            ? locSlug
            : $"{locSlug}_{screenSlug}";

        if (combinedSlug.Length > 84)
            combinedSlug = combinedSlug[..84].TrimEnd('-', '_');

        string fileName = $"{sequence:D3}_{combinedSlug}.png";
        string humanTitle = locTitle.Equals(screenTitle, StringComparison.OrdinalIgnoreCase)
            ? locTitle
            : $"{locTitle} — {screenTitle}";

        return new NamingDecision(
            FileName: fileName,
            Slug: combinedSlug,
            HumanTitle: humanTitle,
            Location: rawLocation,
            RoomId: roomId,
            Stage: stage,
            ActiveScreen: screenSlug,
            OpenModals: openModals,
            ActiveTabs: activeTabs,
            Tags: tags.OrderBy(t => t, StringComparer.Ordinal).ToList(),
            NamingSource: namingSource);
    }

    private static (string slug, string title) DescribeModal(ModalSnapshot m)
    {
        switch (m.Id)
        {
            case "login":
                {
                    string sub = m.ActiveTab ?? "Login";
                    return (Slugify(sub, 24), sub == "CharacterSelect" ? "Character Select" : "Login");
                }
            case "trade_terminal":
                {
                    string tab = m.ActiveTab ?? "Exchange";
                    string subSuffix = "";
                    if (m.Extra != null && m.Extra.TryGetValue("openSubPanels", out object? subObj) &&
                        subObj is List<string> subs && subs.Count > 0)
                    {
                        subSuffix = "-" + Slugify(subs[0], 18);
                    }
                    return ($"trade-{Slugify(tab, 20)}{subSuffix}", $"Trade Terminal ({tab})");
                }
            case "quest_dialog":
                {
                    string qTitle = CleanModalTitle(m.Title);
                    string slug = string.IsNullOrEmpty(qTitle)
                        ? "quest-dialog"
                        : $"quest-dialog-{Slugify(qTitle, 28)}";
                    string title = string.IsNullOrEmpty(qTitle) ? "Quest Dialog" : $"Quest Dialog: {qTitle}";
                    return (slug, title);
                }
            case "npc_modal":
                {
                    string npc = CleanModalTitle(m.Title);
                    string slug = string.IsNullOrEmpty(npc) ? "npc-dialog" : $"npc-{Slugify(npc, 26)}";
                    string title = string.IsNullOrEmpty(npc) ? "NPC Dialog" : $"NPC: {npc}";
                    return (slug, title);
                }
            case "character_sheet":
                {
                    string tab = m.ActiveTab ?? "Pilot";
                    return ($"sheet-{Slugify(tab, 20)}", $"Character Sheet ({tab})");
                }
            case "quest_journal":
                {
                    string tab = m.ActiveTab ?? "Quests";
                    return ($"journal-{Slugify(tab, 20)}", $"Quest Journal ({tab})");
                }
            case "ops_directory":
                {
                    string tab = m.ActiveTab ?? "DeckDirectory";
                    return ($"nav-{Slugify(tab, 20)}", $"Nav Directory ({tab})");
                }
            case "social_mail":
                {
                    string tab = m.ActiveTab ?? "OnlineWho";
                    return ($"social-{Slugify(tab, 20)}", $"Social & Mail ({tab})");
                }
            case "scene_intel":
                {
                    string tab = m.ActiveTab ?? "RpScene";
                    return ($"intel-{Slugify(tab, 20)}", $"Scene & Intel ({tab})");
                }
            case "display_options":
                {
                    string tab = m.ActiveTab ?? "Display";
                    return ($"options-{Slugify(tab, 20)}", $"Options ({tab})");
                }
            case "mind_terminal":
                {
                    string tab = m.ActiveTab ?? "Market";
                    return ($"minds-{Slugify(tab, 22)}", $"Minds Terminal ({tab})");
                }
            case "content_studio":
                {
                    string tab = m.ActiveTab ?? "Stations";
                    return ($"studio-{Slugify(tab, 22)}", $"Content Studio ({tab})");
                }
            default:
                {
                    string baseSlug = m.Id.Replace('_', '-');
                    string tabPart = string.IsNullOrWhiteSpace(m.ActiveTab) ? string.Empty : "-" + Slugify(m.ActiveTab, 18);
                    string title = string.IsNullOrWhiteSpace(m.ActiveTab)
                        ? m.DisplayName
                        : $"{m.DisplayName} ({m.ActiveTab})";
                    return (baseSlug + tabPart, title);
                }
        }
    }

    private static string ExtractQuestBannerSummary(string banner)
    {
        string cleaned = LeadingBracketTagRegex().Replace(banner.Trim(), string.Empty);
        int dashIdx = cleaned.IndexOf('—');
        if (dashIdx >= 0 && dashIdx + 1 < cleaned.Length)
            cleaned = cleaned[(dashIdx + 1)..].Trim();
        int stepIdx = cleaned.IndexOf("[Step", StringComparison.OrdinalIgnoreCase);
        if (stepIdx > 0)
            cleaned = cleaned[..stepIdx].Trim();
        if (cleaned.StartsWith("OFFER:", StringComparison.OrdinalIgnoreCase))
            cleaned = cleaned["OFFER:".Length..].Trim();
        return string.IsNullOrWhiteSpace(cleaned) ? "offer" : cleaned;
    }

    private static string CleanModalTitle(string? raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return string.Empty;
        string s = LeadingBracketTagRegex().Replace(raw.Trim(), string.Empty);
        int stepIdx = s.IndexOf("[Step", StringComparison.OrdinalIgnoreCase);
        if (stepIdx > 0) s = s[..stepIdx].Trim();
        return s.Trim();
    }

    private static bool HasWelcomeCardInOcr(VisionChunk? vision)
    {
        if (vision == null) return false;
        return vision.OcrLines.Any(l =>
            l.Zone == "bottom_center_welcome" &&
            (l.Text.Contains("WELCOME", StringComparison.OrdinalIgnoreCase) ||
             l.Text.Contains("START TOUR", StringComparison.OrdinalIgnoreCase)));
    }

    public static string Slugify(string input, int maxLength = 40)
    {
        if (string.IsNullOrWhiteSpace(input)) return string.Empty;
        string trimmed = input.Trim();
        var sb = new StringBuilder(trimmed.Length + 8);
        bool prevDash = false;
        char prevRaw = '\0';

        for (int i = 0; i < trimmed.Length; i++)
        {
            char raw = trimmed[i];
            char c = char.ToLowerInvariant(raw);
            if ((c >= 'a' && c <= 'z') || (c >= '0' && c <= '9'))
            {
                // Split PascalCase / camelCase transitions (e.g. LotInspector -> lot-inspector, CharacterSelect -> character-select)
                bool camelBoundary =
                    i > 0 &&
                    char.IsUpper(raw) &&
                    (char.IsLower(prevRaw) ||
                     (char.IsUpper(prevRaw) && i + 1 < trimmed.Length && char.IsLower(trimmed[i + 1])));
                if (camelBoundary && !prevDash && sb.Length > 0)
                    sb.Append('-');

                sb.Append(c);
                prevDash = false;
            }
            else if (c == '&')
            {
                if (!prevDash && sb.Length > 0) sb.Append('-');
                sb.Append("and-");
                prevDash = true;
            }
            else if (!prevDash && sb.Length > 0)
            {
                sb.Append('-');
                prevDash = true;
            }
            prevRaw = raw;
        }
        string slug = sb.ToString().Trim('-');
        if (slug.Length > maxLength)
            slug = slug[..maxLength].TrimEnd('-');
        return slug;
    }

    private static string ToTitleLabel(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) return "TacSim";
        // Convert ALL CAPS headers like "PORT WATCH ARRIVALS" to readable Title Case
        bool allUpper = raw.Any(char.IsLetter) && raw.Where(char.IsLetter).All(char.IsUpper);
        if (!allUpper) return raw.Trim();
        var words = raw.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        for (int i = 0; i < words.Length; i++)
        {
            string w = words[i];
            if (w is "NPC" or "HUD" or "OOC" or "IC" or "CO-OP")
                continue;
            words[i] = char.ToUpperInvariant(w[0]) + (w.Length > 1 ? w[1..].ToLowerInvariant() : string.Empty);
        }
        return string.Join(" ", words);
    }

    private static string? FirstNonEmpty(params string?[] candidates) =>
        candidates.FirstOrDefault(s => !string.IsNullOrWhiteSpace(s));
}
