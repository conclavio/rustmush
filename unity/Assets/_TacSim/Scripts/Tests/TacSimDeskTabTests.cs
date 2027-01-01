using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>A tab of the trade window that is a desk with a sidebar, whatever it is about: one desk for its acts, what the server has against them, and what it asks and forgets. Its sections are stand-ins.</summary>
    [TestFixture]
    internal sealed class TacSimDeskTabTests
    {
        private static readonly string[] Sections = { "First", "Second" };

        /// <summary>The client beside the recorded server, with a tab of two sections in the place of the one of the jobs. Nobody has wired this tab to the window.</summary>
        private static void With(Action<ScreenStage, TacSimDeskTab, DeskStandIn[]> check)
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "desk-tab" });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            var tab = new TacSimDeskTab(stage.Hud, TradeTerminalTab.Jobs, "SampleTabBody", TacSimFonts.Base, Sections);
            tab.Sides = () => new[] { new TacSimKitSideGroup(null, Sections.Select(one => new TacSimKitSideRow(one, one, one == "Second" ? 2 : (int?)null)).ToArray()) };
            var pages = Sections.Select(_ => new DeskStandIn(tab.Host)).ToArray();
            stage.Hud.OpenTerminal(TradeTerminalTab.Jobs);
            stage.Pass(ScreenStage.SettleMs);
            tab.Body.gameObject.SetActive(true);
            // The rows of the sidebar have just come.
            ScreenStage.AMoment();
            check(stage, tab, pages);
        }

        private static void Fill(TacSimDeskTab tab, DeskStandIn[] pages)
        {
            for (int i = 0; i < Sections.Length; i++) tab.Put(Sections[i], pages[i]);
        }

        private static TacSimAct Ends(string id = "one:end") => new TacSimAct { Id = id, Label = "End", Command = $"@end {id}", Names = "ends it" };

        [Test]
        public void ItStands_OnceEachSectionHasItsPage() => With((_, tab, pages) =>
        {
            Assert.IsFalse(tab.Stands);
            tab.Put(Sections[0], pages[0]);
            Assert.IsFalse(tab.Stands);
            tab.Put(Sections[1], pages[1]);
            Assert.IsTrue(tab.Stands);
        });

        /// <summary>A short sidebar has no labels, and its rows begin at the top.</summary>
        [Test]
        public void TheSidebar_CanStandWithoutALabel() => With((_, tab, pages) =>
        {
            Fill(tab, pages);
            tab.Draw();
            Assert.AreEqual("[First]\nSecond 2", tab.Host.Side.Shown);
            Assert.AreEqual(2f * TacSimKitSidebar.RowHeight, tab.Host.Side.Root.sizeDelta.y);
            Assert.AreEqual(0f, ((RectTransform)tab.Host.Side.ButtonOf("First").transform).offsetMax.y);
        });

        /// <summary>`tools/tacsim-shot` reads the open section out of the memory of the client, so it has to be an auto property.</summary>
        [Test]
        public void TheOpenSection_StaysOpen_AndIsAnAutoProperty() => With((_, tab, pages) =>
        {
            Fill(tab, pages);
            Assert.AreEqual("First", tab.OpenSection);
            tab.Turn("Second");
            tab.Turn(null);
            var field = typeof(TacSimDeskTab).GetField("<OpenSection>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field.GetCustomAttribute<CompilerGeneratedAttribute>());
            Assert.AreEqual("Second", field.GetValue(tab));
        });

        [Test]
        public void AFirstPress_DoesNotLiveOnInAnotherSection_NorWithoutTheTab() => With((_, tab, pages) =>
        {
            Fill(tab, pages);
            void Arm()
            {
                ScreenStage.AMoment();
                tab.Acts.Press(Ends());
                Assert.IsTrue(tab.Acts.IsArmed(Ends()));
            }
            Arm();
            tab.Turn("Second");
            Assert.IsFalse(tab.Acts.IsArmed(Ends()));
            Arm();
            tab.Body.gameObject.SetActive(false);
            Assert.IsFalse(tab.Acts.IsArmed(Ends()));
        });

        [Test]
        public void WhatTheServerSays_StandsUnderTheActThatWentOut() => With((stage, tab, pages) =>
        {
            Fill(tab, pages);
            stage.Server.Silent = true;
            var pay = new TacSimAct { Id = "pay", Label = "Pay", Command = "+market/show 1\n+market/show 2", GoesOnce = true };
            tab.Acts.Press(pay);
            Assert.AreEqual("pay", tab.LastAct);
            stage.Pass(300);
            CollectionAssert.IsSubsetOf(new[] { "+market/show 1", "+market/show 2" }, stage.Server.Commands);
            tab.Hear(TacSimLogLine.OfServer("error", "Short.", "Short."));
            Assert.AreEqual("Short.", tab.Refusals.Of("pay"));
        });

        /// <summary>A payment that waits for signatures is told by a line that names no act. It stands at the last one, and goes with the next press and with another character.</summary>
        [Test]
        public void AWordThatComesLate_StandsAtTheLastAct_UntilTheNextPress() => With((stage, tab, pages) =>
        {
            Fill(tab, pages);
            stage.Server.Silent = true;
            const string line = "Approval required: request #4. Nothing has moved.";
            tab.Refusals.Later(said => TacSimMoneyWords.AsksForSignatures(said) ? tab.LastAct : null);
            TacSimAct Act(string id) => new TacSimAct { Id = id, Label = "Go", Command = "@go " + id };
            void Says() => tab.Hear(TacSimLogLine.OfServer("economy", line, line));
            tab.Acts.Press(Act("pay"));
            Says();
            Assert.AreEqual((line, (string)null), (tab.Refusals.LateOf("pay"), tab.Refusals.LateOf("aside")));
            ScreenStage.AMoment();
            tab.Acts.Press(Act("aside"));
            Assert.IsNull(tab.Refusals.LateOf("pay"));
            Says();
            Assert.AreEqual(line, tab.Refusals.LateOf("aside"));
            tab.Reset();
            Assert.AreEqual(((string)null, (string)null), (tab.Refusals.LateOf("aside"), tab.LastAct));
        });

        [Test]
        public void ItTellsItsOwner_WhenToReadAskAndForget() => With((stage, tab, pages) =>
        {
            Fill(tab, pages);
            var told = new List<string>();
            tab.OnRead += () => told.Add("read");
            tab.OnFollow += () => told.Add(tab.IsOpen ? "follow" : "closed");
            tab.OnAsk += () => told.Add("ask");
            tab.OnRoom += () => told.Add("room");
            tab.OnReset += () => told.Add("reset");
            string Told()
            {
                string all = string.Join(" ", told);
                told.Clear();
                return all;
            }
            tab.FollowFeeds(true, stage.Server.Client.PortFeeds);
            Assert.AreEqual(("follow", true, true), (Told(), pages[0].IsShown, ReferenceEquals(tab.Feeds, stage.Server.Client.PortFeeds)));
            tab.FollowFeeds(false, stage.Server.Client.PortFeeds);
            Assert.AreEqual(("closed", false), (Told(), pages[0].IsShown));
            tab.Read();
            tab.AskAgain();
            Assert.AreEqual(("read ask", 1, 0), (Told(), pages[0].Asks, pages[1].Asks));
            tab.ApplyRoom("#5");
            tab.ApplyRoom("#5");
            Assert.AreEqual("room", Told());
            tab.Turn("Second");
            tab.Reset();
            Assert.AreEqual(("reset", "First"), (Told(), tab.OpenSection));
            Assert.IsTrue(pages.All(page => page.Resets == 1));
        });

        /// <summary>The prices send several lines one after the other.</summary>
        [Test]
        public void TheWayOut_IsForTheOwnerToSay() => With((stage, tab, pages) =>
        {
            Fill(tab, pages);
            string went = null;
            tab.Out = lines => went = lines;
            tab.Acts.Press(new TacSimAct { Id = "all", Label = "All", Command = "+a\n+b" });
            Assert.AreEqual("+a\n+b", went);
            stage.Pass(300);
            CollectionAssert.DoesNotContain(stage.Server.Commands, "+a");
        });

        /// <summary>The band says what the quest wants, as over the sailing plan, and it is gone with the quest.</summary>
        [Test]
        public void TheBandOfTheQuest_StandsOverEachSection() => With((stage, tab, pages) =>
        {
            Fill(tab, pages);
            var band = new TacSimQuestBand(stage.Hud, tab, TacSimFonts.Base, "SampleCall");
            tab.Host.PutBand(band);
            string plan = TacSimTradeCall.OnSailing(stage.Hud, TacSimSailingPage.Plan).Title;
            foreach (string section in Sections)
            {
                tab.Turn(section);
                tab.Draw();
                StringAssert.Contains(plan, band.Words, section);
                Assert.IsTrue(tab.Host.BandInto.gameObject.activeSelf);
            }
            float beside = tab.Host.Size.y;
            stage.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(@"{""schema"":1,""active"":[],""available"":[],""completed"":[]}")));
            tab.Draw();
            Assert.AreEqual(string.Empty, band.Words);
            Assert.Greater(tab.Host.Size.y, beside + 40f);
        });
    }
}
