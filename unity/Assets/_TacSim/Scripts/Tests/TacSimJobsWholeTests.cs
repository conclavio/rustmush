using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;
using static TacSim.Tests.JobsStage;

namespace TacSim.Tests
{
    /// <summary>The whole tab Jobs &amp; crew over its own pictures: every act goes out as the line that it should, its words, its amber, and the ways in from the cargo window.</summary>
    [TestFixture]
    internal sealed class TacSimJobsWholeTests
    {
        private static ScreenPicture[] Pictures => ScreenPictures.All.Where(picture => picture.At == "trade Jobs").ToArray();

        private static void Of(string id, Action<ScreenStage> check)
        {
            var picture = ScreenPictures.All.Single(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var go in picture.Go)
            {
                go(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            check(stage);
        }

        // ---- The acts ---------------------------------------------------------------------------------------------------

        private const bool Once = false, Twice = true;

        /// <summary>
        /// Every act of the tab, in a picture where it is on. One that spends or ends something sends nothing at the first press. `Ask for a fare` is off in all of
        /// them, as it was recorded, and `TacSimJobsBoardTests` presses it.
        /// </summary>
        [TestCase("trade-jobs", "job:haul:19:take", Twice, "+haul/accept 19 go")]
        [TestCase("trade-jobs", "job:retrieval:#585:take", Twice, "+salvage/accept #585 go")]
        [TestCase("jobs-escort", "job:escort:17:take", Twice, "+escort/accept 17 with=#468 go")]
        [TestCase("jobs-quest", "job:survey:kerwan-f:take", Twice, "+survey/accept kerwan-f go")]
        [TestCase("trade-jobs-work", "job:haul:27:deliver", Once, "+haul/deliver 27 go")]
        [TestCase("jobs-withdraw", "job:haul:31:withdraw", Twice, "+haul/withdraw 31 go")]
        [TestCase("trade-jobs-work", "job:survey:ahuna-a:withdraw", Twice, "+survey/cancel ahuna-a go")]
        [TestCase("crew-hire", "crew:#804:hire", Twice, @"\+sortie/hire #804=\w+")]
        [TestCase("trade-jobs-crew", "crew:#802:board", Once, "+sortie/board #802")]
        [TestCase("crew-owed", "crew:#808:unseat", Once, "+sortie/unseat #808")]
        [TestCase("crew-owed", "crew:#802:discharge", Twice, "+sortie/discharge #802")]
        [TestCase("passengers-finished", "fare:#806:board", Once, "+passage/board #806")]
        [TestCase("passengers-finished", "fare:#806:cancel", Twice, "+passage/cancel #806")]
        [TestCase("salvage-evidence", "hull:#898:file", Twice, "+salvage/claim #898 go")]
        [TestCase("salvage-contest", "hull:#896:contest", Twice, "+salvage/contest #896=procedure go")]
        [TestCase("trade-jobs-salvage", "hull:#896:box", Once, "+salvage/inspect #896")]
        [TestCase("trade-jobs-salvage", "hull:#567:buy", Twice, "+salvage/buy #567 go")]
        [TestCase("salvage-authorize", "salvage:authorize", Twice, "+salvage/authorize #564=#3 go")]
        [TestCase("salvage-retrieval", "salvage:quote", Once, "+salvage/retrieve #585=ceres")]
        [TestCase("salvage-retrieval", "salvage:retrieve", Twice, "+salvage/retrieve #585=ceres fee=20000 go")]
        [TestCase("salvage-evidence", "salvage:report", Twice, "+salvage/report #897=Mara Lindqvist go")]
        [TestCase("post-haul", "post:haul", Twice, "+haul/post 10 metals to=stickney fee=250 value=1000 go")]
        [TestCase("post-haul-org", "post:haul", Twice, "+haul/post 10 metals to=stickney fee=250 value=1000 as=org:30 into=org:31 go")]
        [TestCase("post-haul-typed", "post:haul", Twice, "+haul/post 10 metals to=stickney fee=250 as=org:occator into=org:isidis_tank_farm go")]
        [TestCase("post-haul-no-locker", "post:locker", Once, "+locker/open")]
        [TestCase("post-haul-short", "post:move", Once, @"@inv/move \d+/metals:6=\d+")]
        [TestCase("post-escort", "post:escort", Twice, "+escort/post #449 to=ceres fee=12000 go")]
        [TestCase("post-escort-field", "post:escort", Twice, "+escort/post #564 field=ahuna fee=300 go")]
        public void EachAct_IsInAPicture_AndSendsItsLine(string picture, string id, bool twice, string line) => Of(picture, stage =>
        {
            stage.Server.Commands.Clear();
            // Some of the pictures end with the first press.
            if (twice && ActButton(stage, id).State != TacSimKitState.Armed)
            {
                MoneyStage.Press(stage, id);
                CollectionAssert.IsEmpty(MoneyStage.Sent(stage), "the first press sends nothing");
                StringAssert.Contains("Press again to send:", Page(stage));
            }
            MoneyStage.Press(stage, id);
            string sent = MoneyStage.Sent(stage).Single();
            if (line.Contains("\\")) StringAssert.IsMatch($"^{line}$", sent);
            else Assert.AreEqual(line, sent);
        });

        // ---- Words and colors -------------------------------------------------------------------------------------------

        /// <summary>The sentences that the server sent, which stand whole and can say anything.</summary>
        private static IEnumerable<string> WordsOfTheServer(ScreenStage stage) =>
            stage.Server.Frames.Values.SelectMany(frame => Regex.Matches(frame.ToJson(), @"""\w+_text"":""((?:[^""\\]|\\.)*)""").Cast<Match>()).Select(match => Regex.Unescape(match.Groups[1].Value)).Where(words => words.Length > 0).OrderByDescending(words => words.Length);

        /// <summary>The quest's color itself, and each fill and border that is made of it on the panel.</summary>
        private static bool IsAmber(Color color) => Enumerable.Range(1, 20).Select(step => TacSimPalette.OnPanel(TacSimPalette.Amber, step / 20f)).Append(TacSimPalette.QuestFill).Any(amber => Near(color, amber));
        private static bool Near(Color one, Color other) => Mathf.Abs(one.r - other.r) < 0.02f && Mathf.Abs(one.g - other.g) < 0.02f && Mathf.Abs(one.b - other.b) < 0.02f;
        private static readonly string AmberInText = "#" + string.Concat(new[] { TacSimPalette.Amber.r, TacSimPalette.Amber.g, TacSimPalette.Amber.b }.Select(part => Mathf.RoundToInt(part * 255f).ToString("X2")));

        /// <summary>The check above finds the amber that is there: that of the band.</summary>
        [Test]
        public void TheBandOfTheQuest_IsAmber() => Of("trade-jobs", stage => Assert.IsTrue(stage.Hud.Jobs.Host.BandInto.GetComponentsInChildren<Graphic>().Any(one => IsAmber(one.color))));

        [Test]
        public void NoPicture_SaysAWordThatWent_AndNoneHasAmberOutsideTheBand()
        {
            Assert.GreaterOrEqual(Pictures.Length, 29);
            foreach (var picture in Pictures) Of(picture.Id, stage =>
            {
                string own = WordsOfTheServer(stage).Aggregate(Page(stage), (page, words) => page.Replace(words, string.Empty));
                foreach (string word in new[] { "she", "her", "hers", "he", "his", "him", "IC", "obligation", "weapon", "best", "recommended" }) Assert.IsFalse(Regex.IsMatch(own, $@"\b{word}\b", word == "IC" ? RegexOptions.None : RegexOptions.IgnoreCase), $"{picture.Id}: {word}\n{own}");
                Assert.IsFalse(Regex.IsMatch(own, @"\[[A-Z]"), $"{picture.Id} has a mark in brackets");
                var band = stage.Hud.Jobs.Host.BandInto;
                foreach (var graphic in stage.Hud.Jobs.Body.GetComponentsInChildren<Graphic>().Where(one => one.enabled && one.color.a > 0f && !one.transform.IsChildOf(band)))
                    Assert.IsFalse(IsAmber(graphic.color) || graphic is Text { supportRichText: true } text && text.text.IndexOf(AmberInText, StringComparison.OrdinalIgnoreCase) >= 0, $"{picture.Id}: {graphic.name} is amber");
                foreach (var button in stage.Hud.Jobs.Body.GetComponentsInChildren<TacSimKitTouch>().Select(one => one.On).Where(one => one != null && !one.Root.IsChildOf(band)))
                {
                    Assert.IsFalse(button.Kind == TacSimKitKind.Quest || button.Kind == TacSimKitKind.Way, $"{picture.Id}: {button.Label}");
                    Assert.AreNotEqual(button.Label, button.Label.ToUpperInvariant(), $"{picture.Id}: a button in capitals");
                }
            });
        }

        // ---- The cargo window -------------------------------------------------------------------------------------------

        /// <summary>Goods that are held for a job lead to the jobs in hand, and an empty hold to the board.</summary>
        [TestCase("cargo-own", "CargoHold_metals", "3 t of it are held for the job", TacSimJobsSection.InHand)]
        [TestCase("cargo-empty", "CargoEmpty", "Job board", TacSimJobsSection.Board)]
        public void TheCargoWindow_LeadsToTheSection(string picture, string row, string link, TacSimJobsSection section) => Of(picture, stage =>
        {
            // The tab opens on the section that was open last, and that is another one.
            stage.Hud.OpenJobs(TacSimJobsSection.Crew);
            stage.Hud.CloseTradeTerminal();
            stage.Pass(ScreenStage.SettleMs);
            SaleRig.AMoment();
            stage.Hud.Cargo.List.Table.LinkOf(row, link).onClick.Invoke();
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual((true, TradeTerminalTab.Jobs, section.ToString()), (stage.Hud.Terminal.IsSeen, stage.Hud.ActiveTradeTab, stage.Hud.Jobs.OpenSection));
        });
    }
}
