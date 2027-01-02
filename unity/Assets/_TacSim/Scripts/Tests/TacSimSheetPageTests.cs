using System;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The page `Sheet` of the dossier: the sheet as the schema has it, and the three ways in which there is none.</summary>
    [TestFixture]
    internal sealed class TacSimSheetPageTests
    {
        private static void With(string id, Action<ScreenStage> check, Action<ScreenStage> change = null) => TacSimRigsPageTests.With(id, check, change);
        private static string Words(ScreenStage stage) => stage.Hud.SheetPage.Words;
        private static JsonNode SheetOn(ScreenStage stage) => stage.Parts["sheet"];

        private static (int Filled, int Of)[] Dots(ScreenStage stage) => stage.Hud.Dossier.Into.GetComponentsInChildren<RectTransform>(true).Where(one => one.name == TacSimSheetCard.DotsName && one.gameObject.activeInHierarchy)
            .Select(one => one.GetComponentsInChildren<Image>(false)).Select(dots => (dots.Count(dot => dot.sprite == TacSimPanelShapes.Of(TacSimPanelShape.Disc)), dots.Length)).ToArray();

        [Test]
        public void TheSheetHasItsNameItsWordAndItsRatings_AsDotsAndAsFigures() => With("sheet-page", stage =>
        {
            foreach (string line in new[] { "Ann Marchetti", "APPROVED", "IDENTITY", "Callsign", "RA", "Concept", "A hauler who counts every gram", "PILOT RATINGS, OF 5", "Gunnery", "Piloting", "Sensors" }) StringAssert.Contains(line, Words(stage));
            CollectionAssert.AreEqual(new[] { (3, 5), (4, 5), (2, 5) }, Dots(stage));
            StringAssert.Contains("Gunnery: 3, Piloting: 4, Sensors: 2", string.Join(", ", stage.Hud.Dossier.State.Sheet.Sections[1].Fields.Select(field => $"{field.Label}: {field.Says}")));
            foreach (string figure in new[] { "3", "4", "2" }) CollectionAssert.Contains(Words(stage).Split('\n'), figure);
            Assert.AreEqual(1, Words(stage).Split('\n').Count(line => line == "Ann Marchetti"), "the name is the head and no row");
            StringAssert.DoesNotContain("tacsim", Words(stage));
        });

        [TestCase("approved", "APPROVED")]
        [TestCase("pending (job #12)", "WAITS FOR APPROVAL")]
        [TestCase("unapproved", "NOT HANDED IN YET")]
        [TestCase("sent_back (job #3)", "SENT BACK")]
        [TestCase("", "UNKNOWN")]
        public void TheApprovalStandsInWords_WithoutTheNumberOfItsJob(string state, string tag) => With("sheet-page", stage =>
        {
            CollectionAssert.Contains(Words(stage).Split('\n'), tag);
            Assert.IsFalse(Regex.IsMatch(Words(stage), @"#\d|\bjob\b", RegexOptions.IgnoreCase));
        }, stage => SheetOn(stage)["approved"] = JsonNode.Parse($@"{{""state"":""{state}"",""approved"":{(state == "approved" ? "true" : "false")}}}"));

        [Test]
        public void AFieldThatTheClientDoesNotKnowStandsAsItCame_AndOneOfTheStaffNever() => With("sheet-page", stage =>
        {
            string words = Words(stage);
            StringAssert.Contains("PILOT RATINGS\n", words + "\n", "they have not all as many dots");
            foreach (string line in new[] { "Home port", "Ceres", "Flights", "1,204".Replace(",", string.Empty), "Badge", "none", "Seal" }) StringAssert.Contains(line, words);
            foreach (string secret in new[] { "Certifications", "Heavy lift", "Reputation", "STANDING", "-3" }) StringAssert.DoesNotContain(secret, words);
            Assert.AreEqual("unknown", stage.Hud.Dossier.State.Sheet.Sections[0].Fields.Single(field => field.Id == "seal").Says);
            StringAssert.DoesNotContain("%", words);
        }, stage =>
        {
            var sheet = SheetOn(stage);
            void Field(int section, string field) => sheet["schema"]["sections"][section]["fields"].Add(JsonNode.Parse(field));
            Field(0, @"{""id"":""home"",""label"":""Home port"",""ty"":{""kind"":""port""}}");
            Field(0, @"{""id"":""flights"",""label"":""Flights"",""ty"":{""kind"":""number"",""min"":0,""max"":5000}}");
            Field(0, @"{""id"":""badge"",""label"":""Badge"",""ty"":{""kind"":""text""}}");
            Field(0, @"{""id"":""seal"",""label"":""Seal"",""ty"":{""kind"":""stamp""}}");
            Field(1, @"{""id"":""luck"",""label"":""Luck"",""ty"":{""kind"":""dots"",""min"":0,""max"":3}}");
            sheet["schema"]["sections"].Add(JsonNode.Parse(@"{""id"":""standing"",""label"":""Standing"",""layout"":""map"",""fields"":[{""id"":""certifications"",""label"":""Certifications"",""staff_only"":true,""ty"":{""kind"":""map"",""value"":{""kind"":""text""}}},{""id"":""reputation"",""label"":""Reputation"",""staff_only"":true,""ty"":{""kind"":""number"",""min"":-5,""max"":5}}]}"));
            ScreenPictures.Puts(sheet["data"], @"{""home"":""Ceres"",""flights"":1204,""seal"":{""a"":1},""luck"":2,""certifications"":{""lift"":""Heavy lift""},""reputation"":-3}");
        });

        [Test]
        public void ARatingThatNobodyToldIsUnknown_AndHasNoDot() => With("sheet-page", stage =>
        {
            StringAssert.Contains("unknown", Words(stage));
            CollectionAssert.AreEqual(new[] { (0, 0), (4, 5), (2, 5) }, Dots(stage));
        }, stage => SheetOn(stage)["data"]["gunnery"] = JsonNode.Null);

        [Test]
        public void EmptyWordsReadNone_AndANameThatIsMissingSaysSo() => With("sheet-page", stage =>
        {
            StringAssert.Contains("No name yet", Words(stage));
            Assert.AreEqual(2, Words(stage).Split('\n').Count(line => line == TacSimSheetPage.None));
        }, stage => ScreenPictures.Puts(SheetOn(stage)["data"], @"{""name"":"""",""callsign"":"""",""concept"":""""}"));

        // ---- Without a sheet --------------------------------------------------------------------------------------------------------

        [Test]
        public void WithoutASheetTheServerSaysSo_AndThePageSaysHowToGetOne() => With("sheet-missing", stage =>
        {
            StringAssert.Contains(ScreenPictures.RestNoSheet, Words(stage));
            StringAssert.Contains(TacSimSheetPage.HowToGetOne, Words(stage));
            var sent = new System.Collections.Generic.List<string>();
            stage.Hud.OnCommandSubmitted += sent.Add;
            stage.Press(TacSimSheetPage.WriteIt);
            stage.Pass(100);
            CollectionAssert.IsEmpty(sent);
            Assert.AreEqual("+chargen", stage.Hud.ChatInputForTests.text);
            Assert.IsTrue(stage.Hud.Dossier.IsOpen);
            // The line can be another one the next time.
            ScreenPictures.AnswersTheSheetWith(stage, ScreenPictures.Refuses(ScreenPictures.AskedTooFast));
            ScreenStage.AMoment();
            stage.Hud.Dossier.ButtonOf(TacSimSheetPage.AgainId).Button.onClick.Invoke();
            TacSimRigsPageTests.Settle(stage);
            StringAssert.Contains(ScreenPictures.AskedTooFast, Words(stage));
        });

        [Test]
        public void ARefusedRefreshKeepsTheSheetThatCame_Paler_AndTellsNobodyHowToGetOne() => With("sheet-page", stage =>
        {
            CanvasGroup Paper() => stage.Hud.Dossier.Into.GetComponentsInChildren<CanvasGroup>(true).Single(one => one.name == "SheetPaper");
            var answers = stage.Server.Other;
            ScreenPictures.AnswersTheSheetWith(stage, ScreenPictures.Refuses(ScreenPictures.AskedTooFast));
            stage.Hud.Dossier.Ask();
            TacSimRigsPageTests.Settle(stage);
            string words = Words(stage);
            StringAssert.Contains($"This may be out of date. {ScreenPictures.AskedTooFast}", words);
            foreach (string line in new[] { "Ann Marchetti", "APPROVED", "Gunnery" }) StringAssert.Contains(line, words);
            StringAssert.DoesNotContain("+chargen", words);
            Assert.AreEqual(TacSimKitRows.OldAlpha, Paper().alpha);
            stage.Server.Other = answers;
            stage.Hud.Dossier.Ask();
            TacSimRigsPageTests.Settle(stage);
            StringAssert.DoesNotContain(ScreenPictures.AskedTooFast, Words(stage));
            Assert.AreEqual(1f, Paper().alpha);
            // The sheet of one character says nothing of the next one.
            stage.Hud.Dossier.State.Reset();
            stage.Hud.Dossier.State.RefuseSheet(ScreenPictures.RestNoSheet);
            stage.Hud.Dossier.Draw();
            StringAssert.Contains(TacSimSheetPage.HowToGetOne, Words(stage));
            StringAssert.DoesNotContain("Gunnery", Words(stage));
        });

        [Test]
        public void WhenNothingCameThePageOffersToAskAgain() => With("sheet-page", stage =>
        {
            Assert.AreEqual("Loading...", Words(stage));
            for (int i = 0; i < TacSimDossierState.SheetWait + 1f; i++) ScreenStage.AMoment();
            TacSimRigsPageTests.Settle(stage);
            StringAssert.Contains(TacSimSheetPage.NoneCame, Words(stage));
            StringAssert.DoesNotContain("+chargen", Words(stage));
            stage.Hud.Dossier.ButtonOf(TacSimSheetPage.AgainId).Button.onClick.Invoke();
            Assert.AreEqual("Loading...", Words(stage), "it was asked for again");
        }, stage => ScreenPictures.AnswersTheSheetWith(stage, null));

        [Test]
        public void TheWordsOfAnotherStateGoWithIt() => With("sheet-missing", stage =>
        {
            StringAssert.DoesNotContain("APPROVED", Words(stage));
            StringAssert.DoesNotContain("Gunnery", Words(stage));
            stage.Hud.Dossier.State.TellSheet(SheetOn(stage));
            stage.Hud.Dossier.Draw();
            StringAssert.Contains("Gunnery", Words(stage));
            foreach (string gone in new[] { TacSimSheetPage.WriteIt, ScreenPictures.RestNoSheet }) StringAssert.DoesNotContain(gone, Words(stage));
            Assert.IsNull(stage.Hud.Dossier.ButtonOf(TacSimSheetPage.AgainId));
        });

        [Test]
        public void ALongConceptStandsWholeUnderItsName() => With("sheet-page", stage =>
        {
            string concept = SheetOn(stage)["data"].Str("concept");
            var text = stage.Hud.Dossier.Into.GetComponentsInChildren<Text>(true).Single(one => one.text == concept && one.gameObject.activeInHierarchy);
            Assert.LessOrEqual(text.rectTransform.sizeDelta.x, 491f);
            Assert.AreEqual(HorizontalWrapMode.Wrap, text.horizontalOverflow);
            Assert.GreaterOrEqual(text.rectTransform.sizeDelta.y, 2f * TacSimPagePen.Body);
        }, stage => SheetOn(stage)["data"]["concept"] = JsonNode.FromString("A hauler who counts every gram, twice on the way out and once more on the way home, and who writes all of it down by hand"));
    }
}
