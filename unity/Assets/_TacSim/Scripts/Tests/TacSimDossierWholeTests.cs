using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The dossier with its five pages as the player has it, in each of its pictures beside the recorded server: what each act sends and after how many
    /// presses, what each page asks for, that nothing is amber, and that the words keep the rules. What the pages say is held by their own tests.
    /// </summary>
    [TestFixture]
    internal sealed class TacSimDossierWholeTests
    {
        private static IEnumerable<string> Pictures => ScreenPictures.All.Where(one => one.At.StartsWith("sheet ", StringComparison.Ordinal)).Select(one => one.Id);

        private static void With(string id, Action<ScreenStage> check)
        {
            var picture = ScreenPictures.All.Single(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            stage.Hud.BindWsClient(stage.Server.Client);
            Settle(stage);
            foreach (var go in picture.Go)
            {
                go(stage);
                Settle(stage);
            }
            stage.CheckPlace(picture);
            check(stage);
        }

        private static void Settle(ScreenStage stage)
        {
            stage.Pass(ScreenStage.SettleMs);
            ((RectTransform)stage.Hud.Dossier.Frame.Root.transform.parent).sizeDelta = new Vector2(1600f, 900f);
            typeof(TacSimHudController).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(stage.Hud, null);
        }

        /// <returns>What went to the server at this press.</returns>
        private static string[] Press(ScreenStage stage, string id)
        {
            ScreenStage.AMoment();
            stage.Server.Commands.Clear();
            var button = stage.Hud.Dossier.ButtonOf(id);
            Assert.IsNotNull(button, $"no button for {id}");
            if (button.Button.interactable) button.Button.onClick.Invoke();
            stage.Pass(50d);
            return stage.Server.Commands.ToArray();
        }

        /// <summary>Every act of the window that sends a line, in a picture where it is on. What spends or cannot be undone goes out on the second press. The way
        /// out of character is held by <see cref="TacSimDossierTests"/>, and the posture by <see cref="TacSimShipPageTests"/>.</summary>
        [TestCase("look-none", TacSimDossier.SaveLookId, "+avatar/set v1:a=trooper_f;", false)]
        [TestCase("avatar-hair", TacSimDossier.SaveLookId, "+avatar/set v1:a=trooper_f;", false)]
        [TestCase("avatar-hair", TacSimReadCard.SaveId, "@desc me=Walks like someone used to low spin.", false)]
        [TestCase("sheet-pilot", TacSimDossier.RemoveLookId, "+avatar/reset", true)]
        [TestCase("sheet-pilot", TacSimPortActs.LicenseId, "+license/buy go", true)]
        [TestCase("license-none", TacSimPortActs.LicenseId, "+license/buy go", true)]
        [TestCase("self-stranded", TacSimConditionRows.ExtractId, "+sortie/extract", true)]
        [TestCase("charter-enough", TacSimShipRows.BuyId, "+coop/buyout", true)]
        [TestCase("charter-desk", TacSimShipRows.ReleaseId, "+coop/release", true)]
        [TestCase("coop-charter", "release:#892", "+ship/release #892", true)]
        [TestCase("trade-captives", "release:#893", "+ship/release #893", true)]
        public void EachAct_SendsItsCommand(string picture, string id, string command, bool takesTwo) => With(picture, stage =>
        {
            // The picture can have pressed once already.
            TacSimSecondPress.DropWaiting();
            stage.Hud.Dossier.Draw();
            if (takesTwo) CollectionAssert.IsEmpty(Press(stage, id), "the first press sends nothing");
            string sent = Press(stage, id).Single();
            if (command.Contains("=")) StringAssert.StartsWith(command, sent);
            else Assert.AreEqual(command, sent);
        });

        /// <summary>Each page alone, and the store keeps what the others have brought.</summary>
        [Test]
        public void EachPage_AsksForItsOwnFeeds()
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "dossier-feeds" });
            stage.Hud.BindWsClient(stage.Server.Client);
            Settle(stage);
            string[] Asks(TacSimDossierPage page)
            {
                stage.Hud.OpenDossier(TacSimDossierPage.Sheet);
                Settle(stage);
                stage.Server.Asked.Clear();
                stage.Hud.OpenDossier(page);
                Settle(stage);
                Settle(stage);
                return stage.Server.Asked.Select(ask =>
                {
                    int at = ask.IndexOf(' ');
                    var asks = JsonNode.Parse(ask.Substring(at + 1));
                    return string.Join(" ", new[] { ask.Substring(0, at), asks.Str("hull_id", null), string.Join(" ", asks["sections"].AsArray().Select(one => one.AsString()).OrderBy(one => one, StringComparer.Ordinal)) }.Where(one => one != null));
                }).OrderBy(ask => ask, StringComparer.Ordinal).ToArray();
            }
            Asks(TacSimDossierPage.Sheet);
            CollectionAssert.AreEqual(new[] { "port.fleet crew_status", "port.operations license" }, Asks(TacSimDossierPage.Pilot));
            CollectionAssert.AreEqual(new[] { "port.finance coop my_listings obligations", "port.fleet captives crew_status" }, Asks(TacSimDossierPage.Ship));
            CollectionAssert.AreEqual(new[] { "port.industry #449 bay" }, Asks(TacSimDossierPage.SpaceFit));
            CollectionAssert.AreEqual(new[] { "port.operations rigs" }, Asks(TacSimDossierPage.Rigs));
            CollectionAssert.IsEmpty(Asks(TacSimDossierPage.Sheet));
            CollectionAssert.IsEmpty(stage.Server.Commands.Where(line => !line.StartsWith("+quest/")), "to look sends nothing");
        }

        /// <summary>The quest has no line here, and no button of the window is the next step.</summary>
        [TestCaseSource(nameof(Pictures))]
        public void NothingIsAmber_AndTheWordsKeepTheRules(string id) => With(id, stage =>
        {
            var window = stage.Hud.Dossier;
            CollectionAssert.IsEmpty(window.Frame.Root.GetComponentsInChildren<Graphic>().Where(one => one.color.a > 0f && (Color32)one.color is var ink && (ink.r, ink.g, ink.b) == Of(TacSimPalette.Amber)).Select(one => one.name));
            CollectionAssert.IsEmpty(window.Frame.Root.GetComponentsInChildren<TacSimKitTouch>().Where(one => one.On?.Kind == TacSimKitKind.Quest || one.On?.Kind == TacSimKitKind.Way).Select(one => one.On.Id));
            string words = window.Words;
            foreach (string whole in OfTheServer(stage)) words = words.Replace(whole, string.Empty);
            StringAssert.DoesNotMatch(@"(?i)\b(he|she|her|him|his|hers|weapons?|licence|colour|hit|odds|chance|lock|best|recommended|forecast)\b|\bIC\b", words);

            (byte, byte, byte) Of(Color color) => ((Color32)color) is var ink ? (ink.r, ink.g, ink.b) : default;
        });

        /// <summary>The sentences that are not the client's: they stand whole, also when they say `her`.</summary>
        private static IEnumerable<string> OfTheServer(ScreenStage stage)
        {
            var all = new List<string> { ScreenPictures.LongWords, ScreenPictures.LongWords + " Hums.", ScreenPictures.OwnWords, ScreenPictures.LineOfTheGame, ScreenPictures.RestNoBay };
            void Walk(JsonNode node)
            {
                if (node.IsObject)
                    foreach (var field in node.AsObject())
                        if (field.Value.Kind == JsonKind.String && field.Key.EndsWith("blocked_text", StringComparison.Ordinal)) all.Add(field.Value.AsString());
                        else Walk(field.Value);
                else if (node.IsArray)
                    foreach (var one in node.AsArray()) Walk(one);
            }
            foreach (var frame in stage.Server.Frames.Values) Walk(frame);
            return all.Concat(all.Select(one => TacSimOwnTime.Said(one, 0))).Distinct().OrderByDescending(one => one.Length).ToList();
        }
    }
}
