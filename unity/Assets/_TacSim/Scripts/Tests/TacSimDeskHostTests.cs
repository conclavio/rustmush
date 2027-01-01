using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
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
    /// The frame of a desk with a sidebar, and the tab of the works in it: its places, its ways in, and that it stands as a whole or not at all. The
    /// sections that have no page yet are stand-ins.
    /// </summary>
    [TestFixture]
    internal sealed class TacSimDeskHostTests
    {
        private static readonly Vector2 Board = new Vector2(1600f, 900f);

        /// <summary>The client beside the recorded server, in the Exchange Hall, with the window closed.</summary>
        private static void With(Action<ScreenStage, Dictionary<TacSimWorksSection, DeskStandIn>> check, Action<ScreenStage> before = null, bool stands = true)
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "desk-host", Before = before });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            var pages = stands ? DeskStandIn.Fill(stage.Hud) : new Dictionary<TacSimWorksSection, DeskStandIn>();
            // The frame is what is held here, so the sections that have their page already are stand-ins too.
            foreach (TacSimWorksSection section in stands ? Enum.GetValues(typeof(TacSimWorksSection)) : Array.Empty<TacSimWorksSection>())
            {
                if (pages.ContainsKey(section)) continue;
                pages.Add(section, new DeskStandIn(stage.Hud.Works.Host) { Title = TacSimWorksTab.NameOf(section) });
                stage.Hud.Works.Put(section, pages[section]);
            }
            SizeTo(stage, Board);
            check(stage, pages);
        }

        private static void SizeTo(ScreenStage stage, Vector2 screen)
        {
            ((RectTransform)stage.Hud.Terminal.Root.transform.parent).sizeDelta = screen;
            stage.Hud.Terminal.LayOut(screen);
        }

        private static void Open(ScreenStage stage, TacSimWorksSection? section = null, string recipe = null)
        {
            stage.Hud.OpenWorks(section, recipe);
            stage.Pass(ScreenStage.SettleMs);
        }

        private static GameObject BodyOf(ScreenStage stage, string name) => stage.Hud.Terminal.Root.transform.Find(name).gameObject;
        private static bool OldStands(ScreenStage stage) => BodyOf(stage, "IndustryTabBody").activeSelf;
        private static bool NewStands(ScreenStage stage) => BodyOf(stage, TacSimWorksTab.BodyName).activeSelf;
        private static Rect PlaceOf(ScreenStage stage, string name)
        {
            var one = (RectTransform)BodyOf(stage, TacSimWorksTab.BodyName).transform.Find(name);
            return new Rect(one.offsetMin.x, -one.offsetMax.y, one.offsetMax.x - one.offsetMin.x, one.offsetMax.y - one.offsetMin.y);
        }

        /// <summary>The lines to the works that went out.</summary>
        private static IEnumerable<string> Orders(ScreenStage stage) => stage.Server.Commands.Where(line => line.StartsWith("+works") || line.StartsWith("+yard") || line.StartsWith("+coop"));

        private static string QuestAt(string recipe, string port, string stage = "order") => $@"{{""schema"":1,""active"":[{{""key"":""tacsim.quests.guided_onboarding/quest.dov_milling"",""title"":""Make Your Ore Worth More"",""category"":""optional"",
            ""checkpoints"":[{{""id"":""mill"",""title"":""Have it milled"",""checked"":false,""live_ready"":false,""objective"":{{""kind"":""works_order"",""market"":""{port}"",""recipe"":""{recipe}"",""runs"":5}},
                ""progress"":{{""have"":0,""need"":5,""pending"":0,""stage"":""{stage}""}}}}]}}],""available"":[],""completed"":[]}}";
        private static void Track(ScreenStage stage, string quest) => stage.Hud.QuestJournal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(JsonNode.Parse(quest)));

        // ---- It stands as a whole, or not at all ------------------------------------------------------------------------

        [Test]
        public void WhileOneSectionHasNoPage_TheOlderTabStands_Whole() => With((stage, _) =>
        {
            var works = stage.Hud.Works;
            var sections = (TacSimWorksSection[])Enum.GetValues(typeof(TacSimWorksSection));
            // Each way in leads to the older tab until the last section has its page.
            var made = new List<DeskStandIn>();
            foreach (var section in sections)
            {
                if (works.Host.PageOf(TacSimWorksTab.IdOf(section)) != null) continue;
                Assert.IsFalse(works.Stands);
                Open(stage);
                Assert.AreEqual((true, false), (OldStands(stage), NewStands(stage)), $"before {section}");
                made.Add(new DeskStandIn(works.Host));
                works.Put(section, made[made.Count - 1]);
            }
            Assert.IsTrue(made.All(page => page.Draws == 0 && page.Follows == 0 && !page.IsShown));
            Assert.IsTrue(works.Stands);
            Open(stage);
            Assert.AreEqual((false, true), (OldStands(stage), NewStands(stage)));
        }, stands: false);

        /// <summary>The older tab asks what it always did, and the new one asks nothing beside it.</summary>
        [Test]
        public void WhileTheOlderTabStands_ThisOneAsksForNothing() => With((stage, _) =>
        {
            stage.Server.Asked.Clear();
            stage.Hud.OpenWorks(TacSimWorksSection.CoopYard);
            stage.Pass(ScreenStage.SettleMs);
            Assert.IsFalse(stage.Server.Asked.Any(ask => ask.Contains(@"""sections"":[""facilities"",""recipes""]")), string.Join("\n", stage.Server.Asked));
            Assert.AreEqual(TacSimEconomyParsers.IndustryCatalogCategory.Drydock, stage.Hud.EconomyPanels.SelectedIndustryCategory);
            Assert.AreEqual(TacSimWorksWhere.Loading, stage.Hud.Works.State.Place.Where);
            Assert.IsFalse(stage.Hud.Terminal.Root.GetComponentsInChildren<Button>().Any(button => button.name == TacSimTerminal.RefreshName));
        }, stands: false);

        [Test]
        public void WhenItStands_TheOlderTabAsksForNothing_AndTwoRequestsAreEnough() => With((stage, _) =>
        {
            stage.Server.Asked.Clear();
            Open(stage);
            CollectionAssert.AreEquivalent(new[] { @"port.industry {""sections"":[""facilities"",""recipes""]}", @"port.industry {""include_closed"":true,""sections"":[""orders""]}" },
                stage.Server.Asked.Where(ask => ask.StartsWith("port.industry") || ask.StartsWith("port.operations") || ask.StartsWith("mind.")));
            stage.Server.Asked.Clear();
            foreach (var section in new[] { TacSimWorksSection.Parts, TacSimWorksSection.CoreShop, TacSimWorksSection.Operations }) Open(stage, section);
            CollectionAssert.IsEmpty(stage.Server.Asked, "another section asks only for what its own page reads");
        });

        // ---- The places -------------------------------------------------------------------------------------------------

        [TestCase(1600f, 900f, 850f, 629f)]
        [TestCase(1920f, 1080f, 1170f, 809f)]
        [TestCase(2560f, 1080f, 1810f, 809f)]
        public void ThePageGetsWhatIsLeft(float width, float height, float wide, float high) => With((stage, pages) =>
        {
            float bandHigh = 0f, stripHigh = 0f;
            var host = stage.Hud.Works.Host;
            host.PutBand(new DeskStandIn.Band(host.BandInto) { High = _ => bandHigh });
            host.PutStrip(new DeskStandIn.Band(host.StripInto) { High = _ => stripHigh });
            Open(stage);
            SizeTo(stage, new Vector2(width, height));
            var page = pages[TacSimWorksSection.Refining];
            Vector2 Draw(float band, float strip)
            {
                (bandHigh, stripHigh) = (band, strip);
                host.Draw();
                return page.Size;
            }
            Assert.AreEqual(new Vector2(wide, high), Draw(0f, 0f));
            Assert.AreEqual((new Rect(216f, 34f, wide, high), new Rect(0f, 0f, 180f, 575f), 197f), (PlaceOf(stage, TacSimDeskHost.PageName), PlaceOf(stage, TacSimDeskHost.SideName), PlaceOf(stage, "Rule").x));
            Assert.AreEqual(high - 54f, Draw(44f, 0f).y);
            Assert.AreEqual(new Rect(216f, 88f, wide, high - 54f), PlaceOf(stage, TacSimDeskHost.PageName));
            Assert.AreEqual(PlaceOf(stage, TacSimDeskHost.PageName), PlaceOf(stage, TacSimDeskHost.ListsName));
            // A band of two lines pushes the strip and the page down.
            Assert.AreEqual(high - 73f - 78f, Draw(63f, 68f).y);
            Assert.AreEqual((new Rect(216f, 34f, wide, 63f), new Rect(216f, 107f, wide, 68f)), (PlaceOf(stage, TacSimDeskHost.BandName), PlaceOf(stage, TacSimDeskHost.StripName)));
            Draw(0f, 68f);
            Assert.IsFalse(BodyOf(stage, TacSimWorksTab.BodyName).transform.Find(TacSimDeskHost.BandName).gameObject.activeSelf);
            Assert.AreEqual(34f, PlaceOf(stage, TacSimDeskHost.StripName).y);
            // The list lies over the page, and the whole of it is the last to be drawn.
            var body = BodyOf(stage, TacSimWorksTab.BodyName).transform;
            Assert.AreEqual(TacSimDeskHost.ListsName, body.GetChild(body.childCount - 1).name);
        });

        /// <summary>The line beside the title is whole: without room it goes under it, and what follows goes down.</summary>
        [Test]
        public void ALineWithoutRoomBesideTheTitle_GoesUnderIt() => With((stage, pages) =>
        {
            var page = pages[TacSimWorksSection.Refining];
            page.Line = string.Join(" ", Enumerable.Repeat("places", 40));
            Open(stage);
            var line = PlaceOf(stage, TacSimDeskHost.LineName);
            Assert.AreEqual((216f, 28f, 850f), (line.x, line.y, line.width));
            Assert.Greater(line.height, 16f);
            Assert.AreEqual(28f + line.height + 6f, PlaceOf(stage, TacSimDeskHost.PageName).y);
            page.Line = null;
            stage.Hud.Works.Draw();
            Assert.AreEqual(34f, PlaceOf(stage, TacSimDeskHost.PageName).y);
        });

        // ---- The sidebar ------------------------------------------------------------------------------------------------

        [Test]
        public void TheSidebar_HasTheSectionsWithTheirCounts_AndMarksTheOneOfTheQuest() => With((stage, _) =>
        {
            Open(stage);
            Assert.AreEqual(string.Join("\n", "Orders", "Your orders 1", "Works", "[Refining] 5", "Munitions 8", "Parts 13", "Modules 3", "Shipyard", "Light yard 6", "Heavy yard 11", "Co-op yard",
                "Your ship", "Ship bay", "Core shop", "Posture and captives", "Other", "Operations", "Minds >"), stage.Hud.Works.Host.Side.Shown);
            Track(stage, QuestAt("dray", "stickney"));
            stage.Hud.Works.Draw();
            StringAssert.Contains("◆ Light yard 6", stage.Hud.Works.Host.Side.Shown);
        });

        [Test]
        public void TheLinkOfTheSidebar_OpensTheMinds_AndTurnsNothing() => With((stage, _) =>
        {
            Open(stage, TacSimWorksSection.Parts);
            stage.PressNamed("Side_Minds");
            Assert.IsTrue(stage.Minds.IsTerminalOpen);
            Assert.AreEqual("Parts", stage.Hud.Works.OpenSection);
        });

        /// <summary>`tools/tacsim-shot` reads the open section out of the memory of the client, so it has to be an auto property.</summary>
        [Test]
        public void TheOpenSection_IsAnAutoProperty() => With((stage, _) =>
        {
            Open(stage, TacSimWorksSection.Operations);
            var field = typeof(TacSimWorksTab).GetField("<OpenSection>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field.GetCustomAttribute<CompilerGeneratedAttribute>());
            Assert.AreEqual("Operations", field.GetValue(stage.Hud.Works));
            Assert.IsNotNull(typeof(TacSimHudController).GetField("<Works>k__BackingField", BindingFlags.Instance | BindingFlags.NonPublic));
        });

        // ---- The ways in ------------------------------------------------------------------------------------------------

        [Test]
        public void EachWayIn_OpensItsSection_AndElseTheLastOne() => With((stage, pages) =>
        {
            var hud = stage.Hud;
            string Does(Action way)
            {
                way();
                stage.Pass(ScreenStage.SettleMs);
                Assert.IsTrue(hud.IsTradePanelOpen && hud.ActiveTradeTab == TradeTerminalTab.Industry && NewStands(stage));
                return hud.Works.OpenSection;
            }
            Assert.AreEqual("Refining", Does(() => stage.Game.ExecutePlayerCommand("ui:open_industry")), "the first time");
            Assert.AreEqual("CoopYard", Does(() => stage.Game.ExecutePlayerCommand("ui:open_yard")));
            hud.CloseTradeTerminal();
            Assert.AreEqual("CoopYard", Does(() => stage.Game.ExecutePlayerCommand("ui:open_industry")), "the last one of this session");
            Does(() => hud.Works.Host.Show("Munitions"));
            Assert.AreEqual("CoopYard", Does(hud.JumpFromExchangeToRefitYard));
            Track(stage, QuestAt("dray", "ceres"));
            Assert.AreEqual("LightYard", Does(() => stage.Game.ExecutePlayerCommand("ui:open_industry")), "the recipe that the quest waits for");
            Does(() => hud.Works.Host.Show("Parts"));
            Assert.AreEqual("LightYard", Does(hud.ShowTheWorks));
            Does(() => hud.Works.Host.Show("Parts"));
            Assert.AreEqual("Parts", Does(() => hud.SwitchTradeTerminalTab(TradeTerminalTab.Industry)), "the word of the tab alone turns nothing");
            CollectionAssert.IsEmpty(Orders(stage));
        });

        /// <summary>A way in that names a recipe opens its section and its quote. It books nothing.</summary>
        [Test]
        public void AWayInWithARecipe_OpensItsQuote_AndSendsNothing() => With((stage, _) =>
        {
            stage.Server.Asked.Clear();
            Open(stage, recipe: "module_line");
            Assert.AreEqual(("Modules", "module_line"), (stage.Hud.Works.OpenSection, stage.Hud.Works.State.Asked));
            Assert.AreEqual(1, stage.Server.Asked.Count(ask => ask.Contains(@"""recipe"":""module_line"",""quantity"":1")));
            CollectionAssert.IsEmpty(Orders(stage));
        });

        // ---- One section at a time --------------------------------------------------------------------------------------

        [Test]
        public void OnlyTheOpenSectionIsShown_AndOnlyWhileItsTabIs() => With((stage, pages) =>
        {
            string Shown() => string.Join(" ", pages.Where(page => page.Value.IsShown).Select(page => page.Key));
            Assert.AreEqual(string.Empty, Shown());
            Open(stage, TacSimWorksSection.ShipBay);
            Assert.AreEqual("ShipBay", Shown());
            Open(stage, TacSimWorksSection.CoreShop);
            Assert.AreEqual("CoreShop", Shown());
            stage.Hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs);
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(string.Empty, Shown(), "what only that page reads is no longer asked for");
            stage.Hud.SwitchTradeTerminalTab(TradeTerminalTab.Industry);
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual("CoreShop", Shown());
            stage.Hud.CloseTradeTerminal();
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(string.Empty, Shown());
        });

        private static TacSimAct Cancel(int order = 170) => new TacSimAct { Id = $"order:{order}:cancel", Label = "Cancel", Command = $"+works/cancel {order}", Names = $"cancels order {order}" };

        [Test]
        public void AFirstPress_DoesNotLiveOnInAnotherSection_NorUnderTheHelp() => With((stage, _) =>
        {
            Open(stage);
            var acts = stage.Hud.Works.Acts;
            void Arm()
            {
                ScreenStage.AMoment();
                acts.Press(Cancel());
                Assert.IsTrue(acts.IsArmed(Cancel()));
            }
            Arm();
            stage.PressNamed("Side_Munitions");
            Assert.IsFalse(acts.IsArmed(Cancel()));
            Arm();
            stage.PressNamed(TacSimTerminal.HelpName);
            Assert.IsFalse(acts.IsArmed(Cancel()));
            Assert.IsFalse(NewStands(stage), "the help stands in place of the tab");
            ScreenStage.AMoment();
            stage.PressNamed(TacSimTerminal.HelpName);
            Assert.IsTrue(NewStands(stage));
            Arm();
            stage.Hud.CloseTradeTerminal();
            Assert.IsFalse(acts.IsArmed(Cancel()));
            CollectionAssert.IsEmpty(Orders(stage));
        });

        [Test]
        public void Esc_ClosesTheListFirst_AndThenTheWindow() => With((stage, pages) =>
        {
            Open(stage);
            pages[TacSimWorksSection.Refining].IsOpen = true;
            stage.Hud.LeaveTradeTerminal();
            Assert.AreEqual((false, true), (pages[TacSimWorksSection.Refining].IsOpen, stage.Hud.IsTradePanelOpen));
            stage.Hud.LeaveTradeTerminal();
            Assert.IsFalse(stage.Hud.IsTradePanelOpen);
            // A list closes with its section, and with the tab.
            foreach (var leaves in new Action[] { () => stage.Hud.Works.Host.Show("Parts"), () => stage.Hud.SwitchTradeTerminalTab(TradeTerminalTab.Jobs), stage.Hud.CloseTradeTerminal })
            {
                Open(stage, TacSimWorksSection.Refining);
                pages[TacSimWorksSection.Refining].IsOpen = true;
                leaves();
                Assert.IsFalse(pages[TacSimWorksSection.Refining].IsOpen);
            }
        });

        // ---- What goes out and comes back -------------------------------------------------------------------------------

        [Test]
        public void Refresh_AsksForTheWorks_AndForWhatTheOpenPageReads() => With((stage, pages) =>
        {
            Open(stage, TacSimWorksSection.ShipBay);
            int asks = pages[TacSimWorksSection.ShipBay].Asks;
            stage.Server.Asked.Clear();
            stage.PressNamed(TacSimTerminal.RefreshName);
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual((asks + 1, 0), (pages[TacSimWorksSection.ShipBay].Asks, pages[TacSimWorksSection.Refining].Asks));
            Assert.AreEqual(2, stage.Server.Asked.Count(ask => ask.StartsWith("port.industry")), string.Join("\n", stage.Server.Asked));
        });

        /// <summary>The same act in the band, in the strip and in the list has one id, so after one press each of them reads `Sent`.</summary>
        [Test]
        public void AnAct_IsOutForTheWholeTab_AndItsRefusalStandsAtIt() => With((stage, _) =>
        {
            Open(stage);
            var works = stage.Hud.Works;
            var into = TacSimKitChoices.Root(works.Body, "Two");
            var deliver = new TacSimAct { Id = "order:170:deliver", Label = "Deliver", Command = "+works/deliver 170=all", GoesOnce = true };
            var buttons = Enumerable.Range(0, 2).Select(_ => new TacSimKitButton(into, "One", null, works.Acts)).ToList();
            foreach (var button in buttons) button.Show(deliver);
            stage.Server.Asked.Clear();
            stage.Server.Silent = true;
            ScreenStage.AMoment();
            buttons[0].Button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { TacSimKitState.Sent, TacSimKitState.Sent }, buttons.Select(button => button.State));
            stage.Pass(300);
            CollectionAssert.AreEqual(new[] { "+works/deliver 170=all" }, Orders(stage));
            works.Hear(TacSimLogLine.OfServer("error", "Your hold is empty.", "Your hold is empty."));
            Assert.AreEqual("Your hold is empty.", works.State.Refusals.Of("order:170:deliver"));
            stage.Server.Silent = false;
            stage.Pass(12_000);
            works.Acts.Tick();
            CollectionAssert.AreEqual(new[] { TacSimKitState.Rest, TacSimKitState.Rest }, buttons.Select(button => button.State), "the orders were read again");
            Assert.IsTrue(stage.Server.Asked.Any(ask => ask.Contains("orders")));
        });

        /// <summary>The line comes as any line of the server does, when no act is out. What a person wrote is none.</summary>
        [Test]
        public void AGivenUpMove_IsHeardFromTheLog_ButNotFromAPerson() => With((stage, _) =>
        {
            Open(stage);
            const string line = "Order 170: the goods could not be moved; nothing moved.";
            stage.Game.SimulateServerSystemLineForTests(line, playerText: true);
            Assert.IsNull(stage.Hud.Works.State.LateRefusal("170"));
            stage.Game.SimulateServerSystemLineForTests(line);
            Assert.AreEqual(line, stage.Hud.Works.State.LateRefusal("170"));
        });

        [Test]
        public void AnotherCharacter_FindsNothingOfTheLastOne() => With((stage, pages) =>
        {
            Open(stage, TacSimWorksSection.Parts, "mount_30");
            stage.Hud.Works.State.For = "30";
            stage.Hud.ResetSessionState();
            stage.Pass(ScreenStage.SettleMs);
            var works = stage.Hud.Works;
            Assert.AreEqual(("Refining", (string)null, (string)null, 1), (works.OpenSection, works.State.Asked, works.State.For, works.State.Runs));
            Assert.IsTrue(pages.Values.All(page => page.Resets == 1 && !page.IsShown));
        });
    }
}
