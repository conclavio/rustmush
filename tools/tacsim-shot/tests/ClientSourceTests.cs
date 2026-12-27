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
        ("ChatLogTab", TacSimStateExtractor.ChatLogTabNames),
        ("TradeTerminalTab", TacSimStateExtractor.TradeTerminalTabNames),
        ("CharacterSheetTab", TacSimStateExtractor.CharacterSheetTabNames),
        ("OpsDirectoryTab", TacSimStateExtractor.OpsDirectoryTabNames),
        ("SocialModalTab", TacSimStateExtractor.SocialModalTabNames),
        ("SceneIntelTab", TacSimStateExtractor.SceneIntelTabNames),
        ("TacSimOptionsTab", TacSimStateExtractor.DisplayOptionsTabNames),
        ("MindTerminalTab", TacSimStateExtractor.MindTerminalTabNames),
        ("ContentStudioTab", TacSimStateExtractor.ContentStudioTabNames),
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

    /// <summary>The members of an enum of the client, which count from 0.</summary>
    private static string[]? EnumOf(string name)
    {
        var body = Sources.Value.Select(text => Regex.Match(text, $@"\benum {name}\b[^{{]*\{{([^}}]*)\}}")).FirstOrDefault(m => m.Success);
        if (body == null) return null;
        string plain = Regex.Replace(body.Groups[1].Value, @"//.*", string.Empty);
        return plain.Split(',').Select(member => member.Split('=')[0].Trim()).Where(member => member.Length > 0).ToArray();
    }
}
