using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// A window says with the color of a box what is on, picked, unread or armed. The box is drawn from the palette
    /// (<see cref="TacSimSkin"/>), so two colors that become one skin say nothing any more. These read every place that chooses
    /// between two colors for a box, and draw both.
    /// </summary>
    public sealed class TacSimStateColorTests
    {
        private static readonly string[] Controllers = { "Arena/OocArenaController.cs", "Space/SpaceFlightController.cs" };
        private const string Scripts = "unity/Assets/_TacSim/Scripts/Runtime/";

        /// <summary>A box that is colored with one of several colors.</summary>
        private sealed class Choice
        {
            public string File;
            public int Line;
            /// <summary>What gets the color: the left side of a "=", or the method that makes the box.</summary>
            public string To;
            public List<Color> Colors;
            /// <summary>The boxes that get it.</summary>
            public List<Box> Boxes;
            public string Place => $"{File} {To}";
            public string FirstPlace => $"{Place} {Said(Colors[0])}";
        }

        /// <summary>How a color looks on one box.</summary>
        private sealed class Box
        {
            public string Of;
            public Func<Color, TacSimSkin> Skin;
        }

        /// <summary>
        /// Where two of the colors may look the same: the file and what gets the color, with the first color where a file has
        /// several of that name. And what tells the player instead.
        /// </summary>
        private static readonly Dictionary<string, string> ToldInWords = new Dictionary<string, string>
        {
            ["TacSimQuestNpcView.cs _tileImages[i]"] = "a tile keeps its colors",
            ["TacSimHudController.cs departImg"] = "the button is off while the ship docks, and says so",
            ["TacSimHudController.Exchange.cs _exchangeFilterImages[i]"] = "each filter has one color of its own when it is on",
            ["TacSimHudController.Exchange.Hold.cs slot.Background (0.07 0.10 0.17 0.94)"] = "the name of the good says that it is a supply",
            ["TacSimHudController.Exchange.Sale.cs slot.Background (0.24 0.19 0.06 0.96)"] = "a bid has SELL in place of BUY",
            ["TacSimInventoryModal.cs slot.Background (0.12 0.28 0.42 0.98)"] = "the name of the good says that it is a supply",
            ["TacSimInventoryModal.cs row.Background (0.10 0.22 0.30 0.96)"] = "the bid itself, or the words No public bid",
            ["TacSimInventoryModal.cs CreateButton loadLabel"] = "the button is off when nothing can be moved",
            ["TacSimInventoryModal.cs CreateButton loadAllLabel"] = "the button is off when nothing can be moved",
            ["TacSimMissionOverlays.cs slot.Background (0.26 0.12 0.14 0.90)"] = "a mark at the best mount",
            ["TacSimMissionOverlays.cs slot.Background (0.32 0.14 0.16 1.00)"] = "no rounds, OOR or HOT in the row",
            ["TacSimMissionOverlays.cs slot.Background (0.18 0.16 0.16 0.85)"] = "WRECK or [NEUT] in the row",
            ["TacSimMissionOverlays.cs _opticsBtnBg"] = "2.5x or 4x",
            ["TacSimReplayControlsHud.cs _opticsBtnBg"] = "2.5x or 4x",
            ["TacSimReplayControlsHud.cs slot.Background (0.28 0.36 0.16 0.96)"] = "WRECK",
            ["TacSimOpsDirectory.cs row.Background (0.28 0.14 0.14 0.96)"] = "[LOCK]",
            ["TacSimOpsDirectory.cs row.Background (0.08 0.18 0.16 0.94)"] = "[PILOT]",
            ["TacSimSolarSystemMap.cs CreateButton $\"{prefix}{b.Label}"] = "[QUEST] or [HERE]",
            ["TacSimSolarSystemMap.cs CreateButton line"] = "the rock is named in the row",
        };

        [Test]
        public void EveryChoiceOfColorsForABoxCanBeSeen()
        {
            var root = new GameObject("Hud");
            try
            {
                root.AddComponent<TacSimHudController>().BuildHud();
                var choices = Choices(new Reached(root));
                Assert.Greater(choices.Count, 200, "the choices were not found");
                foreach (string place in new[] { "TacSimMissionOverlays.cs _mobFlkLBg", "TacSimSceneAndIntelModal.cs slot.Background", "TacSimStudioScrollList.cs row.Back" })
                    Assert.IsTrue(choices.Any(one => one.Place == place), place);

                var same = new List<string>();
                var used = new HashSet<string>();
                foreach (var one in choices)
                    foreach (var box in one.Boxes)
                        for (int i = 0; i < one.Colors.Count; i++)
                            for (int j = 0; j < i; j++)
                            {
                                if (!Looks(box.Skin(one.Colors[i])).Equals(Looks(box.Skin(one.Colors[j])))) continue;
                                string known = ToldInWords.ContainsKey(one.Place) ? one.Place : one.FirstPlace;
                                if (ToldInWords.ContainsKey(known)) used.Add(known);
                                else same.Add($"{one.File}:{one.Line} {one.To}, made as {box.Of}: {Said(one.Colors[j])} and {Said(one.Colors[i])}");
                            }
                CollectionAssert.IsEmpty(same.Distinct(), "the player cannot tell these apart");
                CollectionAssert.IsEmpty(ToldInWords.Keys.Except(used), "these can be told apart now");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        /// <summary>What a player can see of a skin.</summary>
        private static (Color32 fill, Color32 ring) Looks(TacSimSkin skin) => (skin.Fill, skin.Ring);

        private static string Said(Color c) => FormattableString.Invariant($"({c.r:0.00} {c.g:0.00} {c.b:0.00} {c.a:0.00})");
        private static object Get(TacSimChrome c, string n) => typeof(TacSimChrome).GetField(n, BindingFlags.NonPublic | BindingFlags.Instance).GetValue(c);
        private static Color Made(TacSimChrome c) => (Color)Get(c, "_made");
        private static string Kind(TacSimChrome c) => Get(c, "_kind").ToString();

        // ---- one box ----

        private static readonly Color DarkBlue = new Color(0.18f, 0.36f, 0.50f);
        private readonly List<GameObject> _made = new List<GameObject>();

        [TearDown]
        public void TearDown()
        {
            foreach (var one in _made) UnityEngine.Object.DestroyImmediate(one);
            _made.Clear();
            TacSimFonts.LoadFrom(null);
        }

        private Button MakeButton(Color color, Color words, Transform parent = null)
        {
            var go = new GameObject("Btn", typeof(RectTransform), typeof(Image), typeof(Button));
            if (parent != null) go.transform.SetParent(parent, false);
            else _made.Add(go);
            TacSimUiTheme.ApplyButtonChrome(go.GetComponent<Image>(), go.GetComponent<Button>(), color);
            TacSimFonts.CreateText(go.transform, "Text", null, "BUY", 12, FontStyle.Bold, TextAnchor.MiddleCenter, words);
            return go.GetComponent<Button>();
        }

        private static TacSimSkin Now(Button button) => button.GetComponent<TacSimChrome>().SkinFor(button.GetComponent<Image>().color, 100f, 30f);

        /// <summary>What the player sees of a text.</summary>
        private static Color Seen(Text text)
        {
            var tint = text.canvasRenderer.GetColor();
            return new Color(text.color.r * tint.r, text.color.g * tint.g, text.color.b * tint.b, text.color.a * tint.a);
        }

        private static void Frame(Button button) => button.GetComponent<TacSimButtonTouch>().Follow();

        [Test]
        public void AButtonThatIsOffHasAGrayLabelAndAFaintBox_AndTheColorsOfTheWindowStay()
        {
            foreach (var color in new[] { DarkBlue, new Color(0.14f, 0.52f, 0.36f), new Color(0.46f, 0.16f, 0.18f), new Color(0.72f, 0.50f, 0.12f) })
            {
                var button = MakeButton(color, Color.white);
                var label = button.GetComponentInChildren<Text>();
                var inner = MakeButton(DarkBlue, Color.white, button.transform).GetComponentInChildren<Text>();
                Frame(button);
                var on = Now(button);
                Assert.AreEqual(Color.white, Seen(label));

                button.interactable = false;
                Frame(button);
                Assert.AreEqual(TacSimSkin.OffButton, Now(button));
                Assert.AreEqual((Color32)TacSimPalette.TextOff, (Color32)Seen(label));
                Assert.AreEqual((Color.white, color), (label.color, button.GetComponent<Image>().color));
                Assert.AreEqual(Color.white, Seen(inner), "a button on this one is not off");
                Assert.AreEqual(Color.white, button.colors.disabledColor, "or the box is darkened a second time");

                button.interactable = true;
                Frame(button);
                Assert.AreEqual(on, Now(button));
                Assert.AreEqual(Color.white, Seen(label));
            }
        }

        [Test]
        public void AButtonThatItsOwnClickTurnsOffLosesTheLightOfThePointer()
        {
            var button = MakeButton(DarkBlue, Color.white);
            var touch = button.GetComponent<TacSimButtonTouch>();
            touch.OnPointerEnter(null);
            touch.OnPointerDown(null);
            touch.OnPointerUp(null);
            var under = Now(button);
            Assert.AreNotEqual(TacSimSkin.Button, under);
            button.interactable = false;
            Frame(button);
            Assert.AreEqual(TacSimSkin.OffButton, Now(button));
            button.interactable = true;
            Frame(button);
            Assert.AreEqual(under, Now(button), "the pointer is still on it");
        }

        [Test]
        public void AChoiceThatIsOffIsStillSeen()
        {
            var on = new Color(0.22f, 0.64f, 0.86f);
            var one = MakeButton(DarkBlue, Color.white);
            one.GetComponent<Image>().color = on;
            one.interactable = false;
            Frame(one);
            Assert.AreEqual(TacSimSkin.OffChoice, Now(one), "the mode of a match that already runs");

            // A posture cannot be ordered again while it is the one in force.
            var gold = new Color(0.48f, 0.36f, 0.14f);
            one.GetComponent<Image>().color = gold;
            TacSimUiTheme.StayWhenOff(one.GetComponent<Image>(), true);
            Frame(one);
            Assert.AreEqual(TacSimSkin.ForButton(gold, DarkBlue), Now(one));
            Assert.AreEqual(Color.white, Seen(one.GetComponentInChildren<Text>()));
            TacSimUiTheme.StayWhenOff(one.GetComponent<Image>(), false);
            Frame(one);
            Assert.AreEqual(TacSimSkin.OffButton, Now(one));
        }

        [Test]
        public void TheLabelOfEveryButtonCanBeReadWhenItIsOff()
        {
            var root = new GameObject("Hud");
            _made.Add(root);
            root.AddComponent<TacSimHudController>().BuildHud();
            int seen = 0;
            foreach (var button in root.GetComponentsInChildren<TacSimButtonTouch>(true).Select(t => t.GetComponent<Button>()))
            {
                button.interactable = false;
                Frame(button);
                foreach (var label in button.GetComponentsInChildren<Text>(true))
                {
                    if (label.color.a < 0.5f) continue;
                    seen++;
                    float contrast = TacSimPalette.Contrast(Seen(label), TacSimSkin.OffButton.Fill);
                    Assert.GreaterOrEqual(contrast, 3f, $"{button.name}: {label.text} {Said(label.color)}");
                }
            }
            Assert.Greater(seen, 300);
        }

        [Test]
        public void ATabWithSomethingUnreadHasADot_AndTheOpenTabHasNone()
        {
            var root = new GameObject("Hud");
            _made.Add(root);
            var hud = root.AddComponent<TacSimHudController>();
            hud.BuildHud();
            var dots = root.GetComponentsInChildren<Image>(true).Where(one => one.name == "UnreadDot").ToList();
            Assert.AreEqual(5, dots.Count);
            string Dotted() => string.Join(" ", dots.Where(one => one.enabled).Select(one => one.transform.parent.name));
            Assert.AreEqual(string.Empty, Dotted());

            hud.SelectChatLogTab(ChatLogTab.Local);
            hud.AppendLogLine(TacSimLogLine.OfServer("arena-notice", "Incoming hit.", "Incoming hit."));
            Assert.AreEqual("LogTab_Combat", Dotted());
            Assert.AreEqual((Color32)TacSimPalette.Cyan, (Color32)dots[(int)ChatLogTab.Combat].color);
            var tab = dots[(int)ChatLogTab.Combat].transform.parent;
            bool IsOpen() => tab.Find("OpenLine").GetComponent<Image>().enabled;
            Assert.IsFalse(IsOpen());

            hud.SelectChatLogTab(ChatLogTab.Combat);
            Assert.AreEqual(string.Empty, Dotted());
            Assert.IsTrue(IsOpen(), "not by the color of its word alone");
        }

        // ---- the code ----

        private static List<Choice> Choices(Reached reached)
        {
            string folder = Path.GetDirectoryName(TacSimDeadControlTests.RepoPath(Scripts + "UI/TacSimHudController.cs"));
            var files = Directory.GetFiles(folder, "*.cs").Concat(Controllers.Select(c => TacSimDeadControlTests.RepoPath(Scripts + c)));
            var found = new List<Choice>();
            foreach (string file in files.OrderBy(f => f, StringComparer.Ordinal))
                found.AddRange(new Source(File.ReadAllText(file), Path.GetFileName(file), reached).Choices());
            return found;
        }

        private sealed class Source
        {
            private const string Making = @"\b(Create\w*|Add\w*Btn|BayRow|RegisterOverlayActionSlot|ApplyButtonNormalColor)\s*\(";
            private static readonly Regex Makes = new Regex(Making, RegexOptions.Compiled);
            private static readonly Regex Sets = new Regex(@"([\w.\[\]()<>! ?]*?[\w\])>])\.color\s*=(?!=)", RegexOptions.Compiled);
            private static readonly Regex Literal = new Regex(@"^new (?:UnityEngine\.)?Color\(\s*([\d.]+)f?\s*,\s*([\d.]+)f?\s*,\s*([\d.]+)f?\s*(?:,\s*([\d.]+)f?\s*)?\)$", RegexOptions.Compiled);
            private readonly string _text;
            private readonly string _file;
            private readonly Reached _reached;
            private readonly HashSet<string> _types;

            public Source(string text, string file, Reached reached)
            {
                _text = Regex.Replace(text, @"(?<!:)//[^\n]*", m => new string(' ', m.Length));
                _file = file;
                _reached = reached;
                _types = new HashSet<string>(Regex.Matches(_text, @"\b(?:class|struct) (\w+)").Cast<Match>().Select(m => m.Groups[1].Value));
            }

            public IEnumerable<Choice> Choices()
            {
                foreach (Match set in Sets.Matches(_text))
                {
                    var colors = Colors(Until(set.Index + set.Length, ";,}"), set.Index);
                    if (colors.Count < 2) continue;
                    string to = set.Groups[1].Value.Trim();
                    to = Regex.Replace(to, @"^.*\)\s+", "");
                    var boxes = Boxes(to, set.Index);
                    if (boxes == null) continue;
                    if (boxes.Count == 0) boxes = Either(colors);
                    yield return new Choice { File = _file, Line = LineAt(set.Index), To = to, Colors = colors, Boxes = boxes };
                }
                foreach (Match make in Makes.Matches(_text))
                {
                    string name = make.Groups[1].Value;
                    if (name.Contains("Text") || Regex.IsMatch(_text.Substring(Math.Max(0, make.Index - 30), Math.Min(30, make.Index)), @"(void|Button|GameObject|Image|Text)\s+$")) continue;
                    var given = Arguments(make.Index + make.Length).ToList();
                    foreach (string one in given)
                    {
                        var colors = Colors(one, make.Index);
                        if (colors.Count < 2) continue;
                        if (name == "ApplyButtonNormalColor")
                        {
                            var boxes = Boxes(given[0].Trim(), make.Index);
                            yield return new Choice { File = _file, Line = LineAt(make.Index), To = given[0].Trim(), Colors = colors, Boxes = boxes == null || boxes.Count == 0 ? Either(colors) : boxes };
                            continue;
                        }
                        bool button = IsButton(name);
                        yield return new Choice
                        {
                            File = _file, Line = LineAt(make.Index), To = name + " " + Regex.Match(given.Skip(1).FirstOrDefault() ?? string.Empty, @"\S.{0,18}").Value, Colors = colors,
                            Boxes = new List<Box> { new Box { Of = "new", Skin = c => Drawn(button, c, c) } }
                        };
                    }
                }
            }

            private int LineAt(int at) => _text.Take(at).Count(c => c == '\n') + 1;

            private static bool IsButton(string method) => Regex.IsMatch(method, "Button|Btn|Slot|Pill");

            private static TacSimSkin Drawn(bool button, Color now, Color made) =>
                button ? TacSimSkin.ForButton(now, made) : TacSimSkin.ForPanel(now, made) ?? new TacSimSkin(now, Color.clear);

            private static Box MadeWith(bool button, Color made) => new Box { Of = $"{(button ? "a button" : "a panel")} {Said(made)}", Skin = c => Drawn(button, c, made) };

            /// <summary>When nobody can say what a box was made with, it may have been any of the colors that it gets.</summary>
            private static List<Box> Either(List<Color> colors) => colors.Select(c => MadeWith(true, c)).ToList();

            /// <summary>The boxes of this expression. Null when it is no box but a text, a line or a material, and empty when it is not known.</summary>
            private List<Box> Boxes(string to, int at, int deep = 0)
            {
                if (deep > 6) return new List<Box>();
                to = Regex.Replace(to.Replace("?", ""), @"\.(GetComponent<Image>\(\)|Value|bg|btn)$", "").Trim();
                string[] path = Regex.Replace(to, @"\[[^\]]*\]", "").Split('.');
                string last = path[path.Length - 1];
                Type owner = path.Length > 1 ? TypeOf(path[0], at) : null;
                var fields = _reached.Fields(_types, last, owner);
                if (fields.Count > 0)
                {
                    if (!fields.Any(f => Reached.IsBox(f.FieldType))) return null;
                    var boxes = _reached.Of(fields);
                    return boxes.Count > 0 ? boxes : Assigned(last, deep);
                }
                bool named = Regex.IsMatch(last, "[Ii]mg|[Ii]mage|[Bb]g|[Bb]ack|[Bb]tn|[Bb]utton");
                if (path.Length > 1) return named ? new List<Box>() : null;
                string made = Declared(last, at);
                return made == null ? named ? new List<Box>() : null : From(made, at, deep + 1);
            }

            /// <summary>The boxes that the code puts into this field.</summary>
            private List<Box> Assigned(string field, int deep)
            {
                var found = new List<Box>();
                foreach (Match put in Regex.Matches(_text, $@"\b{field}(?:\[[^\]]*\])?\s*=(?![=>])\s*|\b{field}\.Add\("))
                    found.AddRange(From(Until(put.Index + put.Length, ";,})"), put.Index, deep + 1) ?? new List<Box>());
                return found;
            }

            private List<Box> From(string made, int at, int deep)
            {
                made = made.Trim();
                var maker = Regex.Match(made, @"^(?:this\.)?((?:Create|Add|Register)\w*)\(");
                if (!maker.Success) return Regex.IsMatch(made, @"^[\w.\[\]?]+(\.GetComponent<Image>\(\))?$") ? Boxes(made, at, deep) : Regex.IsMatch(made, "Text|Label|Mesh|Line|Material|Light") ? null : new List<Box>();
                string name = maker.Groups[1].Value;
                if (name.Contains("Text")) return null;
                int from = _text.IndexOf(made, at, StringComparison.Ordinal);
                if (from < 0) from = _text.LastIndexOf(made, at, StringComparison.Ordinal);
                foreach (string one in Arguments(from + maker.Length))
                    if (Colors(one, from) is { Count: > 0 } colors) return colors.Select(c => MadeWith(IsButton(name), c)).ToList();
                // A method of its own for the rows of a list makes the button with one color.
                var body = Regex.Match(_text, $@"\b(?:Button|GameObject|Image) {name}\(");
                if (!body.Success) return new List<Box>();
                var inner = Makes.Match(_text, body.Index + body.Length);
                return inner.Success ? From(Until(inner.Index, ";"), inner.Index, deep + 1) : new List<Box>();
            }

            /// <summary>What the local was last set to before here.</summary>
            private string Declared(string name, int at, string type = @"var|[A-Z][\w<>\[\]]*")
            {
                Match found = null;
                foreach (Match m in Regex.Matches(_text.Substring(0, at), $@"\b(?:{type}) {Regex.Escape(name)}\s*(?:=(?!=)|in\b)\s*")) found = m;
                return found == null ? null : Until(found.Index + found.Length, ";)}").Trim();
            }

            private Type TypeOf(string local, int at)
            {
                string from = Declared(local, at);
                if (from == null) return null;
                var fields = _reached.Fields(_types, Regex.Match(from, @"\w+").Value, null);
                return fields.Count == 0 ? null : Reached.ItemType(fields[0].FieldType);
            }

            private List<Color> Colors(string expression, int at, int deep = 0)
            {
                var colors = new List<Color>();
                foreach (string leaf in Leaves(expression))
                {
                    if (ColorOf(leaf, at) is { } color) colors.Add(color);
                    else if (deep < 3 && Regex.IsMatch(leaf, @"^\w+$") && Declared(leaf, at, "Color|var") is { } choice) colors.AddRange(Colors(choice, at, deep + 1));
                }
                return colors.Distinct().ToList();
            }

            private Color? ColorOf(string leaf, int at)
            {
                var m = Literal.Match(leaf);
                if (m.Success)
                {
                    float Part(int i) => m.Groups[i].Success ? float.Parse(m.Groups[i].Value, CultureInfo.InvariantCulture) : 1f;
                    return new Color(Part(1), Part(2), Part(3), Part(4));
                }
                if (leaf.StartsWith("TacSimPalette.", StringComparison.Ordinal))
                    return typeof(TacSimPalette).GetField(leaf.Substring(14))?.GetValue(null) as Color?;
                if (!Regex.IsMatch(leaf, @"^\w+$")) return null;
                Match named = null;
                foreach (Match one in Regex.Matches(_text, $@"\bColor {leaf}\s*=\s*(new (?:UnityEngine\.)?Color\([^)]*\))"))
                    if (named == null || one.Index < at) named = one;
                return named == null ? null : ColorOf(named.Groups[1].Value, at);
            }

            /// <summary>What an expression of "a ? b : c" can come out as.</summary>
            private static IEnumerable<string> Leaves(string text)
            {
                text = text.Trim();
                while (text.StartsWith("(", StringComparison.Ordinal) && Close(text, 0) == text.Length - 1) text = text.Substring(1, text.Length - 2).Trim();
                int ask = -1, depth = 0, open = 0;
                for (int i = 0; i < text.Length; i++)
                {
                    char c = text[i];
                    if (c == '"') i = EndOfString(text, i);
                    else if ("([{".IndexOf(c) >= 0) depth++;
                    else if (")]}".IndexOf(c) >= 0) depth--;
                    else if (depth != 0) continue;
                    else if (c == '?')
                    {
                        if (i + 1 < text.Length && ".?[".IndexOf(text[i + 1]) >= 0) { i++; continue; }
                        if (ask < 0) ask = i;
                        open++;
                    }
                    else if (c == ':' && open > 0 && --open == 0)
                        return Leaves(text.Substring(ask + 1, i - ask - 1)).Concat(Leaves(text.Substring(i + 1)));
                }
                return new[] { text };
            }

            private static int EndOfString(string text, int at)
            {
                for (int i = at + 1; i < text.Length; i++)
                {
                    if (text[i] == '\\') i++;
                    else if (text[i] == '"' || text[i] == '\n') return i;
                }
                return text.Length - 1;
            }

            private static int Close(string text, int at)
            {
                int depth = 0;
                for (int i = at; i < text.Length; i++)
                {
                    if (text[i] == '"') i = EndOfString(text, i);
                    else if ("([{".IndexOf(text[i]) >= 0) depth++;
                    else if (")]}".IndexOf(text[i]) >= 0 && --depth == 0) return i;
                }
                return text.Length;
            }

            /// <summary>The text from here to the first of these letters that is in no bracket.</summary>
            private string Until(int at, string ends)
            {
                int depth = 0;
                for (int i = at; i < _text.Length; i++)
                {
                    char c = _text[i];
                    if (c == '"') i = EndOfString(_text, i);
                    else if (depth == 0 && ends.IndexOf(c) >= 0) return _text.Substring(at, i - at);
                    else if ("([{".IndexOf(c) >= 0) depth++;
                    else if (")]}".IndexOf(c) >= 0 && --depth < 0) return _text.Substring(at, i - at);
                }
                return _text.Substring(at);
            }

            private IEnumerable<string> Arguments(int at)
            {
                while (true)
                {
                    string one = Until(at, ",)");
                    yield return one;
                    at += one.Length + 1;
                    if (at > _text.Length || _text[at - 1] != ',') yield break;
                }
            }
        }

        // ---- the interface ----

        /// <summary>The boxes that the fields of the windows hold.</summary>
        private sealed class Reached
        {
            private const BindingFlags All = BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly;
            private readonly Dictionary<FieldInfo, List<Box>> _boxes = new Dictionary<FieldInfo, List<Box>>();
            private readonly HashSet<object> _seen = new HashSet<object>();
            private static readonly Type[] Ours = typeof(TacSimHudController).Assembly.GetTypes();

            public Reached(GameObject root)
            {
                foreach (var one in root.GetComponentsInChildren<MonoBehaviour>(true)) Walk(one, 0);
            }

            private void Walk(object one, int deep)
            {
                if (one == null || deep > 6 || one is string || one.GetType().IsPrimitive || !_seen.Add(one)) return;
                if (one is IEnumerable many && !(one is Transform))
                {
                    foreach (var item in many) Walk(Item(item), deep + 1);
                    return;
                }
                if (one.GetType().Assembly != typeof(TacSimHudController).Assembly) return;
                for (var type = one.GetType(); type != null && type.Assembly == typeof(TacSimHudController).Assembly; type = type.BaseType)
                    foreach (var field in type.GetFields(All))
                    {
                        object held = field.GetValue(one);
                        if (IsBox(field.FieldType))
                        {
                            if (!_boxes.TryGetValue(field, out var boxes)) _boxes[field] = boxes = new List<Box>();
                            foreach (var item in held is IEnumerable list && !(held is Component) ? list.Cast<object>().Select(Item) : new[] { held })
                                if (item is Component c && c != null) boxes.Add(BoxOf(c));
                        }
                        Walk(held, deep + 1);
                    }
            }

            /// <summary>One without a skin shows each color as it is.</summary>
            private static Box BoxOf(Component one)
            {
                var chrome = one.GetComponent<TacSimChrome>();
                if (chrome == null) return new Box { Of = "plain", Skin = c => new TacSimSkin(c, Color.clear) };
                return new Box { Of = $"{Kind(chrome)} {Said(Made(chrome))}", Skin = c => chrome.SkinFor(c, 100f, 30f) };
            }

            /// <summary>The value of an entry of a dictionary.</summary>
            private static object Item(object item)
            {
                var type = item?.GetType();
                return type != null && type.IsGenericType && type.GetGenericTypeDefinition() == typeof(KeyValuePair<,>) ? type.GetProperty("Value").GetValue(item) : item;
            }

            internal static Type ItemType(Type type) => type.IsArray ? type.GetElementType() : type.IsGenericType ? type.GetGenericArguments().Last() : type;

            internal static bool IsBox(Type type) => ItemType(type) == typeof(Image) || ItemType(type) == typeof(Button);

            public List<FieldInfo> Fields(HashSet<string> types, string name, Type owner) => Ours
                .Where(t => owner != null ? t == owner : types.Contains(t.Name) && (t.DeclaringType == null || types.Contains(t.DeclaringType.Name))).SelectMany(t => t.GetFields(All | BindingFlags.Static)).Where(f => f.Name == name).ToList();

            public List<Box> Of(List<FieldInfo> fields) => fields.SelectMany(f => _boxes.TryGetValue(f, out var boxes) ? boxes : new List<Box>()).ToList();
        }
    }
}
