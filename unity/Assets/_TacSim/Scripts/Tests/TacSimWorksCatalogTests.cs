using System;
using System.Collections.Generic;
using System.Linq;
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
    /// <summary>The catalog of the works and of the yard in the whole client, against the recorded server.</summary>
    [TestFixture]
    internal sealed class TacSimWorksCatalogTests
    {
        private static readonly TacSimWorksSection[] Sections =
        {
            TacSimWorksSection.Refining, TacSimWorksSection.Munitions, TacSimWorksSection.Parts, TacSimWorksSection.Modules, TacSimWorksSection.LightYard, TacSimWorksSection.HeavyYard,
        };

        private static void With(Action<ScreenStage> before, Action<ScreenStage> check, TacSimWorksSection section = TacSimWorksSection.Refining) => TacSimWorksQuoteTests.With(before, check, section);
        private static TacSimWorksCatalogView Page(ScreenStage stage) => stage.Hud.WorksCatalog;
        private static TacSimKitTable Table(ScreenStage stage) => Page(stage).List.Table;
        private static string RowOf(ScreenStage stage, string recipe) => Table(stage).Shown[Table(stage).Standing.ToList().FindIndex(row => row.Key == TacSimWorksCatalog.KeyOf + recipe)];
        private static string Title(ScreenStage stage) => ((ITacSimDeskPage)Page(stage)).Line;

        private static void Turn(ScreenStage stage, TacSimWorksSection section)
        {
            stage.Hud.OpenWorks(section);
            stage.Pass(100);
        }

        private static string[] Keys(ScreenStage stage) => Table(stage).Standing.Select(row => row.Key.Substring(TacSimWorksCatalog.KeyOf.Length)).ToArray();

        // ---- The rows ---------------------------------------------------------------------------------------------------

        [Test]
        public void EveryRecipeOfTheServer_HasARow_InItsOrder_WithAllThatItTakes() => With(stage => ScreenPictures.WorksAtStickney(stage), stage =>
        {
            var seen = new List<string>();
            foreach (var section in Sections)
            {
                Turn(stage, section);
                string front = TacSimWorksWords.FrontOf(section);
                var rows = stage.Server.Frames["port.industry"]["recipes"][front]["rows"].AsArray();
                CollectionAssert.AreEqual(rows.Select(row => row.Str("recipe")).Where(id => stage.Hud.Works.State.SectionOf(id) == section), Keys(stage), $"{section}");
                seen.AddRange(Keys(stage));
                foreach (var row in rows.Where(row => Keys(stage).Contains(row.Str("recipe"))))
                {
                    string shown = RowOf(stage, row.Str("recipe"));
                    foreach (var good in row["inputs"].AsArray()) StringAssert.Contains($"{good.Long("units")} {good.Str("good_label")}", shown);
                    StringAssert.Contains($"{TacSimKitWords.Credits(row.Long("fee_minor"))} a run", shown);
                    Assert.AreEqual(front == "works", shown.Contains("Sells:"), shown);
                }
            }
            Assert.AreEqual(29 + 17, seen.Distinct().Count());
        });

        [Test]
        public void ARow_SaysWhatTheWorksSays() => With(stage => ScreenPictures.WorksAtCeres(stage, FullHoldFeed.Held("metal_ore", 35, 0), FullHoldFeed.Held("metals", 3, 20_000)), stage =>
        {
            Assert.AreEqual("Metal ore milling | 89 cr a run | 10 metal ore, run-of-mine → 4 metal concentrate | 5 min (2.0 game hours) · hold: 3 runs | Sells: Aitken 215 cr, takes 800 · Stickney 280 cr, takes 2,142 | Quote", RowOf(stage, "metals"));
            StringAssert.Contains("hold: 3 of 5 t", RowOf(stage, "structural_alloys"));
            StringAssert.Contains("hold: enough of 0 of 2 kinds", RowOf(stage, "fittings"));
            StringAssert.Contains("Ceres 600 cr, takes 5,166, here", RowOf(stage, "fittings"));
            Assert.AreEqual("Yard Maintenance Spine, works: 2 of 2 places free · booking fee 847 cr an order", Title(stage));
            Turn(stage, TacSimWorksSection.LightYard);
            Assert.AreEqual("Yard Observation Gallery, yard: 2 of 2 places free · booking fee 1,631 cr an order", Title(stage));
            StringAssert.Contains("Recipe, in the order of the yard".ToUpperInvariant(), Page(stage).List.Shown);
        });

        /// <summary>Nothing that nobody has said stands there as a figure, and never as 0.</summary>
        [Test]
        public void WhatWasNotSaid_IsUnknown() => With(stage =>
        {
            ScreenPictures.WorksAtStickney(stage);
            stage.Server.Frames["port.trade"]["market_bulletins"] = JsonNode.Null;
            var works = stage.Server.Frames["port.industry"];
            foreach (string key in new[] { "fee_minor", "work_units", "inputs", "outputs" }) works["recipes"]["works"]["rows"].AsArray().Find(row => row.Str("recipe") == "volatiles").RemoveKey(key);
            foreach (string key in new[] { "free_slots", "booking_fee_minor" }) works["facilities"]["works"].RemoveKey(key);
        }, stage =>
        {
            Assert.AreEqual("Ice ore milling | fee unknown | unknown → unknown | time unknown | Quote", RowOf(stage, "volatiles"));
            StringAssert.Contains("Sells: unknown", RowOf(stage, "metals"), "the bulletin was not read, which is not the same as no buyer");
            Assert.AreEqual("Yard Maintenance Spine, works: unknown of 2 places free · booking fee unknown", Title(stage));
        });

        [Test]
        public void AGoodThatNobodyBuys_SaysSo() => With(stage => ScreenPictures.WorksAtStickney(stage), stage => StringAssert.Contains("Sells: no buyer in the bulletin", RowOf(stage, "ap_30")), TacSimWorksSection.Munitions);

        // ---- Who buys it ------------------------------------------------------------------------------------------------

        /// <summary>A port with a route from here is a link, which plans the trip and sends nothing. This port is none, and the others stand behind it.</summary>
        [Test]
        public void OnlyAPortWithARoute_IsALink_AndItSendsNothing() => With(stage => ScreenPictures.WorksAtCeres(stage), stage =>
        {
            string row = RowOf(stage, "structural_alloys");
            StringAssert.Contains("Sells: Ceres 520 cr, takes 7,000, here · Stickney 449 cr, takes 10 · No route from here: Ligeia 760 cr, takes 720 · Voltaire 460 cr, takes 2,400", row);
            Button Link(string words) => Table(stage).LinkOf(TacSimWorksCatalog.KeyOf + "structural_alloys", words);
            Assert.IsNull(Link("Ceres 520 cr, takes 7,000, here"));
            Assert.IsNull(Link("Ligeia 760 cr, takes 720"));
            int sent = stage.Server.Commands.Count;
            ScreenStage.AMoment();
            Link("Stickney 449 cr, takes 10").onClick.Invoke();
            Assert.AreEqual((TradeTerminalTab.Sailing, TacSimSailingPage.Departure, "stickney"), (stage.Hud.ActiveTradeTab, stage.Hud.Sailing.Page, stage.Hud.Trade.SelectedDestinationPort));
            Assert.AreEqual(sent, stage.Server.Commands.Count);
        });

        /// <summary>Aitken is nearer than Stickney, and a port without a route stands behind those with one.</summary>
        [Test]
        public void APortWithoutARoute_StandsBehindTheOthers() => With(stage =>
        {
            ScreenPictures.WorksAtCeres(stage);
            stage.Server.Frames[PortFeedStore.PassageFeed]["destinations"].AsArray().RemoveAll(one => one.Str("venue") == "luna");
        }, stage => StringAssert.Contains("Sells: Stickney 280 cr, takes 2,142 · No route from here: Aitken 215 cr, takes 800", RowOf(stage, "metals")));

        [Test]
        public void WhileNobodyHasSaidWhereTheShipCanGo_NoPortIsALink_AndNoneIsWithoutARoute() => With(stage =>
        {
            ScreenPictures.WorksAtCeres(stage);
            stage.Server.Frames["port.trade"]["ship"]["port"] = JsonNode.FromString("stickney_port");
        }, stage =>
        {
            StringAssert.DoesNotContain(TacSimWorksBuyers.NoRoute, RowOf(stage, "structural_alloys"));
            StringAssert.Contains("Ceres 520 cr, takes 7,000, here", RowOf(stage, "structural_alloys"), "here is where the player stands");
            Assert.IsNull(Table(stage).LinkOf(TacSimWorksCatalog.KeyOf + "structural_alloys", "Stickney 449 cr, takes 10"));
            StringAssert.DoesNotContain("hold:", string.Join("\n", Table(stage).Shown));
            StringAssert.Contains(TacSimWorksCatalogView.NoShip, Page(stage).Words);
        });

        // ---- Where the port takes no such order -------------------------------------------------------------------------

        private static void StandsWithoutPrices(ScreenStage stage, int count)
        {
            var shown = Table(stage).Shown;
            Assert.AreEqual(count, shown.Count);
            Assert.IsFalse(shown.Any(row => Regex.IsMatch(row, @"a run\b|hold:|Quote|\bfee\b")), string.Join("\n", shown));
            Assert.IsFalse(Page(stage).Card.Frame.Root.gameObject.activeSelf);
            Assert.IsNull(Title(stage));
        }

        [Test]
        public void TheHeavyYardAway_SaysWhereItIs_AndListsItsHulls() => With(stage => ScreenPictures.WorksAtCeres(stage), stage =>
        {
            StringAssert.Contains("The heavy yard is at Stickney Yards.", Page(stage).Words);
            StandsWithoutPrices(stage, 11);
            StringAssert.Contains("Mk2 biped hull", string.Join("\n", Table(stage).Shown));
            Turn(stage, TacSimWorksSection.Refining);
            Assert.AreEqual(5, Table(stage).Standing.Count);
            Assert.IsTrue(Page(stage).Card.Frame.Root.gameObject.activeSelf);
        }, TacSimWorksSection.HeavyYard);

        [Test]
        public void AboardAndNowhere_SayIt_AndAboardThereIsAWayAshore()
        {
            void Aboard(ScreenStage stage, string ship)
            {
                ScreenPictures.WorksAtCeres(stage);
                ScreenPictures.Nowhere(stage, ship);
                foreach (string key in new[] { "venue", "port_name", "locker", "berth" }) stage.Server.Frames["port.trade"][key] = JsonNode.Null;
                stage.Server.Frames["port.trade"]["listings"] = JsonNode.NewArray();
            }
            With(stage => Aboard(stage, "Ceres Freeport"), stage =>
            {
                StringAssert.Contains("You are aboard. The works takes orders from the port.", Page(stage).Words);
                StandsWithoutPrices(stage, 5);
                Turn(stage, TacSimWorksSection.HeavyYard);
                StringAssert.Contains("You are aboard. The heavy yard is at Stickney Yards.", Page(stage).Words);
                Assert.Throws<InvalidOperationException>(() => stage.PressAct(TacSimWorksCatalogView.AshoreId), "ashore there is none either");
                Turn(stage, TacSimWorksSection.LightYard);
                StringAssert.Contains("You are aboard. The yard takes orders from the port.", Page(stage).Words);
                ScreenStage.AMoment();
                stage.PressAct(TacSimWorksCatalogView.AshoreId);
                stage.Pass(100);
                CollectionAssert.Contains(stage.Server.Commands, "+ship/leave");
            });
            With(stage => Aboard(stage, null), stage =>
            {
                StringAssert.Contains("You are at no port. The works are at Ceres Freeport and Stickney Yards.", Page(stage).Words);
                StandsWithoutPrices(stage, 5);
            });
        }

        [Test]
        public void WithoutAnAnswer_TheListSaysSo_AndNoRecipeStandsThere() => With(stage =>
        {
            ScreenPictures.WorksAtStickney(stage);
            stage.Server.Silent = true;
        }, stage =>
        {
            StringAssert.Contains("Loading...", Page(stage).List.Shown);
            stage.Pass(12_000);
            StringAssert.Contains("No answer from the game.", Page(stage).List.Shown);
            StringAssert.Contains(TacSimKitList.TryAgain, Page(stage).List.Shown);
            Assert.IsNull(Title(stage));
            stage.Server.Silent = false;
            stage.Hud.Works.AskAgain();
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(5, Table(stage).Standing.Count);
        });

        /// <summary>A server that says nothing of the yard has not said that there is none.</summary>
        [Test]
        public void AFrontThatTheServerDoesNotName_IsUnknown() => With(stage =>
        {
            ScreenPictures.WorksAtStickney(stage);
            stage.Server.Frames["port.industry"]["facilities"].RemoveKey("yard");
        }, stage =>
        {
            StringAssert.Contains("Whether there is a yard here is unknown.", Page(stage).Words);
            StringAssert.DoesNotContain("The yard is at", Page(stage).Words);
        }, TacSimWorksSection.LightYard);

        // ---- The quote beside it ----------------------------------------------------------------------------------------

        [Test]
        public void TheRowOfTheOpenQuote_SaysSo_AndNoRowMoves() => With(stage =>
        {
            ScreenPictures.WorksAtStickney(stage);
            ScreenPictures.QuoteOf(stage, "fittings", 1, 26_500);
        }, stage =>
        {
            var before = Table(stage).Standing.ToList();
            Page(stage).List.Show(TacSimWorksCatalog.KeyOf + "volatiles");
            float down = Page(stage).List.Down;
            ScreenStage.AMoment();
            // A press on the row itself does the same as its button.
            Table(stage).OpenOf(TacSimWorksCatalog.KeyOf + "fittings").onClick.Invoke();
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.Contains(TacSimWorksCatalog.QuoteOpen, RowOf(stage, "fittings"));
            StringAssert.DoesNotContain("| Quote", RowOf(stage, "fittings"));
            Assert.AreEqual(4, Table(stage).Shown.Count(row => row.EndsWith("| Quote")));
            CollectionAssert.AreEqual(before, Table(stage).Standing);
            Assert.AreEqual(down, Page(stage).List.Down);
            // Its words have all their room behind the fee.
            var texts = Page(stage).Card.Frame.Root.parent.GetComponentsInChildren<Text>();
            var (says, fee) = (texts.Single(text => text.text == TacSimWorksCatalog.QuoteOpen), texts.First(text => text.text == "a run"));
            Assert.GreaterOrEqual(says.rectTransform.offsetMin.x + says.rectTransform.sizeDelta.x - says.preferredWidth, fee.rectTransform.offsetMax.x);
        });

        /// <summary>A way in that names a recipe brings its row, and so does the quest. Nothing else scrolls by itself.</summary>
        [Test]
        public void TheRowThatThePlayerComesFor_IsInView() => With(stage => ScreenPictures.WorksAtStickney(stage), stage =>
        {
            Assert.AreEqual(0f, Page(stage).List.Down);
            stage.Hud.OpenWorks(recipe: "tycho_lifter");
            stage.Pass(ScreenStage.SettleMs);
            var list = Page(stage).List;
            var (top, height) = Table(stage).PlaceOf(TacSimWorksCatalog.KeyOf + "tycho_lifter").Value;
            Assert.Greater(list.Down, 0f);
            Assert.LessOrEqual(top + height, list.Down + 629f - TacSimKitTable.HeadHeight + 0.5f);
            Turn(stage, TacSimWorksSection.Parts);
            Assert.AreEqual(0f, list.Down, "another section begins at its top");
        }, TacSimWorksSection.HeavyYard);

        // ---- The quest --------------------------------------------------------------------------------------------------

        [Test]
        public void TheRecipeOfTheQuest_SaysWhatItWants()
        {
            void Case(string port, string at, int ordered, string wants) => With(stage =>
            {
                ScreenPictures.WorksAtCeres(stage);
                ScreenPictures.WorksQuest(stage, port, at, ordered);
            }, stage =>
            {
                StringAssert.Contains($"| {wants} |", RowOf(stage, "metals"));
                Assert.AreEqual(1, Table(stage).Shown.Count(row => row.Contains("quest")));
                Assert.AreEqual(port == "ceres", Table(stage).ButtonOf(TacSimWorksCatalog.KeyOf + "metals") != null && stage.Hud.Works.State.StepHere != null);
            });
            Case("ceres", "order", 0, "for the quest: 5 runs");
            Case("ceres", "supply", 5, "for the quest: 5 runs, booked as order 172");
            Case("ceres", "order", 2, "for the quest: 5 runs, 2 of them booked as order 172");
            // An order here would count for nothing.
            Case("stickney", "order", 0, "the quest wants it at Stickney Yards");
        }

        /// <summary>No word of the client ranks a recipe, calls a thing a person, or has a short form that nobody knows.</summary>
        [Test]
        public void TheWords_AreTheClients() => With(stage =>
        {
            ScreenPictures.WorksAtStickney(stage);
            ScreenPictures.ForOrganizations(stage);
            stage.Server.Frames["port.industry recipe"] = RecordedPortServer.Sample("port_industry_recipe.json");
        }, stage =>
        {
            var all = new List<string>();
            foreach (var section in Sections)
            {
                Turn(stage, section);
                all.Add(Page(stage).Words);
            }
            stage.Hud.OpenWorks(recipe: "dray");
            stage.Hud.Works.State.For = "30";
            stage.Pass(ScreenStage.SettleMs);
            all.Add(Page(stage).Words);
            StringAssert.DoesNotMatch(@"\b([Ss]he|[Hh]ers?|[Hh]e|[Hh]is|[Bb]est|IC|WU|[Mm]argins?|[Pp]rofit|[Ww]eapons?)\b", string.Join("\n", all));
        });

        /// <summary>A recipe row: the first line is as high as its button, and the lines under it go under the button too.</summary>
        [Test]
        public void TheLinesOfARow_GoUnderItsButton() => With(stage => ScreenPictures.WorksAtStickney(stage), stage =>
        {
            var row = Table(stage).ButtonOf(TacSimWorksCatalog.KeyOf + "metals").Root.parent;
            var button = Table(stage).ButtonOf(TacSimWorksCatalog.KeyOf + "metals").Root;
            var line = (RectTransform)row.GetComponentsInChildren<Text>().First(text => text.text.Contains("→")).transform;
            Assert.AreEqual(-8f, button.anchoredPosition.y);
            Assert.AreEqual(8f + TacSimKitButton.InTable, -line.offsetMax.y);
            Assert.AreEqual(460f - 16f, line.sizeDelta.x);
        });
    }
}
