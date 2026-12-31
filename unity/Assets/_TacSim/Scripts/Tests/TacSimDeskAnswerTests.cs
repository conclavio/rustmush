using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using NUnit.Framework.Interfaces;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

[assembly: TacSim.Tests.BlurTextFields]

namespace TacSim.Tests
{
    /// <summary>
    /// A test may leave a window open in a HUD that it never destroys. Its focused field would hold the hotkeys
    /// back in the tests that follow.
    /// </summary>
    [AttributeUsage(AttributeTargets.Assembly)]
    public sealed class BlurTextFieldsAttribute : Attribute, ITestAction
    {
        private static readonly FieldInfo All = typeof(TacSimTextFields).GetField("_all", BindingFlags.Static | BindingFlags.NonPublic);

        public ActionTargets Targets => ActionTargets.Test;
        public void BeforeTest(ITest test) => ((List<InputField>)All.GetValue(null)).Clear();
        public void AfterTest(ITest test) { }
    }

    /// <summary>Desks that answered wrongly (doc 53a, unit CL.2b).</summary>
    public sealed class TacSimDeskAnswerTests
    {
        [Test]
        public void EveryTextField_HoldsTheHotkeysBack()
        {
            // The Content Studio's two keep a list of their own.
            var own = new[] { "TacSimTextFields.cs", "TacSimContentStudioModal.cs", "TacSimStationLayoutView.cs" };
            string runtime = Path.GetDirectoryName(Path.GetDirectoryName(ScriptPath("Runtime/UI/TacSimTextFields.cs")));
            var bad = Directory.GetFiles(runtime, "*.cs", SearchOption.AllDirectories)
                .Where(f => !own.Contains(Path.GetFileName(f)))
                .Where(f => File.ReadAllText(f) is string text && (text.Contains("AddComponent<InputField>") || text.Contains("typeof(InputField)")))
                .Select(Path.GetFileName).ToList();
            CollectionAssert.IsEmpty(bad, "make the field with TacSimTextFields.AddTo");

            var root = new GameObject("TextFieldsRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                foreach (var part in root.GetComponentsInChildren<Transform>(true))
                    part.gameObject.SetActive(part.name != "LoginOverlay");
                var fields = root.GetComponentsInChildren<InputField>(false);
                Assert.Greater(fields.Length, 10);
                foreach (var field in fields) field.DeactivateInputField();
                Assert.IsFalse(hud.IsTextInputFocused);
                foreach (var field in fields)
                {
                    field.ActivateInputField();
                    Assert.IsTrue(hud.IsTextInputFocused, field.gameObject.name);
                    field.DeactivateInputField();
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void SelectBody_NamesTheBeltThatTheAutopilotPressSends()
        {
            var root = new GameObject("BeltLabelRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""venue"": """",
                    ""ship"": { ""hull_id"": ""#995"", ""hull_name"": ""Belt Prospector"", ""docked"": false } }"));
                hud.SolarMap.ApplyChartFrame(TacSim.Space.TacSimSolarChartFrame.FromJson(JsonNode.Parse(@"{ ""chart"": {
                    ""vantage"": { ""body"": ""ceres"", ""port"": """" },
                    ""bodies"": [ { ""id"": ""ceres"", ""label"": ""Ceres"", ""r_au"": 2.77, ""here"": true }, { ""id"": ""mars"", ""label"": ""Mars"", ""r_au"": 1.52 } ],
                    ""routes"": [] } }")));
                hud.BindOpenSpaceStage(root);
                var sent = new List<string>();
                hud.SolarMap.OnCommandRequested += sent.Add;

                hud.SolarMap.SelectOrbitalCluster("kirkwood_gap_3_1");
                Assert.AreEqual("Autopilot to Kirkwood 3:1 Gap", hud.SolarMap.ClusterAutopilotButtonLabelSnapshot);
                // A port is picked now, and no belt stands in for the one that was.
                hud.SolarMap.SelectBody("mars", "stickney");
                Assert.IsFalse(hud.SolarMap.IsClusterAutopilotVisible);
                Assert.IsFalse(hud.SolarMap.TriggerSelectedClusterAutopilot());

                // The belt that the label names is the belt that the command flies to.
                hud.SolarMap.SelectOrbitalCluster("ceres_halo");
                Assert.AreEqual("Autopilot to Ceres Halo", hud.SolarMap.ClusterAutopilotButtonLabelSnapshot);
                Time.unscaledTime += 0.6f;
                hud.SolarMap.TriggerSelectedClusterAutopilot();
                Assert.IsTrue(hud.SolarMap.TriggerSelectedClusterAutopilot());
                CollectionAssert.AreEqual(new[] { "+helm/autopilot ceres_halo" }, sent);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void AvatarKeyframeWithoutALook_KeepsThePickAndSendsItOnce()
        {
            var root = new GameObject("AvatarKeyframeRoot");
            try
            {
                var coord = root.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var sent = new List<string>();
                coord.OnCommandDispatched += sent.Add;
                TacSimPortFeedTests.SayNothingChanged(MushWsClient.LatestInstance);
                var sheet = coord.Hud.CharacterSheet;
                var none = JsonNode.Parse(@"{ ""self_id"": ""#7"", ""self_avatar"": null, ""avatars"": {} }");

                coord.ApplyServerAvatarPanel(none);
                Assert.AreEqual(0, sent.Count, "the default look needs no command");

                var astra = TacSimAvatarProfile.CreateDefault(PlayerAvatarPreset.StellarGirlAstra);
                sheet.SetAvatarProfile(astra, markSynced: false);
                coord.ApplyServerAvatarPanel(none);
                coord.ApplyServerAvatarPanel(none);
                CollectionAssert.AreEqual(new[] { "+avatar/set " + astra.ToWireSpec() }, sent);
                Assert.AreEqual(PlayerAvatarPreset.StellarGirlAstra, sheet.SelectedAvatar);

                // A room view brings a keyframe while the player edits.
                sheet.SetOpen(true);
                sheet.CycleHair(1);
                string edit = sheet.CurrentAvatarProfile.ToWireSpec();
                coord.ApplyServerAvatarPanel(JsonNode.Parse(@"{ ""self_id"": ""#7"", ""self_avatar"": """ + astra.ToWireSpec() + @""" }"));
                Assert.AreEqual(edit, sheet.CurrentAvatarProfile.ToWireSpec());
                Assert.AreEqual(edit, coord.ActiveAvatarProfileForTests.ToWireSpec());
                sheet.SetOpen(false);
                Assert.AreEqual(astra.ToWireSpec(), sheet.CurrentAvatarProfile.ToWireSpec());

                // The server's own reset clears it.
                coord.ApplyServerAvatarPanel(JsonNode.Parse(@"{ ""self_id"": ""#7"", ""updates"": { ""#7"": null } }"));
                Assert.AreEqual(PlayerAvatarPreset.StellarTrooperFemale, sheet.SelectedAvatar);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void AvatarResetOnAnotherDevice_IsNotSentBack()
        {
            var root = new GameObject("AvatarResetRoot");
            try
            {
                var coord = root.AddComponent<TacSimGameCoordinator>();
                coord.EnsureSubsystems();
                var sent = new List<string>();
                coord.OnCommandDispatched += sent.Add;
                var sheet = coord.Hud.CharacterSheet;
                // The login window remembers the look too, and would send it at the next login.
                coord.Hud.SelectAvatar(PlayerAvatarPreset.StellarGirlAstra);

                // The look that this device kept from the server.
                sheet.SetAvatarProfile(TacSimAvatarProfile.CreateDefault(PlayerAvatarPreset.StellarGirlAstra), markSynced: true);
                coord.ApplyServerAvatarPanel(JsonNode.Parse(@"{ ""self_id"": ""#7"", ""self_avatar"": null, ""avatars"": {} }"));
                Assert.AreEqual(0, sent.Count);
                Assert.AreEqual(PlayerAvatarPreset.StellarTrooperFemale, sheet.SelectedAvatar);
                Assert.AreEqual(PlayerAvatarPreset.StellarTrooperFemale, coord.Hud.LoginAvatarPick);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void SavedLook_IsFoundByTheKeyThatTheLoginGives()
        {
            Assert.AreEqual("look.#7", TacSimAvatarProfile.ScopedPrefKey("look", "#7"));
            Assert.AreEqual("look.#7", TacSimAvatarProfile.ScopedPrefKey("look", "7"));
        }

        [Test]
        public void MailRows_NameTheirMessageAndOpeningTheTabSendsNothing()
        {
            var root = new GameObject("MailFolderRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var sent = new List<string>();
                hud.SocialModal.OnCommandRequested += sent.Add;
                hud.SocialModal.SetOpen(true, SocialModalTab.Mail);
                hud.SocialModal.ApplyMailPanel(JsonNode.Parse(@"{ ""folder"": ""inbox"", ""entries"": [
                    { ""index"": 1, ""id"": 42, ""from"": { ""name"": ""Zoe"" }, ""subject"": ""Hi"", ""status"": ""unread"" }] }"));
                Assert.AreEqual(0, sent.Count, "a line would enter a letter that the player composes, and drop a void offer");
                var row = root.GetComponentsInChildren<Transform>(true).First(t => t.name == "MailRow_0");
                foreach (var button in row.GetComponentsInChildren<Button>(true)) button.onClick.Invoke();
                CollectionAssert.AreEqual(new[] { "@mail id:42", "@mail/delete id:42" }, sent);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        [Test]
        public void SoldOre_LeavesTheQuestToFinish_AndARigInTheBayIsNotAskedFor()
        {
            var root = new GameObject("SoldOreRoot");
            try
            {
                var hud = root.AddComponent<TacSimHudController>();
                hud.BuildHud();
                var trade = new TacSimTradeAndShipState();
                hud.BindTradeState(trade);
                trade.ApplyPortTradeFeed(JsonNode.Parse(@"{ ""enabled"": true, ""venue"": ""ceres"", ""listings"": [], ""ship"": { ""hull_id"": ""#99"", ""stowage"": { ""cargo_kg"": 0, ""items"": [] } } }"));
                var journal = hud.QuestJournal;
                var sent = new List<string>();
                journal.OnCommandRequested += sent.Add;
                void Apply(bool here) => journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Scan, Sound, and Mine a Landing Site"",
                        ""turn_in_id"": ""#31"",
                        ""ready_to_finish"": true,
                        ""can_finish_now"": " + (here ? "true" : "false") + @",
                        ""finish_cmd"": ""+quest/finish #31"",
                        ""checkpoints"": [{ ""id"": ""mine_carbon_ore"", ""title"": ""Mine 1t carbon_ore"", ""checked"": true, ""live_ready"": true }]
                    }]
                }")));

                Apply(true);
                journal.OpenQuestDialogByKey("tacsim.quests.guided_onboarding/quest.guide_06_surface_mining");
                Assert.IsTrue(journal.PressPrimary());
                Assert.AreEqual("+quest/finish #31", sent[sent.Count - 1]);

                // With the giver elsewhere, the rig's own status decides.
                Apply(false);
                Assert.IsFalse(journal.HasActiveStep6RigRecovery(out _), "no status yet: nothing says that the rig is out");
                journal.ObserveRigStatus(JsonNode.Parse(@"{ ""rig"": { ""slot"": 1, ""state"": ""out"" } }"));
                Assert.IsTrue(journal.HasActiveStep6RigRecovery(out _));
                journal.ObserveRigStatus(JsonNode.Parse(@"{ ""rig"": { ""slot"": 1, ""state"": ""bay"" } }"));
                Assert.IsFalse(journal.HasActiveStep6RigRecovery(out _));
                Apply(false);
                Assert.IsFalse(journal.HasActiveStep6RigRecovery(out _), "a new quest list keeps the rig's status");
                Assert.IsFalse(journal.TryGetStowageAwareSuggestedCommand(journal.LatestPanel.Active[0], out _, out string next), next);

                // A step is verified away from the giver, but the rig comes home first.
                void Pending(bool here) => journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{
                    ""schema"": 1,
                    ""active"": [{
                        ""key"": ""tacsim.quests.guided_onboarding/quest.guide_06_surface_mining"",
                        ""title"": ""Scan, Sound, and Mine a Landing Site"",
                        ""turn_in_id"": ""#31"",
                        ""turn_in_here"": " + (here ? "true" : "false") + @",
                        ""can_check_now"": true,
                        ""check_cmd"": ""+quest/check #31"",
                        ""checkpoints"": [{ ""id"": ""mine_carbon_ore"", ""title"": ""Mine 1t carbon_ore"", ""checked"": false, ""live_ready"": true }]
                    }]
                }")));
                journal.OpenQuestDialogByKey("tacsim.quests.guided_onboarding/quest.guide_06_surface_mining");
                Pending(false);
                Assert.AreEqual("Verify objective", journal.DialogPrimaryLabelSnapshot);
                Pending(true);
                Assert.AreEqual("Verify and turn in", journal.DialogPrimaryLabelSnapshot);
                journal.ObserveRigStatus(JsonNode.Parse(@"{ ""rig"": { ""slot"": 1, ""state"": ""out"" } }"));
                Pending(true);
                Assert.AreEqual("Verify and turn in", journal.DialogPrimaryLabelSnapshot);
                Pending(false);
                Assert.AreEqual("Recover rig", journal.DialogPrimaryLabelSnapshot);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(root);
            }
        }

        private static string ScriptPath(string relative)
        {
            for (string dir = Directory.GetCurrentDirectory(); !string.IsNullOrEmpty(dir); dir = Directory.GetParent(dir)?.FullName)
                foreach (string assets in new[] { "Assets", Path.Combine("unity", "Assets") })
                {
                    string path = Path.Combine(dir, assets, "_TacSim", "Scripts", relative);
                    if (File.Exists(path)) return path;
                }
            throw new FileNotFoundException(relative);
        }
    }
}
