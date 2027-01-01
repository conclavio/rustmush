using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// Orders that are not filed are lost when the player goes: the menu on Esc says so before any press, and the second press of each way out and of the
    /// update names them.
    /// </summary>
    [TestFixture]
    internal sealed class TacSimNotFiledTests
    {
        private const BindingFlags Hidden = BindingFlags.Instance | BindingFlags.NonPublic;

        [TearDown]
        public void TearDown() => TacSimSecondPress.DropWaiting();

        private static void With(string id, Action<ScreenStage> check)
        {
            var picture = ScreenPictures.All.First(one => one.Id == id);
            using var stage = new ScreenStage(picture);
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            check(stage);
        }

        private static void Frame(ScreenStage stage) => typeof(TacSimHudController).GetMethod("LateUpdate", Hidden).Invoke(stage.Hud, null);
        private static TacSimEscMenu Menu(ScreenStage stage) => stage.Hud.PanelBar.Menu;
        private static RectTransform Part(ScreenStage stage, string name) => stage.Hud.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == name);
        private static void Adds(ScreenStage stage, int count) => stage.Hud.PlanDraft.Add("Orders", Enumerable.Repeat("+ship/order buy metals 20", count).ToList());
        private static string LineOf(ScreenStage stage) => Part(stage, TacSimEscMenu.OrdersName) is { } line && line.gameObject.activeInHierarchy ? line.GetComponentsInChildren<Text>().First().text : null;
        /// <summary>So many orders for another ship of the player, which is put aside then.</summary>
        private static void AddsFor(ScreenStage stage, string hull, string name, int count)
        {
            // Without the tab nobody has read the plan yet.
            var (mine, mineName) = (stage.Hud.SailingPlan.HullId ?? "#200", stage.Hud.SailingPlan.HullName ?? "Salt Moth");
            stage.Hud.PlanDraft.OfShip(mine, mineName);
            stage.Hud.PlanDraft.OfShip(hull, name);
            Adds(stage, count);
            stage.Hud.PlanDraft.OfShip(mine, mineName);
        }

        // ---- The words ------------------------------------------------------------------------------------------------

        [TestCase(0, "", "", "")]
        [TestCase(1, "", "1 order is not filed", "1 order is not filed and will be lost.")]
        [TestCase(3, "", "3 orders are not filed", "3 orders are not filed and will be lost.")]
        [TestCase(1, "Starling:2", "3 orders are not filed, 2 of them for the Starling", "3 orders are not filed, 2 of them for the Starling, and will be lost.")]
        [TestCase(1, "Starling:1,Salt Moth:1", "3 orders are not filed, 2 of them for other ships", "3 orders are not filed, 2 of them for other ships, and will be lost.")]
        [TestCase(0, "Starling:1", "1 order is not filed, for the Starling", "1 order is not filed, for the Starling, and will be lost.")]
        [TestCase(0, ":2", "2 orders are not filed, for another ship", "2 orders are not filed, for another ship, and will be lost.")]
        public void TheLineSaysHowManyAndForWhichShip(int here, string others, string line, string fate)
        {
            var it = new TacSimNotFiled(here, others.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(ship => (ship.Split(':')[0], int.Parse(ship.Split(':')[1]))).ToList());
            Assert.AreEqual((line, fate), (it.Line, it.Fate));
        }

        [Test]
        public void TheStoreCountsTheOrdersOfEachShip_UntilTheServerHasFiledThem()
        {
            var sent = new List<string>();
            var draft = new TacSimPlanDraft(sent.Add, () => 0f, () => { });
            draft.OfShip("#1", "Starling");
            draft.Add("New", new[] { "+ship/order stop", "+ship/order depart stickney" });
            Assert.AreEqual(2, draft.NotFiled.Count, "a stop is an order too");
            draft.OfShip("#2", "Salt Moth");
            Assert.AreEqual((2, 0, "2 orders are not filed, for the Starling"), (draft.NotFiled.Count, draft.NotFiled.Here, draft.NotFiled.Line));
            draft.Add("New", new[] { "+ship/order stop" });
            Assert.AreEqual((3, 1), (draft.NotFiled.Count, draft.NotFiled.Here));
            draft.OfShip("#1", "Starling");
            Assert.AreEqual("3 orders are not filed, 1 of them for the Salt Moth", draft.NotFiled.Line);
            JsonNode Answer(string act, bool filed, string refused = null) => JsonNode.Parse($@"{{""schema"":{{""id"":""port.plan"",""version"":1}},""act"":""{act}"",""act_kind"":""plain"",""filed"":{(filed ? "true" : "false")},""refused_count"":{(refused == null ? 0 : 1)},""refused_text"":null,
                ""rev"":{(filed ? 5 : 4)},""hull_id"":""#1"",""most_minor"":null,""from"":{{}},""orders"":[{string.Join(",", draft.Orders.Select((order, at) => $@"{{""number"":""{at + 1}"",""typed_text"":""{order.Typed}"",""summary"":""x"",""refused_text"":{(refused == null ? "null" : $@"""{refused}""")},""what"":{{}},""forecast"":null}}"))}]}}");
            draft.Check();
            draft.Observe(Answer("check", false));
            draft.File();
            Assert.AreEqual((TacSimPlanDraft.Stage.Filing, 3), (draft.State, draft.NotFiled.Count), "nobody has said that they are filed");
            draft.Observe(Answer("file", false, "No."));
            Assert.AreEqual(3, draft.NotFiled.Count, "refused");
            draft.Remove(9);
            draft.SetLimit(0, string.Empty);
            draft.Move(0, 1);
            draft.Check();
            draft.Observe(Answer("check", false));
            draft.File();
            draft.Observe(Answer("file", true));
            Assert.AreEqual("1 order is not filed, for the Salt Moth", draft.NotFiled.Line);
            draft.Forget();
            Assert.AreEqual(0, draft.NotFiled.Count, "another character plays");
        }

        // ---- The menu -------------------------------------------------------------------------------------------------

        [Test]
        public void TheMenuHasALineOnlyWithSuchOrders_AndNoGapWithout() => With("esc-menu", stage =>
        {
            Assert.IsNull(LineOf(stage));
            float High() => Menu(stage).Window.offsetMax.y - Menu(stage).Window.offsetMin.y;
            float without = High();
            Adds(stage, 1);
            Frame(stage);
            Assert.AreEqual("1 order is not filed", LineOf(stage));
            Assert.Greater(High(), without);
            Assert.Greater(Part(stage, TacSimEscMenu.OrdersName).offsetMin.y, Part(stage, "Menu_ChangeCharacter").offsetMax.y, "it stands over the first way out");
            Assert.AreNotEqual(TacSimPalette.Amber, Part(stage, TacSimEscMenu.OrdersName).GetComponentsInChildren<Text>().First().color);
            Adds(stage, 2);
            Frame(stage);
            Assert.AreEqual("3 orders are not filed", LineOf(stage));
            // They are filed, or dropped.
            stage.Hud.PlanDraft.Close();
            Frame(stage);
            Assert.IsNull(LineOf(stage));
            Assert.AreEqual(without, High(), 0.01f);
        });

        [Test]
        public void ShowClosesTheMenu_AndOpensTheOrders() => With("esc-orders", stage =>
        {
            stage.PressNamed("Menu_ShowOrders");
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual((false, true, TradeTerminalTab.Sailing, TacSimSailingPage.Plan), (Menu(stage).IsOpen, stage.Hud.IsTradePanelOpen, stage.Hud.ActiveTradeTab, stage.Hud.Sailing.Page));
            Assert.IsNotNull(stage.Hud.RowOf("new0"));
        });

        [Test]
        public void OrdersOfAnotherShipAreNamed_AndHaveNoShow() => With("esc-menu", stage =>
        {
            AddsFor(stage, "#7", "Starling", 2);
            Frame(stage);
            Assert.AreEqual("2 orders are not filed, for the Starling", LineOf(stage));
            Assert.IsFalse(Part(stage, "Menu_ShowOrders").gameObject.activeInHierarchy, "the page has the ship that is commanded");
            Adds(stage, 1);
            Frame(stage);
            Assert.AreEqual("3 orders are not filed, 2 of them for the Starling", LineOf(stage));
            Assert.IsTrue(Part(stage, "Menu_ShowOrders").gameObject.activeInHierarchy);
        });

        [Test]
        public void TheFirstPressNamesThem_BehindWhatTheMenuSaidBefore()
        {
            string Deed(ScreenStage stage, string row)
            {
                if (!Menu(stage).IsOpen) stage.PressNamed("Nav_Menu");
                stage.PressNamed(row);
                return Menu(stage).Deed;
            }
            With("main-log", stage =>
            {
                Adds(stage, 3);
                Assert.AreEqual("Press again: closes the game. 3 orders are not filed and will be lost.", Deed(stage, "Menu_Quit"));
                Assert.AreEqual("Press again: shows the list of characters. 3 orders are not filed and will be lost.", Deed(stage, "Menu_ChangeCharacter"));
            });
            With("main-under-way", stage =>
            {
                Adds(stage, 1);
                Assert.AreEqual("Press again: closes the game. A ship under way flies on by herself. 1 order is not filed and will be lost.", Deed(stage, "Menu_Quit"));
            });
            With("cockpit-seat", stage =>
            {
                Assert.AreEqual("Press again: closes the game. Your unit goes to its mind; BOARD takes it back.", Deed(stage, "Menu_Quit"), "as before");
                Adds(stage, 1);
                Frame(stage);
                Assert.AreEqual("Press again: closes the game. Your unit goes to its mind; BOARD takes it back. 1 order is not filed and will be lost.", Deed(stage, "Menu_Quit"));
            });
        }

        [Test]
        public void WithFewerOrdersThePressStays_AndWithMoreItAsksAnew() => With("esc-orders", stage =>
        {
            int left = 0;
            stage.Hud.OnLeaveRequested += _ => left++;
            stage.PressNamed("Menu_Quit");
            stage.Hud.PlanDraft.Remove(0);
            Frame(stage);
            Assert.AreEqual("Press again: closes the game. 2 orders are not filed and will be lost.", Menu(stage).Deed);
            Adds(stage, 2);
            // The press can come before the next frame.
            stage.PressNamed("Menu_Quit");
            Assert.AreEqual((0, "Press again: closes the game. 4 orders are not filed and will be lost."), (left, Menu(stage).Deed));
            Adds(stage, 1);
            Frame(stage);
            Assert.AreEqual(string.Empty, Menu(stage).Deed);
            stage.PressNamed("Menu_Quit");
            stage.Hud.PlanDraft.Close();
            Frame(stage);
            Assert.AreEqual("Press again: closes the game.", Menu(stage).Deed);
            stage.PressNamed("Menu_Quit");
            Assert.AreEqual(1, left, "two presses, and no third");
        });

        /// <summary>At the letters of the font: no more than two lines, also with a long name.</summary>
        [Test]
        public void TheLineHasRoomInTwoLines()
        {
            var body = new FontFile("IBMPlexSans-Regular");
            string line = new TacSimNotFiled(4, new[] { ("Passenger Moth", 12) }).Line;
            float show = new FontFile("IBMPlexSans-SemiBold").Width("Show", 12) + 16f;
            Assert.LessOrEqual(body.Width(line, 13), 2f * (TacSimEscMenu.Width - 12f - 12f - show - 16f));
        }

        // ---- The update -----------------------------------------------------------------------------------------------

        private const string Deed = "Press again: downloads 84 MB, then closes and restarts the game.", Lost = "3 orders are not filed and will be lost.";

        [Test]
        public void TheFirstPressOfTheUpdateNamesThem_AndNoneWhereABrowserTakesIt() => With("main-log", stage =>
        {
            var chip = stage.Hud.UpdateChip;
            ScreenPictures.NewClient(stage);
            Adds(stage, 3);
            Frame(stage);
            stage.PressNamed("UpdateFace");
            Assert.AreEqual($"Restart now to update\n{Deed} {Lost}", chip.Words);
            // Fewer are the same press, and more are not.
            stage.Hud.PlanDraft.Remove(0);
            Frame(stage);
            Assert.AreEqual($"Restart now to update\n{Deed} 2 orders are not filed and will be lost.", chip.Words);
            Adds(stage, 1);
            Frame(stage);
            Assert.IsTrue(chip.IsArmed, "the press has named three");
            Adds(stage, 1);
            Frame(stage);
            Assert.IsFalse(chip.IsArmed);
            chip.CanSwap = () => false;
            stage.Hud.ShowClientUpdateAvailable(ScreenPictures.NewerClient("77cc33dd4"));
            // The desk holds another act for a moment after the last one fell back.
            Time.frameCount += (int)(TacSimKitDesk.HoldSeconds / TacSim.Time.PictureFrame) + 2;
            stage.PressNamed("UpdateFace");
            Assert.AreEqual("Open the download\nPress again: opens the download in your browser.", chip.Words, "the game stays open");
        });

        [Test]
        public void TryAgainNamesThemToo() => With("main-log", stage =>
        {
            ScreenPictures.NewClient(stage);
            Adds(stage, 3);
            stage.Hud.ShowUpdateEnd(ClientUpdateEnd.Failed, "The disk is full.");
            stage.PressNamed("UpdateAgain");
            Assert.AreEqual($"Update failed\nThe disk is full.\nRestart now to update\n{Deed} {Lost}", stage.Hud.UpdateChip.Words);
        });

        private sealed class Load
        {
            internal readonly List<string> Order = new List<string>();
            internal readonly TaskCompletionSource<(ClientUpdateEnd, string, Action)> Ends = new TaskCompletionSource<(ClientUpdateEnd, string, Action)>();
            internal void Done() => Ends.SetResult((ClientUpdateEnd.Restarts, "Restarting the game...", () => Order.Add("swap")));
        }

        /// <summary>A download that the test ends, and the two presses that begin it.</summary>
        private static Load Starts(ScreenStage stage)
        {
            var load = new Load();
            stage.Hud.UpdateChip.CanSwap = () => true;
            stage.Game.CheckForUpdate = _ => Task.FromResult(ScreenPictures.NewerClient());
            stage.Game.LoadUpdate = (_, __, ___) => load.Ends.Task;
            stage.Game.CloseGame = () => load.Order.Add("close");
            typeof(TacSimGameCoordinator).GetMethod("TriggerClientUpdateCheck", Hidden).Invoke(stage.Game, new object[] { "https://example.test" });
            Frame(stage);
            stage.PressNamed("UpdateFace");
            stage.PressNamed("UpdateNow");
            return load;
        }

        private static int Quits(ScreenStage stage)
        {
            stage.Server.Pass(1);
            return stage.Server.Commands.Count(line => line == "QUIT");
        }

        [TestCase(0, 0)]
        [TestCase(3, 0)]
        [TestCase(3, 3)]
        public void WithNoMoreOrdersThanThePressHasNamedTheGameRestarts(int before, int filed) => With("main-log", stage =>
        {
            if (before > 0) Adds(stage, before);
            var load = Starts(stage);
            if (filed > 0) stage.Hud.PlanDraft.Close();
            load.Done();
            Assert.AreEqual(1, Quits(stage));
            stage.Tell("disconnect", JsonNode.Parse(@"{""reason"":[{""text"":""Goodbye.""}]}"));
            stage.Pass(10);
            CollectionAssert.AreEqual(new[] { "swap", "close" }, load.Order);
        });

        [Test]
        public void OrdersThatWereAddedDuringTheDownloadHoldTheRestart_UntilThePlayerPressesIt() => With("main-log", stage =>
        {
            var chip = stage.Hud.UpdateChip;
            Adds(stage, 1);
            var load = Starts(stage);
            Adds(stage, 2);
            load.Done();
            Frame(stage);
            Assert.AreEqual(0, Quits(stage));
            Assert.AreEqual($"{TacSimUpdateChip.Ready}\n{TacSimUpdateChip.HeldBack}", chip.Words);
            StringAssert.Contains(TacSimUpdateChip.HeldBack, stage.Words, "the log has it too");
            // Another server has no newer client, and this one waits all the same.
            stage.Game.CheckForUpdate = _ => Task.FromResult(new ClientUpdateCheckResult { CheckedOk = true });
            typeof(TacSimGameCoordinator).GetMethod("TriggerClientUpdateCheck", Hidden).Invoke(stage.Game, new object[] { "https://other.test" });
            Time.frameCount += (int)(9f / TacSim.Time.PictureFrame);
            Frame(stage);
            Assert.AreEqual(TacSimUpdateChip.Ready, chip.Words, "the sentence goes after a while");
            stage.PressNamed("UpdateFace");
            Assert.AreEqual($"Restart now to update\nPress again: closes and restarts the game. {Lost}", chip.Words);
            stage.Hud.PlanDraft.Close();
            Frame(stage);
            Assert.AreEqual((0, "Restart now to update\nPress again: closes and restarts the game."), (Quits(stage), chip.Words));
            stage.PressNamed("UpdateNow");
            Assert.AreEqual(1, Quits(stage));
            stage.Tell("disconnect", JsonNode.Parse(@"{""reason"":[{""text"":""Goodbye.""}]}"));
            stage.Pass(10);
            CollectionAssert.AreEqual(new[] { "swap", "close" }, load.Order);
        });

        /// <summary>The warning makes the player file the orders that it names. Those that come after them were named by no press.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void OrdersInThePlaceOfThoseThatWereNamedHoldTheRestartToo(bool another) => With("main-log", stage =>
        {
            Adds(stage, 3);
            var load = Starts(stage);
            if (another) stage.Hud.ResetSessionState();
            else stage.Hud.PlanDraft.Close();
            stage.Pass(10);
            Adds(stage, 1);
            stage.Pass(10);
            load.Done();
            Frame(stage);
            Assert.AreEqual(0, Quits(stage));
            StringAssert.StartsWith(TacSimUpdateChip.Ready, stage.Hud.UpdateChip.Words);
        });

        /// <summary>A check that began during the download, and whose answer comes after its end.</summary>
        [TestCase(false)]
        [TestCase(true)]
        public void AnAnswerThatComesLateLeavesTheUpdateThatIsReady(bool isNewer) => With("main-log", stage =>
        {
            var load = Starts(stage);
            var late = new TaskCompletionSource<ClientUpdateCheckResult>();
            stage.Game.CheckForUpdate = _ => late.Task;
            typeof(TacSimGameCoordinator).GetMethod("TriggerClientUpdateCheck", Hidden).Invoke(stage.Game, new object[] { "https://other.test" });
            Adds(stage, 1);
            load.Done();
            Frame(stage);
            late.SetResult(isNewer ? ScreenPictures.NewerClient() : new ClientUpdateCheckResult { CheckedOk = true });
            Time.frameCount += (int)(9f / TacSim.Time.PictureFrame);
            Frame(stage);
            Assert.AreEqual((true, TacSimUpdateChip.Ready), (stage.Hud.UpdateChip.IsOn, stage.Hud.UpdateChip.Words));
        });

        [Test]
        public void WhoLeavesWithAnUpdateThatWaitsIsNotRestarted() => With("main-log", stage =>
        {
            var load = Starts(stage);
            Adds(stage, 1);
            load.Done();
            stage.PressNamed("Nav_Menu");
            stage.PressNamed("Menu_ChangeCharacter");
            stage.PressNamed("Menu_ChangeCharacter");
            stage.Server.Pass(1);
            stage.Tell("disconnect", JsonNode.Parse(@"{""reason"":[{""text"":""Goodbye.""}]}"));
            stage.Pass(10);
            CollectionAssert.IsEmpty(load.Order);
            // On the sign-in the banner has the button for it, and there nothing is lost.
            stage.Hud.GetComponentsInChildren<Button>(true).Single(one => one.name == "LoginUpdateNowButton").onClick.Invoke();
            stage.Pass(10);
            CollectionAssert.AreEqual(new[] { "swap", "close" }, load.Order);
        });
    }
}
