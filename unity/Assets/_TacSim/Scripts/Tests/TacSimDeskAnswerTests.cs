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
                var sent = new List<string>();
                hud.SolarMap.OnCommandRequested += sent.Add;

                hud.SolarMap.SelectOrbitalCluster("ceres_halo");
                string belt = hud.SolarMap.ClusterAutopilotButtonLabelSnapshot;
                hud.SolarMap.SelectBody("mars", "stickney");
                string shown = hud.SolarMap.ClusterAutopilotButtonLabelSnapshot;
                Assert.AreNotEqual(belt, shown, "the label still names the belt that is no longer selected");
                Assert.IsTrue(hud.SolarMap.TriggerClusterAutopilotForTests());

                // The belt that the label names is the belt that the command flies to.
                hud.SolarMap.SelectOrbitalCluster(sent[0].Substring("+helm/autopilot ".Length));
                Assert.AreEqual(shown, hud.SolarMap.ClusterAutopilotButtonLabelSnapshot);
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

                // Only the server's own reset clears it.
                coord.ApplyServerAvatarPanel(JsonNode.Parse(@"{ ""self_id"": ""#7"", ""updates"": { ""#7"": null } }"));
                Assert.AreEqual(PlayerAvatarPreset.StellarTrooperFemale, sheet.SelectedAvatar);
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
