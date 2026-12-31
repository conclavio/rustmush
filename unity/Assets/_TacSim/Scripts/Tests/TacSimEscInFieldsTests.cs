using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// One rule for each field of the client: the first Esc leaves it and the typed words stay, the next Esc closes the window, and a text that
    /// was not sent still stands there when the window opens again. The tabs of the trade terminal have theirs in <see cref="TacSimTerminalTabsTests"/>.
    /// </summary>
    [TestFixture]
    internal sealed class TacSimEscInFieldsTests
    {
        private static List<InputField> FieldsOf(RectTransform window) =>
            window.GetComponentsInChildren<InputField>().Where(field => field.gameObject.activeInHierarchy).ToList();

        /// <summary>The HUD finds the studio by itself, but only where the engine wakes it.</summary>
        private static void WithKeys(string id, Action<ScreenStage> check) => TacSimTerminalTabsTests.WithKeys(id, stage =>
        {
            var active = typeof(TacSimContentStudioModal).GetProperty(nameof(TacSimContentStudioModal.ActiveInstance));
            var before = active.GetValue(null);
            active.SetValue(null, stage.Studio);
            try { check(stage); }
            finally { active.SetValue(null, before); }
        });

        private static RectTransform InFront(ScreenStage stage) => stage.Studio.IsStudioOpen ? stage.Studio.Window : stage.Hud.WindowStack.TopWindow;

        /// <summary>The windows that the picture tool shows with a field in them, and how many fields it finds there at the least.</summary>
        [TestCase("mail-compose", 3)]
        [TestCase("channels-list", 3)]
        [TestCase("squad-party", 4)]
        [TestCase("squad-law", 2)]
        [TestCase("squad-quarters", 1)]
        [TestCase("squad-travel", 1)]
        [TestCase("squad-seats", 2)]
        [TestCase("world-ticket", 3)]
        [TestCase("world-intel", 3)]
        [TestCase("world-site-builder", 2)]
        [TestCase("world-site-proposal", 1)]
        [TestCase("sheet-pilot", 1)]
        [TestCase("cargo-hold", 1)]
        [TestCase("main-palette", 1)]
        [TestCase("main-key-help", 8)]
        [TestCase("options-display", 2)]
        [TestCase("bug-report", 1)]
        [TestCase("mind-workshop-draft", 3)]
        [TestCase("mind-market", 1)]
        [TestCase("mind-trace", 1)]
        [TestCase("studio-npcs", 2)]
        [TestCase("studio-stations", 4)]
        [TestCase("studio-workspace", 3)]
        public void TheFirstEscLeavesTheField_AndTheNextClosesTheWindow(string id, int least) => WithKeys(id, stage =>
        {
            if (id == "sheet-pilot") stage.Hud.CharacterSheet.SelectCustomizerSubTab(3);
            var window = InFront(stage);
            var fields = FieldsOf(window);
            Assert.GreaterOrEqual(fields.Count, least);
            foreach (var field in fields)
            {
                string name = $"{field.name} \"{(field.placeholder as Text)?.text}\"";
                TacSimTerminalTabsTests.Writes(stage, field);
                Assert.IsTrue(stage.Hud.IsTextInputFocused, $"{name}: no key of the game works while the player writes");
                TacSimTerminalTabsTests.Esc(stage, "2");
                Assert.AreEqual(("42", "42", false, true), (field.text, field.textComponent.text, field.isFocused, window.gameObject.activeSelf), name);
                Assert.IsFalse(stage.Hud.IsTextInputFocused, name);
            }
            TacSimTerminalTabsTests.Esc(stage);
            Assert.IsFalse(window.gameObject.activeSelf, TacSimTextFields.Focused?.name);
        });

        /// <summary>The palette has the keys as soon as it opens, so the player wrote nothing to keep.</summary>
        [Test]
        public void AnEmptyPaletteClosesWithTheFirstEsc() => WithKeys("main-palette", stage =>
        {
            var field = FieldsOf(InFront(stage)).Single();
            field.SetTextWithoutNotify(string.Empty);
            field.ActivateInputField();
            UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(field.gameObject);
            stage.Hud.NoteWhoHasTheKeys();
            Assert.IsTrue(stage.Hud.IsTextInputFocused);
            TacSimTerminalTabsTests.Esc(stage);
            Assert.AreEqual((false, false), (stage.Hud.CommandPalette.IsOpen, stage.Hud.IsTextInputFocused));
        });

        [Test]
        public void OnTheSignInEscLeavesTheField_AndTheWordsStay() => WithKeys("login-register", stage =>
        {
            var fields = FieldsOf(stage.Hud.GetComponentsInChildren<RectTransform>().Single(part => part.name == "LoginOverlay"));
            Assert.GreaterOrEqual(fields.Count, 4);
            foreach (var field in fields)
            {
                TacSimTerminalTabsTests.Writes(stage, field);
                TacSimTerminalTabsTests.Esc(stage, "2");
                Assert.AreEqual(("42", false, true), (field.text, field.isFocused, stage.Hud.IsLoginOverlayVisible), field.name);
            }
        });

        // ---- What was not sent still stands there when the window opens again ---------------------------------

        private static void TypeAndLeave(ScreenStage stage, params InputField[] fields)
        {
            foreach (var field in fields)
            {
                TacSimTerminalTabsTests.Writes(stage, field);
                TacSimTerminalTabsTests.Esc(stage, "2");
            }
            TacSimTerminalTabsTests.Esc(stage);
        }

        private static InputField Field(ScreenStage stage, string hint) =>
            stage.Hud.GetComponentsInChildren<InputField>(true).Single(field => ((Text)field.placeholder).text.StartsWith(hint, StringComparison.Ordinal));

        [TestCase("mail-compose", "SocialMailCommsModal", "Recipient pilot", "Subject", "Message body")]
        [TestCase("squad-law", "SocialMailCommsModal", "Category", "Write a personal")]
        [TestCase("world-ticket", "SceneAndSignalIntelModal", "New request title", "Describe support", "Reply to selected")]
        [TestCase("bug-report", "BugReport", "")]
        [TestCase("main-key-help", "KeybindsAndMacrosModal", "")]
        public void AnUnsentTextIsThereAgain(string id, string window, params string[] hints) => WithKeys(id, stage =>
        {
            var hud = stage.Hud;
            var fields = hints[0].Length > 0 ? hints.Select(hint => Field(stage, hint)).ToArray() : FieldsOf(InFront(stage)).ToArray();
            TypeAndLeave(stage, fields);
            Assert.IsFalse(hud.IsModalOpen);
            if (window == "BugReport") hud.AskForBugReport();
            else if (window == "KeybindsAndMacrosModal") hud.KeybindHelp.SetOpen(true);
            else if (window == "SocialMailCommsModal") hud.SocialModal.SetOpen(true);
            else hud.SceneIntelModal.SetOpen(true);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var field in fields) Assert.AreEqual("42", field.text, field.name);
        });

        [Test]
        public void AnOwnDescriptionThatIsNotSavedIsThereAgain() => WithKeys("sheet-pilot", stage =>
        {
            var sheet = stage.Hud.CharacterSheet;
            var field = stage.Hud.GetComponentsInChildren<InputField>(true).Single(one => one.name == "DescriptionInput");
            sheet.SelectCustomizerSubTab(3);
            sheet.SetOwnDescription("before");
            TypeAndLeave(stage, field);
            sheet.SetOpen(true);
            sheet.SetOwnDescription("before");
            Assert.AreEqual("42", field.text);
        });

        /// <summary>Each letter goes into the working copy. The old text must not go in there after Esc, or `Check` and `Save` would send that.</summary>
        [Test]
        public void TheWorkingCopyOfAProgramHasWhatWasTyped() => WithKeys("mind-workshop-draft", stage =>
        {
            var minds = stage.Minds;
            var field = FieldsOf(minds.Window).Single(one => one.name == "RhaiEditorBox");
            Assert.AreEqual(field.text, minds.LoadedDraft.Str("source"));
            TacSimTerminalTabsTests.Writes(stage, field);
            TacSimTerminalTabsTests.Esc(stage, "2");
            Assert.AreEqual(("42", "42", true), (field.text, minds.LoadedDraft.Str("source"), minds.IsDraftDirty));
            TacSimTerminalTabsTests.Esc(stage);
            Assert.IsFalse(minds.IsTerminalOpen);
            minds.SetTerminalOpen(true);
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(("42", "42", true), (field.text, minds.LoadedDraft.Str("source"), minds.IsDraftDirty));
        });

        [Test]
        public void ASizeThatIsNotAppliedStays_UntilAnotherOneIsChosen() => WithKeys("options-display", stage =>
        {
            var options = stage.Hud.DisplayOptions;
            var fields = FieldsOf(InFront(stage)).ToArray();
            TypeAndLeave(stage, fields);
            options.SetOpen(true);
            Assert.AreEqual("42 42", string.Join(" ", fields.Select(field => field.text)));
            Assert.IsTrue(options.TryApplyCustomResolution("1700", "950"));
            Assert.AreEqual("1700 950", string.Join(" ", fields.Select(field => field.text)));
            fields[0].text = "1";
            Assert.IsTrue(options.TryApplyCustomResolution("1700", "950"));
            Assert.AreEqual("1700", fields[0].text, "it shows what became of the size");
        });

        [Test]
        public void TheWordsOfARoomThatAreNotAppliedStay_UntilAnotherRoomIsPicked() => WithKeys("studio-stations", stage =>
        {
            var field = FieldsOf(stage.Studio.Window).Single(one => one.name == "RoomNameInput");
            string before = field.text;
            TypeAndLeave(stage, field);
            stage.Studio.SetStudioOpen(true);
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual("42", field.text);
            Assert.AreNotEqual("42", before);
        });

        // ---- The rest of the rule -----------------------------------------------------------------------------

        [Test]
        public void EscInAFieldDropsAFirstPress_InEachWindow() => WithKeys("squad-party-confirm", stage =>
        {
            var press = new TacSimSecondPress();
            Assert.IsFalse(press.Press("anything"));
            TacSimTerminalTabsTests.Writes(stage, FieldsOf(InFront(stage)).First());
            Assert.IsTrue(press.Waits);
            TacSimTerminalTabsTests.Esc(stage);
            Assert.AreEqual((false, true), (press.Waits, stage.Hud.SocialModal.IsOpen));
        });

        /// <summary>A field that is made by hand has the engine's Esc, and holds back no key of the game.</summary>
        [Test]
        public void EachFieldIsMadeInOnePlace()
        {
            string runtime = System.IO.Path.GetDirectoryName(System.IO.Path.GetDirectoryName(
                System.IO.Path.Combine(RecordedPortServer.Root(Own), Own)));
            var byHand = System.IO.Directory.GetFiles(runtime, "*.cs", System.IO.SearchOption.AllDirectories)
                .Where(file => !file.EndsWith("TacSimTextFields.cs", StringComparison.Ordinal))
                .Where(file => System.IO.File.ReadAllText(file) is var text && (text.Contains("AddComponent<InputField>") || text.Contains("typeof(InputField)")))
                .Select(System.IO.Path.GetFileName);
            CollectionAssert.IsEmpty(byHand);
        }

        private const string Own = "unity/Assets/_TacSim/Scripts/Runtime/UI/TacSimTextFields.cs";

        /// <summary>The minds and the studio can stand without a HUD, and hear the key themselves then.</summary>
        [Test]
        public void AFieldSaysThatThisEscWasForIt()
        {
            var go = new GameObject("Plain");
            try
            {
                var field = TacSimTextFields.AddTo(go);
                field.text = "before";
                field.ActivateInputField();
                field.text = "after";
                string heard = null;
                field.onEndEdit.AddListener(words => heard = words);
                Assert.IsFalse(TacSimTextFields.TookEsc);
                TacSimTerminalTabsTests.InAFrame(string.Empty, () => field.OnUpdateSelected(new UnityEngine.EventSystems.BaseEventData(null)));
                Assert.AreEqual(("after", "after", false, true), (field.text, heard, field.isFocused, TacSimTextFields.TookEsc));
                ScreenStage.AMoment();
                Assert.IsFalse(TacSimTextFields.TookEsc);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(go);
            }
        }
    }
}
