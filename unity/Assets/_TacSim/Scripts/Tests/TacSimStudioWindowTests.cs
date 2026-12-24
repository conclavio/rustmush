// The controls of the Content Studio window (53a, unit CS-UW). These tests press the buttons that an
// author sees, so they also fail when a method loses its control.
using System;
using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    [TestFixture]
    public sealed class TacSimStudioWindowTests
    {
        private static void WithStudio(Action<TacSimContentStudioModal, GameObject> body)
        {
            var go = new GameObject("StudioWindow");
            try
            {
                var modal = go.AddComponent<TacSimContentStudioModal>();
                modal.BuildStudioUi();
                modal.SetStudioOpen(true);
                body(modal, go);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }

        private static GameObject Named(GameObject root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.gameObject.name == name) return t.gameObject;
            Assert.Fail("No object is called " + name);
            return null;
        }

        private static bool OnScreen(Button button) => button.gameObject.activeInHierarchy;

        /// <summary>The button on screen whose label starts so, or null.</summary>
        private static Button Find(GameObject root, string label)
        {
            foreach (var button in root.GetComponentsInChildren<Button>(true))
            {
                var text = button.GetComponentInChildren<Text>(true);
                if (OnScreen(button) && text != null && text.text.StartsWith(label, StringComparison.Ordinal)) return button;
            }
            return null;
        }

        private static void Press(GameObject root, string label)
        {
            var button = Find(root, label);
            Assert.IsNotNull(button, "No button on screen starts with " + label);
            Assert.IsTrue(button.interactable, label + " is disabled");
            button.onClick.Invoke();
        }

        internal static void FillWizardForm(GameObject root, string name, string slug)
        {
            Named(root, "WizardNameInput").GetComponent<InputField>().text = name;
            Named(root, "WizardSlugInput").GetComponent<InputField>().text = slug;
            foreach (var button in Named(root, "WizardForm").GetComponentsInChildren<Button>(true))
                if (button.GetComponentInChildren<Text>(true).text == "Create Draft") button.onClick.Invoke();
        }

        private static JsonNode Pack(string id, string note, int entries = 1)
        {
            var sb = new StringBuilder();
            for (int i = 1; i <= entries; i++)
                sb.Append(i == 1 ? "" : ",").Append($@"""good_{i:00}"":{{""kind"":""sensor"",""def"":{{""label"":""Row {i:00}"",""note"":""{note}""}}}}");
            return JsonNode.Parse($@"{{""manifest"":{{""id"":""{id}"",""version"":1,""requires"":[]}},""entries"":{{{sb}}}}}");
        }

        // --- B-205 ---

        /// <summary>The labels of the rows on screen, and the rows that were ever made.</summary>
        private static List<string> Rows(GameObject list, out int made)
        {
            var labels = new List<string>();
            var buttons = list.GetComponentsInChildren<Button>(true);
            made = buttons.Length;
            foreach (var button in buttons)
                if (button.gameObject.activeSelf) labels.Add(button.GetComponentInChildren<Text>(true).text);
            return labels;
        }

        private static void ScrollToEnd(GameObject list)
        {
            var scroll = list.GetComponent<ScrollRect>();
            scroll.content.anchoredPosition = new Vector2(0f, scroll.content.sizeDelta.y - 480f);
            scroll.onValueChanged.Invoke(Vector2.zero);
        }

        [Test]
        public void B205_TheLastOf61DocumentsAndOf71EntriesCanBeReachedAndSelected()
        {
            WithStudio((modal, go) =>
            {
                for (int i = 1; i <= 61; i++)
                {
                    string id = $"tacsim.pack.gun_{i:00}";
                    modal.Workspace.StageEdit(id, $"weapons/gun_{i:00}.json", null, Pack(id, "a", i == 61 ? 71 : 1));
                }
                modal.SelectTab(ContentStudioTab.Components);

                var packs = Named(go, "PackList");
                Assert.IsNotNull(packs.GetComponent<RectMask2D>());
                Assert.IsFalse(Rows(packs, out int made).Exists(l => l.Contains("gun_61")));
                Assert.Less(made, 30, "Only the rows that fit are made.");
                ScrollToEnd(packs);
                Assert.Less(made, 30);
                Press(packs, "* weapons/gun_61.json");
                Assert.AreEqual("tacsim.pack.gun_61", modal.SelectedDocumentId);
                Assert.IsTrue(Rows(packs, out _).Exists(l => l.Contains("gun_61")), "The list stays where it was.");

                var entries = Named(go, "EntryList");
                Assert.IsNotNull(entries.GetComponent<RectMask2D>());
                Assert.IsFalse(Rows(entries, out _).Exists(l => l.StartsWith("Row 71")));
                ScrollToEnd(entries);
                Press(entries, "Row 71");
                Assert.AreEqual("good_71", modal.SelectedEntryId);
            });
        }

        [Test]
        public void B205_TheFilterBoxFindsARowAndAnotherTabClearsIt()
        {
            WithStudio((modal, go) =>
            {
                for (int i = 1; i <= 61; i++)
                {
                    string id = $"tacsim.pack.gun_{i:00}";
                    modal.Workspace.StageEdit(id, $"weapons/gun_{i:00}.json", null, Pack(id, "a"));
                }
                modal.SelectTab(ContentStudioTab.Components);
                var packs = Named(go, "PackList");
                ScrollToEnd(packs);
                var filter = Named(go, "PackListFilter").GetComponent<InputField>();
                filter.text = "GUN_4";
                Assert.AreEqual(10, Rows(packs, out _).Count);
                Press(packs, "* weapons/gun_42.json");
                Assert.AreEqual("tacsim.pack.gun_42", modal.SelectedDocumentId);
                Assert.AreEqual("GUN_4", filter.text);
                filter.text = "no such pack";
                Assert.AreEqual(0, Rows(packs, out _).Count);

                filter.Select();
                Assert.IsTrue(modal.HasFocusedInput, "The studio's keys must not act on typed text.");
                modal.SelectTab(ContentStudioTab.Workspace);
                Assert.AreEqual(string.Empty, filter.text);
                Assert.Greater(Rows(packs, out _).Count, 10);
            });
        }

        [Test]
        public void B205_ADocumentOpenedFromElsewhereIsScrolledIntoView()
        {
            WithStudio((modal, go) =>
            {
                for (int i = 1; i <= 61; i++)
                {
                    string id = $"tacsim.pack.gun_{i:00}";
                    modal.Workspace.StageEdit(id, $"weapons/gun_{i:00}.json", null, Pack(id, "a"));
                }
                modal.SelectTab(ContentStudioTab.Components);
                modal.OpenPackInEditor("tacsim.pack.gun_50");
                Assert.IsTrue(Rows(Named(go, "PackList"), out _).Exists(l => l.Contains("gun_50")));
            });
        }

        // --- B-208 ---

        [Test]
        public void B208_The3DPreviewDrawsInsideTheWindowAndStopsWithIt()
        {
            WithStudio((modal, go) =>
            {
                modal.Workspace.StageEdit("neighborhood.vesta", "atlas/neighborhood.vesta.json", null, Pack("neighborhood.vesta", "a"));
                modal.SelectTab(ContentStudioTab.Stations);
                var pane = Named(go, "Preview3DPane");
                Assert.IsFalse(pane.activeInHierarchy);

                void TurnOn()
                {
                    Press(go, "3D: Off");
                    Assert.IsTrue(modal.Preview3D.PreviewCamera.enabled);
                    Assert.IsTrue(pane.activeInHierarchy);
                }
                void IsOff(string when)
                {
                    Assert.IsFalse(modal.Preview3D.IsEnabled, when);
                    Assert.IsFalse(modal.Preview3D.PreviewCamera.enabled, when);
                    Assert.IsFalse(pane.activeSelf, when);
                    if (!modal.IsStudioOpen) modal.SetStudioOpen(true);
                    modal.SelectTab(ContentStudioTab.Stations);
                }

                TurnOn();
                Assert.IsNotNull(modal.Preview3D.PreviewCamera.targetTexture, "Without a texture it draws over the world.");
                Assert.AreSame(modal.Preview3D.PreviewCamera.targetTexture, pane.GetComponentInChildren<RawImage>().texture);
                modal.SelectTab(ContentStudioTab.Units);
                Assert.IsTrue(modal.Preview3D.IsEnabled, "Units have a preview too.");
                modal.SelectTab(ContentStudioTab.Quests);
                Assert.IsFalse(Find(go, "3D: Off").interactable);
                IsOff("another tab");

                TurnOn();
                modal.SetStudioOpen(false);
                IsOff("closed");

                TurnOn();
                modal.ResetSessionState(false);
                IsOff("logged out");
            });
        }

        // --- B-209 ---

        private const string LookJson = @"{
            ""units"": [""tacsim.unit.t""], ""label"": ""T"", ""short"": ""T"", ""size_cm"": [600, 300], ""weapons"": {},
            ""doll"": { ""view"": ""top"", ""rows"": [""FFH."", ""FHH.""],
                ""legend"": { ""F"": { ""section"": ""hull"", ""facet"": ""front"" }, ""H"": { ""section"": ""turret"" } } } }";

        [Test]
        public void B209_ThePaletteAndTheToolButtonsPaintEraseFillAndPick()
        {
            var root = new GameObject("LookPalette");
            try
            {
                var view = new TacSimLookStudioView(root.transform, null, (_, __) => { });
                view.Refresh(JsonNode.Parse(LookJson), ContentStudioCatalog.Empty());
                view.SetVisible(true);
                void Cell(int x, int y) => Named(root, $"Cell_{x}_{y}").GetComponent<Button>().onClick.Invoke();
                string Row(int y) => view.CurrentLook.Doll.Rows[y];

                Assert.IsNotNull(Find(root, "[F hull front]"), "The brush in use is marked.");
                Press(root, "Mirror X");
                Press(root, "H turret");
                Cell(0, 0);
                Assert.AreEqual("HFH.", Row(0));
                Press(root, "Erase");
                Cell(1, 0);
                Assert.AreEqual("H.H.", Row(0));

                Press(root, "Eyedropper");
                Cell(0, 1);
                Assert.AreEqual('F', view.ActiveBrushGlyph);
                Assert.AreEqual("paint", view.ActiveTool);
                Assert.AreEqual("FHH.", Row(1), "Picking paints nothing.");

                Press(root, "Fill");
                Cell(1, 1);
                Assert.AreEqual("H.F.", Row(0));
                Assert.AreEqual("FFF.", Row(1));
                Press(root, "Paint");
                Cell(3, 1);
                Assert.AreEqual("FFFF", Row(1));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        // --- B-212 ---

        [TestCase(ContentStudioTab.Stations, "station", "Vesta Outpost", "vesta_outpost", "orbital_hub")]
        [TestCase(ContentStudioTab.Corridor, "region", "Vesta Basin", "vesta_basin", "regolith_crater_basin")]
        [TestCase(ContentStudioTab.Npcs, "cast", "Vesta Hub", "vesta_hub", "station_operations")]
        [TestCase(ContentStudioTab.Quests, "quest", "Freeport Dispatch", "freeport_dispatch", "station_onboarding")]
        [TestCase(ContentStudioTab.Units, "unit", "Clipper Fast Hauler", "clipper_mk1", "corvette")]
        [TestCase(ContentStudioTab.Looks, "look", "Vanguard Tank", "vanguard_tank", "")]
        [TestCase(ContentStudioTab.Components, "component", "75 mm railgun", "rail_75", "weapon")]
        [TestCase(ContentStudioTab.Components, "arena", "Dust Basin", "dust_basin", "crossroads_skirmish")]
        [TestCase(ContentStudioTab.Components, "mind", "Iron Picket", "iron_picket", "skirmish_picket")]
        public void B212_TheFormOfEachTabMakesTheFilesThatTheServerTakes(
            ContentStudioTab tab, string kind, string name, string slug, string golden)
        {
            WithStudio((modal, go) =>
            {
                modal.SelectTab(tab);
                Press(go, "New Wizard");
                var kinds = TacSimContentStudioModal.WizardsOf(tab);
                for (int i = 0; i < Array.IndexOf(kinds, kind); i++) Press(go, "Kind: ");
                Assert.AreEqual(0, modal.Workspace.Count, "Opening the form makes nothing.");
                FillWizardForm(go, name, slug);
                Assert.AreEqual(string.Empty, modal.ErrorMessage);
                Assert.IsFalse(Named(go, "WizardForm").activeSelf);
                Assert.AreEqual(tab, modal.ActiveTab);
                Assert.IsTrue(
                    modal.Catalog.BuildTabPackList(tab, modal.Workspace).Exists(p => p.Id == modal.SelectedDocumentId),
                    "The pack list of its tab shows the new file.");
                if (golden.Length == 0)
                {
                    Assert.IsNotNull(modal.Workspace.Get($"crates/mush-pixel/looks/{slug}.json"));
                    return;
                }
                foreach (var made in TacSimContentWizardGoldenTests.Read("tests", "support", "studio_wizards", kind + ".json")["cases"].AsArray())
                {
                    if (made.Str("name") != golden) continue;
                    Assert.AreEqual(made["files"].Count, modal.Workspace.Count);
                    foreach (var file in made["files"].AsArray())
                    {
                        var staged = modal.Workspace.Get(file.Str("id"));
                        Assert.IsNotNull(staged, file.Str("id"));
                        Assert.AreEqual(file.Str("repo_path"), staged.RepoPath);
                        if (file.ContainsKey("source")) Assert.AreEqual(file.Str("source"), staged.CurrentDoc.Str("source"));
                        else TacSimContentWizardGoldenTests.AssertSame(TacSimContentWizardGoldenTests.Whole(file), staged.CurrentDoc, file.Str("id"));
                    }
                    return;
                }
                Assert.Fail("No golden case is called " + golden);
            });
        }

        [Test]
        public void B212_EveryWizardThatTheServerTakesIsOfferedOnOneTabAndNoOther()
        {
            var offered = new List<string>();
            foreach (ContentStudioTab tab in Enum.GetValues(typeof(ContentStudioTab)))
                offered.AddRange(TacSimContentStudioModal.WizardsOf(tab));
            var want = new List<string>
            {
                "arena", "cast", "component", "corridor", "encounter", "look",
                "mind", "quest", "region", "station", "storefront", "unit",
            };
            want.RemoveAll(w => TacSimContentWizardModel.UnofferedWizards.ContainsKey(w));
            CollectionAssert.AreEquivalent(want, offered);
        }

        [Test]
        public void B212_TheWorkspaceTabHasNoWizardAndTheFormAsksForWhatItNeeds()
        {
            WithStudio((modal, go) =>
            {
                modal.SelectTab(ContentStudioTab.Workspace);
                var button = Find(go, "No wizard makes a workspace");
                Assert.IsNotNull(button);
                Assert.IsFalse(button.interactable);

                modal.SelectTab(ContentStudioTab.Units);
                Assert.IsTrue(button.interactable);
                Press(go, "New Wizard");
                FillWizardForm(go, " ", "dray");
                Assert.That(modal.ErrorMessage, Does.Contain("name first"));
                Assert.AreEqual(0, modal.Workspace.Count);
                FillWizardForm(go, "Red Dray", "");
                Assert.IsNotNull(modal.Workspace.Get("tacsim.pack.red_dray"), "A blank slug is made from the name.");

                // A name that is taken leaves the form open.
                Press(go, "New Wizard");
                FillWizardForm(go, "Red Dray", "");
                Assert.That(modal.ErrorMessage, Does.Contain("already exists"));
                Assert.IsTrue(Named(go, "WizardForm").activeSelf);
                modal.SelectTab(ContentStudioTab.Quests);
                Assert.IsFalse(Named(go, "WizardForm").activeSelf, "The form belongs to its tab.");
            });
        }

        // --- B-213 ---

        [TestCase(ContentStudioTab.Quests, "tacsim.quests.a", "quests/a.json", "Form View", "Graph View")]
        [TestCase(ContentStudioTab.Npcs, "tacsim.cast.a", "cast/a.json", "Form View", "Graph View")]
        [TestCase(ContentStudioTab.Corridor, "tacsim.lane.ceres_phobos", "lane/ceres_phobos.json", "Form", "Map View")]
        public void B213_TheFormButtonHasAWayBack(ContentStudioTab tab, string id, string path, string form, string back)
        {
            WithStudio((modal, go) =>
            {
                modal.Workspace.StageEdit(id, path, null, Pack(id, "a"));
                modal.SelectTab(tab);
                var inspector = Named(go, "StructuredInspector");
                for (int round = 0; round < 2; round++)
                {
                    Assert.IsFalse(inspector.activeSelf);
                    Assert.IsNull(Find(go, back));
                    Press(go, form);
                    Assert.IsTrue(inspector.activeSelf);
                    Press(go, back);
                }
                Assert.IsFalse(inspector.activeSelf);
            });
        }

        // --- B-214 ---

        private static void TwoStagedFiles(TacSimContentStudioModal modal)
        {
            foreach (string s in new[] { "a", "b" })
                modal.Workspace.StageEdit($"tacsim.pack.{s}", $"sensors/{s}.json", Pack($"tacsim.pack.{s}", "old"), Pack($"tacsim.pack.{s}", "new"));
            modal.SelectTab(ContentStudioTab.Workspace);
        }

        [Test]
        public void B214_RevertAsksAgainAndUndoBringsTheEditsBack()
        {
            WithStudio((modal, go) =>
            {
                TwoStagedFiles(modal);
                Press(Named(go, "EntryList"), "[MOD] sensors/b.json");
                Press(go, "Revert File");
                Assert.AreEqual(2, modal.Workspace.Count);
                Assert.That(modal.StatusMessage, Does.Contain("sensors/b.json").And.Contain("lost"));

                // Another file must be asked about anew.
                Press(Named(go, "EntryList"), "[MOD] sensors/a.json");
                Assert.IsNull(Find(go, "Revert: sure?"));
                Press(Named(go, "EntryList"), "[MOD] sensors/b.json");
                Press(go, "Revert File");
                Press(go, "Revert: sure?");
                Assert.IsNull(modal.Workspace.Get("tacsim.pack.b"));
                Assert.IsNotNull(modal.Workspace.Get("tacsim.pack.a"));
                Assert.That(modal.ActiveDocument.ToJson(), Does.Contain("old"));

                Press(go, "Undo");
                Assert.That(modal.Workspace.Get("tacsim.pack.b").CurrentDoc.ToJson(), Does.Contain("new"));
            });
        }

        [Test]
        public void B214_UnstageTakesOneFileOutAndANewFileHasNothingToRevertTo()
        {
            WithStudio((modal, go) =>
            {
                TwoStagedFiles(modal);
                modal.Workspace.StageEdit("tacsim.pack.c", "sensors/c.json", null, Pack("tacsim.pack.c", "new"));
                modal.SelectTab(ContentStudioTab.Workspace);
                Press(Named(go, "EntryList"), "[MOD] sensors/c.json");
                Assert.IsFalse(Find(go, "Revert File").interactable);
                Press(go, "Unstage File");
                Assert.AreEqual(3, modal.Workspace.Count);
                Press(go, "Unstage: sure?");
                Assert.AreEqual(2, modal.Workspace.Count);
                Assert.IsNull(modal.Workspace.Get("tacsim.pack.c"));
                Assert.IsNull(modal.ActiveDocument, "Its text must not be staged again by a check or an edit.");

                // An edit between the two presses asks anew.
                Press(Named(go, "EntryList"), "[MOD] sensors/a.json");
                Press(go, "Unstage File");
                modal.ApplyDocumentEdit(Pack("tacsim.pack.a", "newer"));
                Assert.IsNull(Find(go, "Unstage: sure?"));

                modal.SelectTab(ContentStudioTab.Components);
                Assert.IsNull(Find(go, "Unstage"));
            });
        }

        [Test]
        public void B214_AFileThatIsBackAtItsBaselineDropsOut()
        {
            WithStudio((modal, go) =>
            {
                TwoStagedFiles(modal);
                modal.OpenPackInEditor("tacsim.pack.b");
                modal.ApplyDocumentEdit(Pack("tacsim.pack.b", "old"));
                Assert.IsNull(modal.Workspace.Get("tacsim.pack.b"));

                // The base branch took the text of the other one.
                modal.OpenPackInEditor("tacsim.pack.a");
                modal.TakePreflightResponse(new ContentPrPreflightResponse
                {
                    HasConflicts = true,
                    Files =
                    {
                        new ContentPrPreflightFileReport
                        {
                            Path = "crates/tacsim/content/sensors/a.json",
                            Status = "upstream_drift",
                            BaseContent = Pack("tacsim.pack.a", "new").ToPrettyJson(),
                        },
                    },
                });
                modal.SelectTab(ContentStudioTab.Workspace);
                Named(go, "FieldCInput").GetComponent<InputField>().text = "token";
                Press(go, "Apply Structured Edits");
                Assert.AreEqual(0, modal.Workspace.Count);
                Assert.That(modal.StatusMessage, Does.Contain("not staged any more: crates/tacsim/content/sensors/a.json"));
            });
        }

        /// <summary>
        /// Pack root 2 with the dependents that a check raised for it: mid, which only pins it, top, which
        /// pins both, and own, which the author edited too.
        /// </summary>
        private static void ACheckedRootWithItsCascade(TacSimContentStudioModal modal)
        {
            JsonNode Doc(string id, int version, string note, params string[] pins)
            {
                var doc = Pack("tacsim.pack." + id, note);
                doc["manifest"]["version"] = JsonNode.FromLong(version);
                foreach (string pin in pins)
                    doc["manifest"]["requires"].Add(JsonNode.Parse($@"{{""id"":""tacsim.pack.{pin.Split('@')[0]}"",""version"":{pin.Split('@')[1]}}}"));
                return doc;
            }
            CascadePackEntry Raised(string id, string[] pins, string[] was) => new CascadePackEntry
            {
                Id = "tacsim.pack." + id,
                RepoPath = $"sensors/{id}.json",
                Version = 2,
                Digest = id,
                Pack = Doc(id, 2, "old", pins),
                Baseline = Doc(id, 1, "old", was),
            };
            modal.Workspace.StageEdit("tacsim.pack.own", "sensors/own.json", Doc("own", 1, "old", "root@1"), Doc("own", 1, "mine", "root@1"));
            modal.Workspace.StageEdit("tacsim.pack.root", "sensors/root.json", Doc("root", 1, "old"), Doc("root", 2, "new"));
            Assert.IsTrue(modal.Workspace.MarkChecked(
                "tacsim.pack.root", "sensors/root.json", Doc("root", 2, "new"), "root", null,
                new[]
                {
                    Raised("a_top", new[] { "root@2", "mid@2" }, new[] { "root@1", "mid@1" }),
                    Raised("mid", new[] { "root@2" }, new[] { "root@1" }),
                    Raised("own", new[] { "root@2" }, new[] { "root@1" }),
                },
                modal.Workspace.RevisionOf("tacsim.pack.root")));
            var own = modal.Workspace.Get("tacsim.pack.own");
            Assert.IsTrue(modal.Workspace.MarkChecked(own.Id, own.RepoPath, own.CurrentDoc, "own", null, null, modal.Workspace.RevisionOf(own.Id)));
            foreach (var f in modal.Workspace.GetAllFiles()) Assert.IsTrue(f.IsChecked, f.Id);
            Assert.AreEqual(4, modal.Workspace.Count);
            modal.SelectTab(ContentStudioTab.Workspace);
        }

        [TestCase("Unstage")]
        [TestCase("Revert")]
        public void B214_TheDependentsOfAFileThatLeavesDoNotKeepAPinToItsNewVersion(string act)
        {
            WithStudio((modal, go) =>
            {
                ACheckedRootWithItsCascade(modal);
                Press(Named(go, "EntryList"), "[OK] sensors/root.json");
                Press(go, act + " File");
                Press(go, act + ": sure?");

                Assert.AreEqual(1, modal.Workspace.Count, "a_top and mid only followed root.");
                var own = modal.Workspace.Get("tacsim.pack.own");
                Assert.AreEqual(1, own.CurrentDoc["manifest"]["requires"][0].Int("version"));
                Assert.That(own.CurrentDoc.ToJson(), Does.Contain("mine"));
                Assert.IsFalse(own.IsChecked);
                Assert.That(modal.StatusMessage, Does.Contain("left too: sensors/a_top.json, sensors/mid.json.").And.Contain("signed again: sensors/own.json."));
            });
        }

        [Test]
        public void CheckAndSignAllIsOnTheWorkspaceTab()
        {
            WithStudio((modal, go) =>
            {
                modal.SelectTab(ContentStudioTab.Workspace);
                Assert.IsFalse(Find(go, "Check & Sign All").interactable);
                TwoStagedFiles(modal);
                using (var ws = new MushWsClient())
                {
                    modal.BindClient(ws);
                    while (ws.TryDequeueOutbound(out _)) { }
                    Press(go, "Check & Sign All");
                    int checks = 0;
                    while (ws.TryDequeueOutbound(out string wire))
                        if (wire.Contains("\"check\"")) checks++;
                    Assert.AreEqual(2, checks);
                }
                modal.SelectTab(ContentStudioTab.Components);
                Assert.IsNull(Find(go, "Check & Sign All"));
            });
        }

        // --- B-196 ---

        [Test]
        public void B196_ThePicketCardComparesItsPinsWithTheStagedDoctrineAndHealMendsThem()
        {
            WithStudio((modal, go) =>
            {
                const string source = "fn think() {}\n";
                string stale = new string('a', 64);
                var script = JsonNode.NewObject();
                script["kind"] = JsonNode.FromString("mind_script");
                script["repo_path"] = JsonNode.FromString("minds/belt_raider.rhai");
                script["source"] = JsonNode.FromString(source);
                string actor(string doctrine) =>
                    $@"{{""unit"":""tacsim.unit.corvette"",""doctrine"":""{doctrine}"",""doctrine_sha256"":""{stale}"",""pos_m"":[0,0,0],""vel_mmps"":[0,0,0]}}";
                var picket = JsonNode.Parse($@"{{""corvette"":{actor("kirkwood_picket")},""raider"":{actor("belt_raider")},""interdictor"":{actor("interdictor_patrol")},""drone"":{{""doctrine"":""drone_mining"",""doctrine_sha256"":""{stale}""}}}}");
                modal.Workspace.StageEdit("space/picket_cast.json", "space/picket_cast.json", null, picket);
                modal.OpenPackInEditor("space/picket_cast.json");
                Assert.AreEqual(ContentStudioTab.Components, modal.ActiveTab);
                string State(string key) => modal.ComponentStudioView.LastPicketReport.Actors.Find(a => a.Key == key).DigestState;
                Assert.AreEqual("unchecked", State("raider"));

                modal.Workspace.StageEdit("minds/belt_raider.rhai", "minds/belt_raider.rhai", null, script);
                modal.OpenPackInEditor("space/picket_cast.json");
                Assert.AreEqual("stale", State("raider"));
                Assert.AreEqual("unchecked", State("corvette"));
                Press(go, "Heal (1)");
                Assert.AreEqual("match", State("raider"));
                Assert.AreEqual(
                    TacSimMindEnvelopeModel.ComputeSha256HexUtf8(source),
                    modal.Workspace.Get("space/picket_cast.json").CurrentDoc["raider"].Str("doctrine_sha256"));
                Assert.AreEqual(stale, modal.ActiveDocument["corvette"].Str("doctrine_sha256"));
            });
        }

        // --- B-410 ---

        [Test]
        public void B410_PreflightIsOnTheWorkspaceTabAndItsAnswerReachesTheReadinessReport()
        {
            WithStudio((modal, go) =>
            {
                TwoStagedFiles(modal);
                Named(go, "FieldCInput").GetComponent<InputField>().text = " token-of-this-test ";
                bool NotRun() => modal.EvaluateWorkspacePrReadiness().Gates.Exists(g => g.Id == "preflight" && g.Status != "pass");
                Assert.IsTrue(NotRun());

                var sent = new List<(string token, JsonNode payload)>();
                var answer = new System.Threading.Tasks.TaskCompletionSource<ContentPrPreflightResponse>();
                modal.SendPreflight = (url, token, payload) => { sent.Add((token, payload)); return answer.Task; };
                Press(go, "Preflight");
                Assert.IsFalse(Find(go, "Preflight").interactable, "One at a time.");
                Find(go, "Preflight").onClick.Invoke();
                Assert.AreEqual(1, sent.Count);
                Assert.AreEqual("token-of-this-test", sent[0].token);
                Assert.AreEqual(2, sent[0].payload["files"].Count);

                answer.SetResult(new ContentPrPreflightResponse { Ok = true, BaseSha = "abc" });
                Assert.IsNotNull(modal.LastPreflightResult);
                Assert.IsFalse(NotRun());
                Assert.That(modal.StatusMessage, Does.Contain("Preflight clean"));
                Assert.IsTrue(Find(go, "Preflight").interactable);

                // An answer about a text that has changed since is dropped.
                answer = new System.Threading.Tasks.TaskCompletionSource<ContentPrPreflightResponse>();
                Press(go, "Preflight");
                modal.Workspace.StageEdit("tacsim.pack.a", "sensors/a.json", Pack("tacsim.pack.a", "old"), Pack("tacsim.pack.a", "newer"));
                modal.TakePreflightResponse(new ContentPrPreflightResponse { Error = "none yet" });
                answer.SetResult(new ContentPrPreflightResponse { Ok = true, BaseSha = "abc" });
                Assert.IsNull(modal.LastPreflightResult);
                Assert.That(modal.ErrorMessage, Does.Contain("Run it again"));

                // An answer that finds drift names the files.
                var drift = new ContentPrPreflightResponse { HasConflicts = true, BaseSha = "abc" };
                drift.Files.Add(new ContentPrPreflightFileReport { Path = "sensors/a.json", Status = "ok" });
                drift.Files.Add(new ContentPrPreflightFileReport { Path = "sensors/b.json", Status = "upstream_drift" });
                modal.TakePreflightResponse(drift);
                Assert.That(modal.ErrorMessage, Does.Contain("main @ abc: sensors/b.json."));

                // A workspace that is restored, or keeps a copy more, is not the one that was compared.
                modal.TakePreflightResponse(new ContentPrPreflightResponse { Ok = true, BaseSha = "abc" });
                Assert.IsTrue(modal.RestoreWorkspaceSnapshot(modal.ExportWorkspaceSnapshot()));
                Assert.IsTrue(NotRun());
                modal.TakePreflightResponse(new ContentPrPreflightResponse { Ok = true, BaseSha = "abc" });
                modal.OpenPackInEditor("tacsim.pack.a");
                modal.SetPreserveHistorical("tacsim.pack.a", true);
                Assert.IsTrue(NotRun());
            });
        }
    }
}
