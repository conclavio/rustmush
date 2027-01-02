using System;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using static TacSim.Tests.MoneyStage;

namespace TacSim.Tests
{
    /// <summary>The whole tab Money: what each section asks the server for, what a change of the money asks again, its words over all of its pictures, and the times that run.</summary>
    [TestFixture]
    internal sealed class TacSimMoneyWholeTests
    {
        private const string Main = @"port.finance {""sections"":[""accounts"",""approvals"",""holds"",""obligations"",""contracts""]}";

        /// <summary>The exact questions of each section, of opening the tab on it and of turning to it. Each goes out once.</summary>
        [TestCase(TacSimMoneySection.Overview, null)]
        [TestCase(TacSimMoneySection.Accounts, null)]
        [TestCase(TacSimMoneySection.Signatures, null)]
        [TestCase(TacSimMoneySection.Contracts, null)]
        [TestCase(TacSimMoneySection.Debts, null)]
        [TestCase(TacSimMoneySection.Things, "assets vaults|unit_grants hulls")]
        [TestCase(TacSimMoneySection.Vaults, "lots vaults|hulls")]
        public void EachSection_AsksForItsOwnFeeds(TacSimMoneySection section, string more)
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "money-asks" });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            string[] Asked(Action way)
            {
                stage.Server.Asked.Clear();
                way();
                stage.Pass(ScreenStage.SettleMs);
                // The quest and the head of the window read other feeds.
                return stage.Server.Asked.Where(ask => ask.StartsWith("port.finance") || ask.StartsWith("port.fleet") && ask.Contains("unit_grants") || ask.StartsWith("party")).ToArray();
            }
            string Set(string ask) => string.Join(" ", Regex.Matches(ask, @"""(\w+)""").Cast<Match>().Select(match => match.Groups[1].Value).Where(word => word != "sections").OrderBy(word => word));
            var open = Asked(() => stage.Hud.OpenMoney(section));
            string finance = Set(Main) + (more == null ? string.Empty : " " + more.Split('|')[0]);
            Assert.AreEqual(string.Join(" ", finance.Split(' ').OrderBy(word => word)), Set(open.Single(ask => ask.StartsWith("port.finance"))));
            Assert.AreEqual(section == TacSimMoneySection.Things ? 2 : 1, open.Length, string.Join("\n", open));
            stage.Hud.OpenMoney(section == TacSimMoneySection.Overview ? TacSimMoneySection.Debts : TacSimMoneySection.Overview);
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.CloseTradeTerminal();
            stage.Pass(ScreenStage.SettleMs);
            stage.Hud.OpenMoney(section == TacSimMoneySection.Overview ? TacSimMoneySection.Debts : TacSimMoneySection.Overview);
            stage.Pass(ScreenStage.SettleMs);
            stage.Server.Change((more == null ? new string[0] : more.Split('|')[0].Split(' ')).Select(one => "port.finance/" + one).ToArray());
            stage.Pass(ScreenStage.SettleMs);
            var turned = Asked(() => stage.PressNamed($"Side_{section}"));
            CollectionAssert.AreEqual(more == null ? new string[0] : new[] { more.Split('|')[0] }, turned.Where(ask => ask.StartsWith("port.finance")).Select(Set));
        }

        /// <summary>No hint says that a debt can be paid or a contract accepted now that there is money.</summary>
        [Test]
        public void MoreMoney_AsksOnceForTheDebtsAndTheContracts() => With(TacSimMoneySection.Overview, stage =>
        {
            void AskedAre(params string[] asks)
            {
                for (int i = 0; i < 4; i++) stage.Pass(ScreenStage.SettleMs);
                CollectionAssert.AreEqual(asks, stage.Server.Asked.Where(ask => ask.StartsWith(Finance)));
                stage.Server.Asked.Clear();
            }
            AskedAre();
            stage.Server.Change("port.finance/accounts");
            AskedAre(@"port.finance {""sections"":[""accounts""]}", @"port.finance {""sections"":[""obligations"",""contracts""]}");
            stage.Server.Change("port.finance/accounts");
            AskedAre(@"port.finance {""sections"":[""accounts""]}", @"port.finance {""sections"":[""obligations"",""contracts""]}");
            stage.Server.Change("port.finance/holds");
            AskedAre(@"port.finance {""sections"":[""holds""]}");
            stage.PressNamed(TacSimTerminal.RefreshName);
            AskedAre(Main);
        });

        [Test]
        public void ATimeThatPassed_IsAskedAboutOnce_AndCountsDownUntilThen() => With(TacSimMoneySection.Signatures, stage =>
        {
            StringAssert.Contains("lapses in 1 min", Page(stage));
            After(stage, 45f);
            StringAssert.Contains("lapses in under 1 min", Page(stage));
            After(stage, 60f);
            StringAssert.Contains("it has lapsed", Page(stage));
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.IsEmpty(stage.Server.Asked);
            After(stage, 61f);
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.AreEqual(new[] { Main }, stage.Server.Asked);
        }, stage =>
        {
            foreach (string list in new[] { "holds", "obligations", "contracts" }) Only(stage, list);
            Row(stage, "approvals")["expires_utc"] = JsonNode.FromLong(stage.Server.Frames[Finance].Long("now_utc") + 100);
        });

        /// <summary>The time of an answer goes on while the player looks at another section or closes the window.</summary>
        [Test]
        public void TheTimeLeft_DoesNotStartAgain() => With(TacSimMoneySection.Signatures, stage =>
        {
            StringAssert.Contains("lapses in 23 h 5", Page(stage));
            stage.Hud.CloseTradeTerminal();
            After(stage, 7_200f);
            stage.Server.Silent = true;
            stage.Hud.OpenMoney(TacSimMoneySection.Signatures);
            stage.Pass(50);
            StringAssert.Contains("lapses in 21 h 5", Page(stage));
        });

        /// <summary>A debt that a hint brought alone sets its own time, and the one of the other lists stays.</summary>
        [Test]
        public void EachListHasItsOwnTime() => With(TacSimMoneySection.Signatures, stage =>
        {
            const string debts = @"port.finance {""sections"":[""obligations""]}";
            long now = stage.Server.Frames[Finance].Long("now_utc");
            var rent = BookFeed.Debt(70, 500, "Ceres Freeport", canPay: false);
            rent["due"] = JsonNode.Parse($@"{{""clock"":""utc"",""at"":{now + 60}}}");
            stage.Server.Frames[Finance]["obligations"] = BookFeed.List(rent);
            stage.Server.Change("port.finance/obligations");
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.AreEqual(new[] { debts }, stage.Server.Asked);
            stage.Server.Asked.Clear();
            After(stage, 110f);
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.IsEmpty(stage.Server.Asked);
            After(stage, 15f);
            stage.Pass(ScreenStage.SettleMs);
            Assert.IsTrue(stage.Server.Asked.Count == 1 && stage.Server.Asked[0].Contains("obligations"), string.Join("\n", stage.Server.Asked));
            stage.Server.Asked.Clear();
            Only(stage, "obligations");
            After(stage, 400f);
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.Contains("approvals", string.Join("\n", stage.Server.Asked));
        }, stage =>
        {
            foreach (string list in new[] { "holds", "obligations", "contracts" }) Only(stage, list);
            Row(stage, "approvals")["expires_utc"] = JsonNode.FromLong(stage.Server.Frames[Finance].Long("now_utc") + 400);
        });

        /// <summary>A charge that repeats is taken without a hint, on the clock of the game.</summary>
        [Test]
        public void TheNextTimeOfAList_IsThatOfItsFirstCharge()
        {
            var frame = JsonNode.Parse(@"{""now_ic"":1000,""now_utc"":50}");
            var charge = JsonNode.Parse(@"{""rows"":[{""due"":{""clock"":""ic"",""at"":3400}},{""due"":{""clock"":""manual"",""at"":3}},{""due"":null}]}");
            Assert.AreEqual(161.0, TacSimMarketBooks.NextTimeIn(charge, frame));
            Assert.IsNull(TacSimMarketBooks.NextTimeIn(null, frame));
        }

        // ---- Words ------------------------------------------------------------------------------------------------------

        private static ScreenPicture[] Pictures => ScreenPictures.All.Where(picture => picture.At == "trade Money").ToArray();

        [Test]
        public void NoPicture_SaysTheWordsThatWent_AndNoneIsAmber()
        {
            Assert.GreaterOrEqual(Pictures.Length, 16);
            foreach (var picture in Pictures)
            {
                using var stage = new ScreenStage(picture);
                stage.Hud.BindWsClient(stage.Server.Client);
                stage.Pass(ScreenStage.SettleMs);
                foreach (var go in picture.Go)
                {
                    go(stage);
                    stage.Pass(ScreenStage.SettleMs);
                }
                string page = Page(stage);
                StringAssert.DoesNotContain(" escrow", Regex.Replace(page, "Order [0-9]+ escrow, #[0-9]+", string.Empty), picture.Id);
                foreach (string word in new[] { "she", "her", "hers", "he", "his", "him", "obligation", "grant", "weapon" }) Assert.IsFalse(Regex.IsMatch(page, $@"\b{word}\b", RegexOptions.IgnoreCase), $"{picture.Id}: {word}\n{page}");
                Assert.IsFalse(Regex.IsMatch(page, @"\[[A-Z]"), $"{picture.Id} has a mark in brackets");
                StringAssert.DoesNotContain("You owe no debt", page, picture.Id);
                StringAssert.DoesNotContain("unauthorized", page, picture.Id);
                var band = stage.Hud.Money.Host.BandInto;
                foreach (var button in stage.Hud.Money.Body.GetComponentsInChildren<TacSimKitTouch>().Select(one => one.On).Where(one => one != null && !one.Root.IsChildOf(band)))
                {
                    Assert.IsFalse(button.Kind == TacSimKitKind.Quest || button.Kind == TacSimKitKind.Way, $"{picture.Id}: {button.Label}");
                    Assert.AreNotEqual(button.Label, button.Label.ToUpperInvariant(), $"{picture.Id}: a button in capitals");
                }
            }
        }
    }
}
