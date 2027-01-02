using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using Object = UnityEngine.Object;

namespace TacSim.Tests
{
    /// <summary>Every key that the client takes stands on its card of the help on `?` (doc 53 unit CL.11).</summary>
    [TestFixture]
    public sealed class TacSimKeyHelpTests
    {
        /// <summary>Where a file takes keys, and the cards that show them: w windows, f on foot, s space, a arena.</summary>
        private static readonly Dictionary<string, string> Cards = new Dictionary<string, string>
        {
            ["OocArenaController.Keys.cs"] = "a",
            ["OocArenaController.Replay.cs"] = "a",
            ["TacSimFight.Acts.cs"] = "a",
            ["TacSimCameraRig.cs"] = "sf",
            ["ThirdPersonPlayerController.cs"] = "f",
            ["TacSimGameCoordinator.cs"] = "w",
            ["SpaceFlightController.cs"] = "s",
            ["SurfaceMiningController.cs"] = "a",
            ["TacSimCommandPalette.cs"] = "f",
            ["TacSimHudController.cs"] = "wfsa",
            ["TacSimTypedLine.cs"] = "wf",
            ["TacSimMindTerminal.cs"] = "w",
            ["TacSimPanelBar.cs"] = "w",
            ["TacSimEscMenu.cs"] = "w",
            ["TacSimTextFields.cs"] = "w",
        };

        /// <summary>The Content Studio shows its own keys on its buttons.</summary>
        private const string Studio = "TacSimContentStudioModal.cs";

        /// <summary>How the cards write a key whose name is not its own letter.</summary>
        private static string[] Written(string key)
        {
            switch (key)
            {
                case "LeftShift": case "RightShift": return new[] { "Shift" };
                case "LeftControl": case "RightControl": return new[] { "Ctrl" };
                case "UpArrow": return new[] { "Arrows", "Up" };
                case "DownArrow": return new[] { "Arrows", "Down" };
                case "LeftArrow": return new[] { "Arrows", "←" };
                case "RightArrow": return new[] { "Arrows", "→" };
                case "PageUp": return new[] { "PgUp" };
                case "PageDown": return new[] { "PgDn" };
                case "Backspace": return new[] { "Bksp" };
                case "Escape": return new[] { "Esc" };
                case "Return": case "KeypadEnter": return new[] { "Enter" };
                case "Equals": return new[] { "=", "+" };
                case "Plus": case "KeypadPlus": return new[] { "+" };
                case "Minus": case "KeypadMinus": return new[] { "-" };
                case "Comma": return new[] { "," };
                case "Period": return new[] { "." };
                case "At": return new[] { "@" };
                case "LeftBracket": return new[] { "[" };
                case "RightBracket": return new[] { "]" };
                default: return new[] { key.Replace("Alpha", string.Empty) };
            }
        }

        private static HashSet<string> KeysOn(string card)
        {
            var keys = new HashSet<string>();
            string plain = Regex.Replace(card, "<[^>]+>", string.Empty).Replace("[[/]]", "[bracket]");
            foreach (Match mark in Regex.Matches(plain, @"\[([^\]]+)\]"))
            {
                string inside = mark.Groups[1].Value;
                if (inside == "bracket") { keys.Add("["); keys.Add("]"); continue; }
                // `+`, `/` and `@` stand in one mark of their own.
                if (inside.StartsWith("+ / /")) { keys.UnionWith(new[] { "+", "/", "@", "Enter" }); continue; }
                foreach (string word in inside.Split(new[] { '/', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    if (word == "WASD") keys.UnionWith(new[] { "W", "A", "S", "D" });
                    var range = Regex.Match(word, @"^(F?)(\d)–F?(\d)$");
                    if (range.Success)
                        for (int n = int.Parse(range.Groups[2].Value); n <= int.Parse(range.Groups[3].Value); n++) keys.Add(range.Groups[1].Value + n);
                    else
                    {
                        keys.Add(word);
                        if (word.Length > 1) keys.UnionWith(word.Split('+'));
                    }
                }
            }
            return keys;
        }

        [Test]
        public void TheCardAndThePaletteNameTheJournalAsItIs()
        {
            var go = new GameObject("KeyHelp");
            try
            {
                var hud = go.AddComponent<TacSimHudController>();
                hud.BuildHud();
                string card = hud.KeybindHelp.WindowKeybindCardSnapshot;
                StringAssert.Contains("Journal: Quests, Sailing Plan, Charter", card);
                StringAssert.Contains("Write in the Log (Enter: First in an Open Talk)", card);
                StringAssert.Contains("Leave Field, Close Window, Menu", card);
                hud.CommandPalette.SetOpen(true);
                hud.CommandPalette.SetQuery("open journal");
                string said = string.Join("\n", hud.CommandPalette.GetFilteredTitlesSnapshot().Zip(hud.CommandPalette.GetFilteredSubtitlesSnapshot(), (title, line) => $"{title}: {line}"));
                StringAssert.Contains("Open Journal [J]: Quests in progress, on offer and completed, the filed sailing plan and the Co-op charter", said);
                hud.CommandPalette.SetQuery("claims");
                CollectionAssert.Contains(hud.CommandPalette.GetFilteredTitlesSnapshot(), "Open Journal [J]", "the old words still find it");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        [Test]
        public void EveryKeyThatTheClientTakesIsOnItsCard()
        {
            var go = new GameObject("KeyHelp");
            try
            {
                var help = go.AddComponent<TacSimKeybindHelp>();
                help.BuildModal(go.transform, null);
                var cards = new Dictionary<char, HashSet<string>>
                {
                    ['w'] = KeysOn(help.WindowKeybindCardSnapshot),
                    ['f'] = KeysOn(help.WalkKeybindCardSnapshot),
                    ['s'] = KeysOn(help.SpaceKeybindCardSnapshot),
                    ['a'] = KeysOn(help.ArenaKeybindCardSnapshot),
                };
                string scripts = Path.GetFullPath(Path.Combine(Path.GetDirectoryName(TacSimReference.RepoPath()), "..", "..", "..", "..",
                    "unity", "Assets", "_TacSim", "Scripts", "Runtime"));
                var missing = new List<string>();
                var seen = new HashSet<string>();
                foreach (string path in Directory.GetFiles(scripts, "*.cs", SearchOption.AllDirectories))
                {
                    string file = Path.GetFileName(path);
                    var keys = Regex.Matches(File.ReadAllText(path), @"\bKeyCode\.(\w+)").Cast<Match>().Select(m => m.Groups[1].Value).Distinct().ToList();
                    if (keys.Count == 0 || file == Studio) continue;
                    if (!Cards.TryGetValue(file, out string on))
                    {
                        missing.Add($"{file} takes {string.Join(" ", keys)}: name its card here");
                        continue;
                    }
                    seen.Add(file);
                    foreach (string key in keys)
                    {
                        // A chord with Alt is left to the system: the code only looks that it is not held.
                        if (key == "LeftAlt" || key == "RightAlt") continue;
                        string name = key == "Slash" ? "/" : key;
                        if (!Written(name).Any(word => on.Any(card => cards[card].Contains(word)))) missing.Add($"{file}: {key}");
                    }
                }
                Assert.IsEmpty(missing);
                CollectionAssert.AreEquivalent(Cards.Keys, seen);
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }
    }
}
