using System.Reflection;
using System.Runtime.CompilerServices;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSimShot.Memory;

namespace TacSimShot.Tests;

/// <summary>
/// Compares the names that the tool looks up with the source of the Unity client: the one of this checkout, or the
/// folder in TACSIM_CLIENT_SOURCE (a `Scripts/Runtime` folder).
/// </summary>
[TestFixture]
public sealed class ClientSourceTests
{
    private static readonly string ToolRoot = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(ThisFile())!, ".."));
    private static readonly string ClientRoot = Environment.GetEnvironmentVariable("TACSIM_CLIENT_SOURCE") is { Length: > 0 } given
        ? given
        : Path.Combine(ToolRoot, "..", "..", "unity", "Assets", "_TacSim", "Scripts", "Runtime");

    private static readonly Lazy<string[]> Sources = new(() =>
        Directory.Exists(ClientRoot)
            ? Directory.GetFiles(ClientRoot, "*.cs", SearchOption.AllDirectories).Select(File.ReadAllText).ToArray()
            : []);

    /// <summary>The port feeds are in every client that the tool is made for. A checkout without them is older.</summary>
    private static bool IsCurrentClient => Sources.Value.Any(text => text.Contains("class PortFeedStore"));

    private static string ThisFile([CallerFilePath] string path = "") => path;

    private static readonly (string Enum, string[] Names)[] Tables =
    [
        ("TacSimActiveStage", TacSimStateExtractor.StageNames),
        ("ChatLogTab", TacSimStateExtractor.ChatLogTabNames),
        ("LogSource", TacSimStateExtractor.LogSourceNames),
        ("TradeTerminalTab", TacSimStateExtractor.TradeTerminalTabNames),
        ("CharacterSheetTab", TacSimStateExtractor.CharacterSheetTabNames),
        ("OpsDirectoryTab", TacSimStateExtractor.OpsDirectoryTabNames),
        ("SocialModalTab", TacSimStateExtractor.SocialModalTabNames),
        ("SceneIntelTab", TacSimStateExtractor.SceneIntelTabNames),
        ("TacSimOptionsTab", TacSimStateExtractor.DisplayOptionsTabNames),
        ("MindTerminalTab", TacSimStateExtractor.MindTerminalTabNames),
        ("ContentStudioTab", TacSimStateExtractor.ContentStudioTabNames),
        ("PortSectionState", TacSimStateExtractor.PortSectionStateNames),
        ("Stage", TacSimStateExtractor.PlanStageNames),
        ("MushWsConnectionState", TacSimStateExtractor.ConnectionStateNames),
        ("InventoryCategoryFilter", TacSimStateExtractor.InventoryFilterNames),
        ("InventorySortMode", TacSimStateExtractor.InventorySortNames),
        ("OrbitalClusterZoneFilter", TacSimStateExtractor.OrbitalZoneFilterNames),
        ("GroundSiteFilter", TacSimStateExtractor.GroundSiteFilterNames),
        ("TacSimDisplayModeOption", TacSimStateExtractor.DisplayModeNames),
        ("TacSimHudDensityPreset", TacSimStateExtractor.HudDensityNames)
    ];

    [Test]
    public void EnumTables_AreTheEnumsOfTheClient()
    {
        if (Sources.Value.Length == 0) Assert.Ignore($"No client source at {ClientRoot}.");
        Assert.Multiple(() =>
        {
            foreach (var (name, names) in Tables)
            {
                var members = EnumOf(name);
                if (members == null && !IsCurrentClient) continue;
                Assert.That(names, Is.EqualTo(members), name);
            }
        });
    }

    /// <summary>The rule of the client that gives a line of the log its tab, as its source has it.</summary>
    [Test]
    public void TheTabOfALine_IsThatOfTheClient()
    {
        if (!IsCurrentClient) Assert.Ignore($"No client with port feeds at {ClientRoot}.");
        string all = string.Join("\n", Sources.Value);
        string rule = Regex.Match(all, @"public ChatLogTab Tab => Source switch\s*\{(.*?)\};", RegexOptions.Singleline).Groups[1].Value;
        string Word(string constant) => Regex.Match(all, $@"const string {constant.Split('.')[^1]} = ""([^""]+)""").Groups[1].Value;
        var expected = new Dictionary<(string Source, string Topic), string>();
        foreach (Match arm in Regex.Matches(rule, @"^\s*(LogSource[^=]*?)(?: when Topic (?:is|==) ([^=]+?))? => ChatLogTab\.(\w+),", RegexOptions.Multiline))
            foreach (Match source in Regex.Matches(arm.Groups[1].Value, @"LogSource\.(\w+)"))
                foreach (string topic in arm.Groups[2].Success ? arm.Groups[2].Value.Split(" or ").Select(name => Word(name.Trim())) : [string.Empty])
                    expected.Add((source.Groups[1].Value, topic), arm.Groups[3].Value);
        Assert.That(expected, Has.Count.EqualTo(14));
        Assert.That(expected.Keys.Where(key => key.Source == "System").Select(key => key.Topic), Is.EquivalentTo(new[] { "channel", "page", "whisper" }));
        Assert.Multiple(() =>
        {
            foreach (string source in TacSimStateExtractor.LogSourceNames)
                foreach (string topic in new[] { string.Empty, "channel", "page", "whisper", "error" })
                    Assert.That(TacSimStateExtractor.TabOfLine(source, topic),
                        Is.EqualTo(expected.GetValueOrDefault((source, topic)) ?? expected.GetValueOrDefault((source, string.Empty)) ?? "System"), $"{source} {topic}");
        });
    }

    /// <summary>The class of the client that each variable of the extractor points at.</summary>
    private static readonly Dictionary<string, string> ClassOf = new()
    {
        ["hudInst"] = "TacSimHudController",
        ["ownerPtr"] = "TacSimHudController",
        ["hudCls"] = "TacSimHudController",
        ["wsInst"] = "MushWsClient",
        ["wsCls"] = "MushWsClient",
        ["room"] = "MushRoomView",
        ["who"] = "MushObjRef",
        ["bar"] = "TacSimPanelBar",
        ["panel"] = "TacSimSidePanel",
        ["page"] = "TacSimPanelPage",
        ["head"] = "TacSimPanelHead",
        ["log"] = "TacSimCommsLog",
        ["lineCls"] = "TacSimLogLine",
        ["atlas"] = "AtlasRoomAmbient",
        ["ambient"] = "TacSimRoomAmbient",
        ["offers"] = "PanelOffers",
        ["store"] = "PortFeedStore",
        ["slot"] = "Slot",
        ["view"] = "PortSectionView",
        ["activeAuth"] = "MushAuthSession",
        ["activeChar"] = "MushObjRef",
        ["mindInst"] = "TacSimMindTerminal",
        ["mindCls"] = "TacSimMindTerminal",
        ["studioInst"] = "TacSimContentStudioModal",
        ["studioCls"] = "TacSimContentStudioModal",
        ["econ"] = "TacSimEconomyPanels",
        ["works"] = "TacSimWorksTab",
        ["desk"] = "TacSimDeskTab",
        ["qj"] = "TacSimQuestJournal",
        ["cs"] = "TacSimCharacterSheet",
        ["inv"] = "TacSimInventoryModal",
        ["ops"] = "TacSimOpsDirectory",
        ["soc"] = "TacSimSocialAndMailModal",
        ["sc"] = "TacSimSceneAndIntelModal",
        ["map"] = "TacSimSolarSystemMap",
        ["chart"] = "TacSimGroundChartModal",
        ["opt"] = "TacSimDisplayOptions",
        ["ov"] = "TacSimMissionOverlays"
    };

    [Test]
    public void EveryFieldThatIsRead_IsInTheClient()
    {
        if (!IsCurrentClient) Assert.Ignore($"No client with port feeds at {ClientRoot}.");
        string extractor = File.ReadAllText(Path.Combine(ToolRoot, "Memory", "TacSimStateExtractor.cs"));
        var asked = new HashSet<(string Class, string Field, bool Static)>();
        foreach (Match m in Regex.Matches(extractor, """\b((?:Read|Is)\w+)\((?:reader, )?(\w+), "([^"]+)"(?:, "(_\w+)")?"""))
        {
            string method = m.Groups[1].Value, variable = m.Groups[2].Value;
            Assert.That(ClassOf, Contains.Key(variable), $"Tell the test what {variable} is: {m.Value}");
            asked.Add((ClassOf[variable], m.Groups[3].Value, method.StartsWith("ReadStatic", StringComparison.Ordinal)));
            // ReadSimpleModal: the property of the HUD has the name of its class.
            if (m.Groups[4].Success)
                asked.Add(("TacSim" + m.Groups[3].Value.Split('<', '>')[1], m.Groups[4].Value, false));
        }
        Assert.That(asked, Has.Count.GreaterThan(80));
        Assert.Multiple(() =>
        {
            foreach (var (cls, field, isStatic) in asked)
                Assert.That(Declares(cls, field), Is.EqualTo(isStatic ? "static" : "instance"), $"{cls}.{field}");
        });
    }

    [Test]
    public void TheTwinsOfTheTests_HaveTheFieldsOfTheClient()
    {
        if (!IsCurrentClient) Assert.Ignore($"No client with port feeds at {ClientRoot}.");
        const BindingFlags all = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
        Assert.Multiple(() =>
        {
            foreach (var twin in typeof(ClientSourceTests).Assembly.GetTypes().Where(t => (t.IsClass || t.IsValueType && !t.IsEnum) && t.Namespace?.StartsWith("TacSim.") == true && !t.Name.StartsWith('<')))
            {
                foreach (var field in twin.GetFields(all).Where(f => !f.Name.StartsWith("<>")))
                    Assert.That(Declares(twin.Name, field.Name), Is.EqualTo(field.IsStatic ? "static" : "instance"), $"{twin.Name}.{field.Name}");
            }
        });
    }

    /// <summary>"static" or "instance" for a field that a class of the client declares, also as a property, and null for none.</summary>
    private static string? Declares(string cls, string field)
    {
        string name = Regex.Match(field, "^<(.+)>k__BackingField$") is { Success: true } property ? property.Groups[1].Value : field;
        string rest = name == field ? "(;|=[^=>]|,)" : @"\{(?!\s*\n)[^}]*\bget;";
        var line = Sources.Value
            .Select(text => (Text: text, Class: Regex.Match(text, $@"\b(class|struct) {cls}\b")))
            .Where(source => source.Class.Success)
            .Select(source => Regex.Match(source.Text[source.Class.Index..], $@"^\s*(public|private|internal|protected)\b[^\n]*[\s,]{name}\s*{rest}", RegexOptions.Multiline))
            .FirstOrDefault(m => m.Success);
        return line == null ? null : Regex.IsMatch(line.Value, @"\bstatic\b") ? "static" : "instance";
    }

    /// <summary>The members of an enum of the client, which count from 0.</summary>
    private static string[]? EnumOf(string name)
    {
        var body = Sources.Value.Select(text => Regex.Match(text, $@"\benum {name}\b[^{{]*\{{([^}}]*)\}}")).FirstOrDefault(m => m.Success);
        if (body == null) return null;
        string plain = Regex.Replace(body.Groups[1].Value, @"//.*", string.Empty);
        return plain.Split(',').Select(member => member.Split('=')[0].Trim()).Where(member => member.Length > 0).ToArray();
    }
}
