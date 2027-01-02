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
using static TacSim.Tests.DossierShipRig;

namespace TacSim.Tests
{
    /// <summary>The page `Ship` of the dossier: the charter, the plan, the berth, the chooser, the posture and the people held aboard.</summary>
    [TestFixture]
    internal sealed class TacSimShipPageTests
    {
        private static void With(string id, Action<DossierShipRig> check, Action<ScreenStage> more = null, bool plays = false)
        {
            using var rig = new DossierShipRig(id, more, plays);
            check(rig);
        }

        private static JsonNode CoopOf(ScreenStage stage) => stage.Server.Frames["port.finance"]["coop"];
        private static JsonNode RowOf(ScreenStage stage) => stage.Server.Frames["port.fleet"]["hulls"]["rows"][0];
        private static Action<ScreenStage> Charter(string more) => stage => Set(CoopOf(stage), more);
        private static Action<ScreenStage> Hull(string more) => stage => Set(RowOf(stage), more);

        // ---- The charter ------------------------------------------------------------------------------------------------

        [Test]
        public void AboardBothActsOfTheCharterAreOff_EachWithTheReasonOfTheServer_AndThePostureIsOn() => With("coop-charter", rig =>
        {
            foreach (string line in new[] { "Salt Moth", "Dray · FPC-D-0403 · docked at Ceres Freeport", "IN FORCE", "The Co-op takes a quarter of the trading margin.", "23,493 of 90,000 cr · 26%", "66,507 cr", "0, with a margin of 0 cr",
                         "It leaves aboard: 108 t of reaction mass and 146 crew-days.", rig.Coop.Str("release_blocked_text"), rig.Coop.Str("buy_out_blocked_text") })
                StringAssert.Contains(line, rig.Words);
            Assert.AreEqual(("Buy the ship 90,000 cr", false), rig.Reads(TacSimShipRows.BuyId));
            Assert.AreEqual(("Hand the ship back", false), rig.Reads(TacSimShipRows.ReleaseId));
            CollectionAssert.IsEmpty(rig.Press(TacSimShipRows.ReleaseId));
            // Aboard nobody knows a way on foot, and none is offered.
            Assert.IsNull(rig.ButtonOf($"walk:{TacSimCoopYard.OfficeEntry}"));
            rig.Stage.PressNamed($"{TacSimPostureCard.SegmentsName}_guard");
            CollectionAssert.AreEqual(new[] { "+ship/posture guard" }, rig.Sent);
        });

        [Test]
        public void TheBuyoutGoesAtTheSecondPress_AndNamesPriceAndShip() => With("charter-enough", rig =>
        {
            StringAssert.Contains(TacSimShipRows.HasEnough, rig.Words);
            Assert.AreEqual(1f, rig.Page.Charter.Saved.IsUnknown ? 0f : 1f);
            StringAssert.Contains("90,000 of 90,000 cr · 100%", rig.Words);
            rig.GoesAtTheSecondPress(TacSimShipRows.BuyId, "pays 90,000 cr and takes the title of the Salt Moth.", "+coop/buyout", "Confirm");
        });

        [Test]
        public void HandingBackSaysAllOfIt_AndItsButtonDoesNotMove() => With("charter-desk", rig =>
        {
            var button = rig.ButtonOf(TacSimShipRows.ReleaseId);
            float was = button.Root.anchoredPosition.y, over = rig.Page.View.sizeDelta.y;
            CollectionAssert.IsEmpty(rig.Press(TacSimShipRows.ReleaseId));
            Assert.AreEqual(was, button.Root.anchoredPosition.y, 0.01f);
            Assert.AreEqual(over, rig.Page.View.sizeDelta.y, 0.01f, "the sentence has its room from the start");
            Assert.AreEqual(TacSimKitKind.Destructive, button.Kind);
            TacSimSecondPress.DropWaiting();
            rig.GoesAtTheSecondPress(TacSimShipRows.ReleaseId, "gives up the Salt Moth, with 108 t of reaction mass and 146 crew-days of stores. Everybody aboard is put ashore, and the sailing plan stops.", "+coop/release", "Confirm hand back");
        });

        /// <summary>The client can be wrong about the money, and the server can have another reason.</summary>
        [Test]
        public void ThatTheMoneyIsThereTurnsNoButtonOn() => With("charter-desk", rig =>
        {
            Assert.AreEqual((TacSimShipRows.HasEnough, false), (rig.Words.Contains(TacSimShipRows.HasEnough) ? TacSimShipRows.HasEnough : null, rig.Reads(TacSimShipRows.BuyId).IsOn));
        }, Charter(@"{""buyout_gap_minor"":0}"));

        [TestCase(@"{""release_forfeits"":{""reaction_mass_t"":80,""crew_days"":null}}", "It leaves aboard: 80 t of reaction mass and an unknown number of crew-days.")]
        [TestCase(@"{""release_forfeits"":{""reaction_mass_t"":null,""crew_days"":12}}", "It leaves aboard: an unknown amount of reaction mass and 12 crew-days.")]
        [TestCase(@"{""hull_name"":null}", "It leaves aboard: 108 t")]
        public void WithoutAllOfItsTerms_TheShipIsNotHandedBack(string more, string says) => With("charter-desk", rig =>
        {
            Assert.IsFalse(rig.Reads(TacSimShipRows.ReleaseId).IsOn);
            StringAssert.Contains("The server did not say all of its terms.", rig.Words);
            StringAssert.Contains(says, rig.Words);
            CollectionAssert.IsEmpty(rig.Press(TacSimShipRows.ReleaseId));
        }, Charter(more));

        [Test]
        public void AnotherPriceDropsTheFirstPress() => With("charter-enough", rig =>
        {
            rig.Press(TacSimShipRows.BuyId);
            Set(rig.Coop, @"{""buyout_minor"":9500000}");
            rig.Changes("port.finance/coop");
            CollectionAssert.IsEmpty(rig.Press(TacSimShipRows.BuyId), "the price is not that of the first press");
            StringAssert.Contains("Press again to send: pays 95,000 cr", rig.Words);
            CollectionAssert.AreEqual(new[] { "+coop/buyout" }, rig.Press(TacSimShipRows.BuyId));
        });

        private static TacSimCharterSheet Sheet(string more)
        {
            var coop = RecordedPortServer.Sample("port_finance.json")["coop"].Clone();
            Set(coop, more);
            return TacSimShipRows.CharterOf(coop);
        }

        [TestCase("{}", "in force", TacSimKitTone.Good, null, true)]
        [TestCase(@"{""in_force"":false}", "not in force", TacSimKitTone.Plain, null, true)]
        [TestCase(@"{""in_force"":null}", "unknown", TacSimKitTone.Open, null, true)]
        [TestCase(@"{""status"":""buyout_pending""}", "being entered", TacSimKitTone.Plain, "The buyout is being entered.", false)]
        [TestCase(@"{""status"":""graduated"",""title_is_own"":true}", "bought out", TacSimKitTone.Plain, "The ship is yours.", false)]
        [TestCase(@"{""status"":""graduated"",""title_is_own"":false}", "bought out", TacSimKitTone.Plain, "The ship is not yours any more.", false)]
        [TestCase(@"{""status"":""revoked""}", "ended", TacSimKitTone.Plain, null, false)]
        [TestCase(@"{""record_unreadable"":true}", "cannot be read", TacSimKitTone.Open, null, false)]
        [TestCase(@"{""status"":""under_review""}", "under review", TacSimKitTone.Open, null, false)]
        [TestCase(@"{""status"":null}", "unknown", TacSimKitTone.Open, null, false)]
        public void EachStateOfACharterHasItsWord_AndOnlyARunningOneHasFiguresAndActs(string more, string state, TacSimKitTone tone, string line, bool isOpen)
        {
            var its = Sheet(more);
            Assert.AreEqual((state, tone, isOpen), (its.State, its.Tone, its.IsOpen));
            if (!isOpen) Assert.AreEqual(line, its.Line);
            Assert.AreEqual(isOpen, its.Buy != null && its.Release != null && its.Buyout != null);
        }

        [TestCase(@"{""buyout_gap_minor"":null}", null, "unknown", false)]
        [TestCase(@"{""buyout_gap_minor"":12000000}", "0 of 90,000 cr · 0%", "120,000 cr", false)]
        [TestCase(@"{""buyout_gap_minor"":100}", "89,999 of 90,000 cr · 99%", "1 cr", false)]
        [TestCase(@"{""buyout_gap_minor"":0}", "90,000 of 90,000 cr · 100%", TacSimShipRows.HasEnough, true)]
        [TestCase(@"{""buyout_gap_minor"":-500}", "90,000 of 90,000 cr · 100%", TacSimShipRows.HasEnough, true)]
        public void WhatIsSavedIsNeverGuessed(string more, string saved, string gap, bool enough)
        {
            var its = Sheet(more);
            Assert.AreEqual((saved, gap, enough, saved == null), (its.Saved, its.Gap, its.HasEnough, its.Share == null));
        }

        [Test]
        public void WithoutAPriceNobodyBuys()
        {
            var its = Sheet(@"{""buyout_minor"":null,""can_buy_out"":true,""sales"":3,""margin_minor"":null,""shares_minor"":null,""share_words"":null}");
            Assert.AreEqual((false, "The server did not say all of its terms.", (string)null), (its.Buy.IsOn, its.Buy.Reason, its.Buy.Price));
            Assert.AreEqual(("unknown", "3, with an unknown margin", "unknown"), (its.Buyout, its.Sales, its.Shares));
            Assert.AreEqual("What the Co-op takes of the trading margin is not told to you.", its.Line);
        }

        [Test]
        public void WithoutACharterThereIsNoBlock_AndWithOneThatIsOverOneLineAtTheFoot()
        {
            With("sheet-ship", rig => Assert.IsFalse(rig.Words.Contains("CHARTER") || rig.Words.Contains(TacSimShipPage.GiveUp.ToUpperInvariant()), rig.Words));
            With("charter-ended", rig =>
            {
                StringAssert.Contains("CHARTER OF THE SALT MOTH", rig.Words);
                StringAssert.Contains("ENDED", rig.Words);
                Assert.IsNull(rig.ButtonOf(TacSimShipRows.BuyId));
                Assert.IsNull(rig.ButtonOf(TacSimShipRows.ReleaseId));
                StringAssert.DoesNotContain("90,000", rig.Words);
            });
        }

        /// <summary>`build_coop_section` of `port_finance_feed/coop.rs` sends nothing but this for books that do not read.</summary>
        [Test]
        public void BooksThatCannotBeReadAreNoShipThatIsGone() => With("charter-ended", rig =>
        {
            StringAssert.Contains("CHARTER OF THE CO-OP", rig.Words);
            StringAssert.Contains("CANNOT BE READ", rig.Words);
            StringAssert.Contains("Long Haul", rig.Words);
            StringAssert.DoesNotContain("gone", rig.Words.ToLowerInvariant());
        }, stage => stage.Server.Frames["port.finance"]["coop"] = JsonNode.Parse(@"{""record_unreadable"":true}"));

        /// <summary>The list of the ships has none without a charter in force, such as the one of a buyout that was paid back. The figures stay all the same.</summary>
        [TestCase(true)]
        [TestCase(false)]
        public void AnActiveCharterThatIsNotInForceKeepsItsFiguresAndTheReasonsOfTheServer(bool hasAnother) => With(hasAnother ? "charter-ended" : "ship-none", rig =>
        {
            foreach (string line in new[] { "CHARTER OF THE SALT MOTH", "NOT IN FORCE", "90,000 cr", "Sales so far", "The Co-op's share so far", "No buyout now.", "GIVE THE SALT MOTH UP", "No handing back now." }) StringAssert.Contains(line, rig.Words);
            Assert.AreEqual(("Buy the ship 90,000 cr", false), rig.Reads(TacSimShipRows.BuyId));
            Assert.AreEqual(("Hand the ship back", false), rig.Reads(TacSimShipRows.ReleaseId));
            Assert.AreEqual(1, Regex.Matches(rig.Words, "CHARTER OF").Count);
            if (!hasAnother) return;
            float Top() => rig.Page.View.GetComponentsInChildren<RectTransform>().Single(one => one.name == TacSimCharterCard.Name).offsetMax.y;
            Assert.Less(Top(), -60f, "under what is of the ship at the top");
            // The same ship in the list again has its card at the top.
            Set(rig.Row, @"{""hull_id"":""#200"",""hull_name"":""Salt Moth""}");
            rig.Changes("port.fleet/hulls");
            StringAssert.Contains("CHARTER OF THE CO-OP", rig.Words);
            StringAssert.DoesNotContain("CHARTER OF THE SALT MOTH", rig.Words);
            Assert.AreEqual(0f, Top());
        }, stage =>
        {
            var coop = RecordedPortServer.Sample("port_finance.json")["coop"].Clone();
            Set(coop, @"{""hull_id"":""#200"",""hull_name"":""Salt Moth"",""status"":""active"",""in_force"":false,""buyout_gap_minor"":null,""release_forfeits"":null,""can_buy_out"":false,""buy_out_blocked_text"":""No buyout now."",
                ""can_release"":false,""release_blocked_text"":""No handing back now.""}");
            stage.Server.Frames["port.finance"]["coop"] = coop;
        });

        [Test]
        public void AnOldAnswerSpendsNothing() => With("charter-enough", rig =>
        {
            rig.Stage.Server.Refusal = "Too many requests.";
            rig.Changes("port.finance/coop");
            rig.Settle();
            StringAssert.Contains("This may be out of date. Too many requests.", rig.Words);
            Assert.IsFalse(rig.Reads(TacSimShipRows.BuyId).IsOn || rig.Reads(TacSimShipRows.ReleaseId).IsOn);
            StringAssert.Contains("90,000 of 90,000 cr", rig.Words);
        });

        [Test]
        public void ARefusalStandsUnderItsAct_AndTheActIsFreeAgain() => With("charter-enough", rig =>
        {
            rig.Press(TacSimShipRows.BuyId);
            rig.Press(TacSimShipRows.BuyId);
            rig.Stage.Tell("sys", JsonNode.Parse(@"[{""text"":""Goods are still moving."",""tag"":""error""}]"));
            rig.Settle();
            StringAssert.Contains("Goods are still moving.", rig.Words);
            Assert.IsTrue(rig.Reads(TacSimShipRows.BuyId).IsOn);
        });

        [Test]
        public void WithoutAConnectionNothingGoes_AndTheWindowSaysItOnce() => With("trade-captives", rig =>
        {
            rig.Stage.SetConnection(MushWsConnectionState.Reconnecting, 40.0);
            ScreenStage.AMoment();
            rig.Window.Follow();
            string why = rig.Hud.WhyNothingGoes, all = rig.Window.Words;
            Assert.AreEqual(1, (all.Length - all.Replace(why, string.Empty).Length) / why.Length, all);
            foreach (string id in new[] { "release:#892", TacSimShipRows.BuyId, TacSimShipRows.ReleaseId }) Assert.IsFalse(rig.Reads(id).IsOn, id);
            Assert.IsFalse(rig.Window.Into.GetComponentsInChildren<UnityEngine.UI.Button>().Any(one => one.name.StartsWith(TacSimPostureCard.SegmentsName) && one.interactable));
            Assert.IsTrue(rig.Reads(Walk).IsOn, "the walk is none of its acts that send");
        }, stage =>
        {
            Set(CoopOf(stage), @"{""can_buy_out"":true,""buy_out_blocked_text"":null}");
            Set(RowOf(stage), @"{""may_set_posture"":true,""set_posture_blocked_text"":null}");
        });

        // ---- The way to the desk ------------------------------------------------------------------------------------------

        private const string Walk = "walk:" + TacSimCoopYard.OfficeEntry;

        /// <summary>The button stands in the card of the charter, and not at the foot.</summary>
        private static bool IsInTheCard(DossierShipRig rig) => rig.ButtonOf(Walk).Root.parent.name == TacSimCharterCard.Name;

        [Test]
        public void AshoreWithMoneyStillToSave_TheWayStandsAtTheFoot_AndClosesTheWindow() => With("charter-walk", rig =>
        {
            Assert.IsFalse(IsInTheCard(rig));
            StringAssert.Contains(rig.Coop.Str("release_blocked_text"), rig.Words);
            // A walk is no line to the server.
            CollectionAssert.IsEmpty(rig.Press(Walk));
            Assert.IsFalse(rig.Window.IsOpen);
        });

        [Test]
        public void WithEnoughItStandsBesideTheBuyoutInstead_AndTheReasonOfTheServerWithIt() => With("charter-walk", rig =>
        {
            Assert.IsTrue(IsInTheCard(rig));
            StringAssert.Contains("Goods are still moving through the Salt Moth's hold", rig.Words);
            Assert.AreEqual(1, rig.Window.Frame.Root.GetComponentsInChildren<TacSimKitTouch>().Count(one => one.On?.Id == Walk));
        }, Charter(@"{""buyout_gap_minor"":0,""buy_out_blocked_text"":""Goods are still moving through the Salt Moth's hold; nothing changes hands until they are in or out.""}"));

        [Test]
        public void AtTheDesk_AtAnotherPort_AndWithTheShipElsewhere_ThereIsNone()
        {
            With("charter-desk", rig => Assert.IsNull(rig.ButtonOf(Walk)), Charter(@"{""can_release"":false,""release_blocked_text"":""Goods are aboard.""}"));
            With("charter-walk", rig => Assert.IsNull(rig.ButtonOf(Walk)), stage => stage.Server.Frames["port.finance"]["port"] = JsonNode.FromString("stickney_port"));
            With("charter-walk", rig => Assert.IsNull(rig.ButtonOf(Walk)), Hull(@"{""port"":""stickney_port"",""port_name"":""Stickney Yards""}"));
            With("charter-walk", rig => Assert.IsNull(rig.ButtonOf(Walk)), Hull(@"{""berth_state"":""under_way"",""port"":null}"));
            With("charter-walk", rig => Assert.IsNull(rig.ButtonOf(Walk)), Hull(@"{""berth_state"":""settled""}"));
        }

        // ---- Several ships --------------------------------------------------------------------------------------------------

        private static readonly Action<ScreenStage> OneOfThemIsChartered = stage =>
        {
            // The ship of the charter is the commanded one, and it is the second by name.
            stage.Server.Frames["port.finance"]["coop"] = RecordedPortServer.Sample("port_finance.json")["coop"];
            Set(CoopOf(stage), @"{""hull_id"":""#200"",""hull_name"":""Quiet Margin""}");
        };

        [Test]
        public void TheChooserHasTheShipsByName_AndIsOpenOnTheCommandedOne() => With("sheet-ship", rig =>
        {
            Assert.AreEqual("Quiet Margin", rig.Page.Box.Shown);
            rig.Stage.PressNamed(TacSimShipPage.ChooserName);
            Assert.AreEqual("YOUR SHIPS, BY NAME\nLong Haul | FPC-D-0777\n✓ Quiet Margin | FPC-D-0403 · you command it\nRed Moth | FPC-D-0511", rig.Page.Menu.Shown);
            rig.Hud.TryCloseTopmostModal();
            Assert.IsTrue(rig.Window.IsOpen && !rig.Page.Menu.IsOpen, "Esc closes the list first");
        });

        [Test]
        public void APickShowsThatShipAlone_LeavesTheHead_AndHoldsUntilTheWindowCloses() => With("sheet-ship", rig =>
        {
            StringAssert.Contains("CHARTER OF THE CO-OP", rig.Words);
            string posture = "a mind flies the ship on";
            StringAssert.Contains(posture, rig.Words);
            var head = rig.Window.Frame.Ship;
            rig.Stage.PressNamed(TacSimShipPage.ChooserName);
            rig.Stage.PressNamed($"{TacSimShipPage.ChooserName}_#500");
            rig.Settle();
            StringAssert.Contains("Dray · FPC-D-0777 · under way for Stickney Yards, 6 h 00 min left", rig.Words);
            StringAssert.Contains(TacSimPostureCard.NotTold, rig.Words);
            foreach (string gone in new[] { "CHARTER", posture, TacSimShipPage.GiveUp.ToUpperInvariant(), TacSimShipRows.OpenPlan, "each hour" }) StringAssert.DoesNotContain(gone, rig.Words);
            Assert.AreEqual(head, rig.Window.Frame.Ship, "the head has the commanded ship");
            rig.Hud.OpenDossier(TacSimDossierPage.Rigs);
            rig.Hud.OpenDossier(TacSimDossierPage.Ship);
            Assert.AreEqual("Long Haul", rig.Page.Box.Shown, "another page drops nothing");
            rig.Hud.CloseDossier();
            rig.Hud.OpenDossier(TacSimDossierPage.Ship);
            Assert.AreEqual("Quiet Margin", rig.Page.Box.Shown);
        }, OneOfThemIsChartered);

        /// <summary>In the engine the frame under the page hears that its window went, also while another page was the open one. CI's stand-in tells no part of it.</summary>
        [Test]
        public void ThePickGoesWithTheWindow_AlsoFromAnotherPage() => With("sheet-ship", rig =>
        {
            rig.Stage.PressNamed(TacSimShipPage.ChooserName);
            rig.Stage.PressNamed($"{TacSimShipPage.ChooserName}_#500");
            rig.Hud.OpenDossier(TacSimDossierPage.Rigs);
            rig.Hud.CloseDossier();
            Assert.IsNull(rig.Page.Picked);
        });

        [Test]
        public void AFirstPressDoesNotWaitBehindAnotherShip() => With("sheet-ship", rig =>
        {
            rig.Press(TacSimShipRows.BuyId);
            Assert.AreEqual(TacSimKitState.Armed, rig.ButtonOf(TacSimShipRows.BuyId).State);
            foreach (string ship in new[] { "#897", "#200" })
            {
                ScreenStage.AMoment();
                rig.Stage.PressNamed(TacSimShipPage.ChooserName);
                rig.Stage.PressNamed($"{TacSimShipPage.ChooserName}_{ship}");
            }
            CollectionAssert.IsEmpty(rig.Press(TacSimShipRows.BuyId));
        }, stage =>
        {
            OneOfThemIsChartered(stage);
            Set(CoopOf(stage), @"{""can_buy_out"":true,""buy_out_blocked_text"":null}");
        });

        [Test]
        public void WithoutACommandedShip_TheFirstByNameStands_AndThePostureIsNotTold() => With("sheet-ship", rig =>
        {
            Assert.AreEqual("Long Haul", rig.Page.Box.Shown);
            StringAssert.Contains(TacSimPostureCard.NotTold, rig.Words);
            Assert.AreEqual((string.Empty, string.Empty), rig.Window.Frame.Ship);
        }, stage =>
        {
            stage.Server.Frames["port.fleet"]["commanded_hull_id"] = JsonNode.Null;
            Set(RowOf(stage), @"{""is_commanded"":false}");
            // The server tells it of none but the commanded one. If it did, the order would still go to that one.
            foreach (var ship in stage.Server.Frames["port.fleet"]["hulls"]["rows"].AsArray()) Set(ship, @"{""posture"":""hold"",""may_set_posture"":true}");
        });

        [Test]
        public void WhoHasNoShipReadsThat_AndThePostureIsNotThere() => With("ship-none", rig =>
        {
            StringAssert.Contains(TacSimShipRows.NoShip, rig.Words);
            StringAssert.Contains(TacSimHeldCard.Nobody, rig.Words);
            StringAssert.DoesNotContain("POSTURE", rig.Words);
            StringAssert.DoesNotContain("Berth", rig.Words);
        });

        [Test]
        public void AStoppedPassageHasTheWordsOfTheServer() => With("ship-stopped", rig =>
            StringAssert.Contains("carrier hull disabled into an open-epoch derelict", rig.Words));

        // ---- The plan and the berth -------------------------------------------------------------------------------------------

        private static TacSimShipRow Plan(string plan, bool isCommanded = true) => TacSimShipRows.PlanOf(JsonNode.Parse($@"{{""is_commanded"":{(isCommanded ? "true" : "false")}{(plan == null ? string.Empty : $@",""orders_plan"":{plan}")}}}"), 0);

        [TestCase(@"{""state"":""running"",""unfinished_step_count"":1,""max_step_count"":16}", "running", "1 of 16 steps", null)]
        [TestCase(@"{""state"":""paused"",""unfinished_step_count"":2,""max_step_count"":16}", "paused", "2 of 16 steps", null)]
        [TestCase(@"{""state"":""held"",""unfinished_step_count"":2,""max_step_count"":16,""hold"":{""reason"":""There is no fuel.""}}", "held", "2 of 16 steps", "There is no fuel.")]
        [TestCase(@"{""state"":""held"",""unfinished_step_count"":null,""max_step_count"":16,""hold"":null}", "held", "unknown of 16 steps", "Why is not told to you.")]
        [TestCase(@"{""record_unreadable"":true}", "It cannot be read.", null, null)]
        [TestCase("null", "You have filed none.", null, null)]
        [TestCase(null, "unknown", null, null)]
        public void ThePlanSaysHowItStands(string plan, string words, string second, string why)
        {
            var its = Plan(plan);
            Assert.AreEqual((words, second, why, TacSimShipRows.OpenPlan), (its.Words, its.Second, its.Why, its.Link));
            Assert.IsNull(Plan(plan, isCommanded: false).Link, "the page of the plans has that of the commanded ship");
        }

        private const string Rent = @"{""role"":""debtor"",""cause"":""berth"",""amount_minor"":500,""repeat_ic_secs"":86400,""repeats"":true,""counterparty"":{""kind"":""organization"",""name"":""Freeport Registry""}}";
        private const string NoArrears = @"{""debts"":[],""total_minor"":0}";
        private static string Berthed(string id, string arrears, string state = "docked") => $@"{{""hull_id"":""{id}"",""berth_state"":""{state}"",""port_name"":""Ceres Freeport"",""berth_arrears"":{arrears}}}";
        private static JsonNode List(bool isCut, params string[] rows) => JsonNode.Parse($@"{{""rows"":[{string.Join(",", rows)}],""total"":{rows.Length},""truncated"":{(isCut ? "true" : "false")}}}");

        private static (string, string, string, string) Berth(JsonNode hulls, JsonNode debts)
        {
            var its = TacSimShipRows.BerthOf(hulls["rows"][0], hulls, debts);
            return (its.Words, its.Second, its.Right, its.Link);
        }

        [Test]
        public void TheRateOfABerthStandsOnlyWhereItCanBeAboutThisShipAlone()
        {
            const string rate = "5 cr each hour (each game day)", to = "to Freeport Registry", owed = @"{""debts"":[],""total_minor"":1500}";
            var one = List(false, Berthed("#1", NoArrears));
            Assert.AreEqual((rate, to, "nothing owed", (string)null), Berth(one, List(false, Rent)));
            Assert.AreEqual((rate, to, "nothing owed", (string)null), Berth(List(false, Berthed("#1", NoArrears, "settled")), List(false, Rent)));
            Assert.AreEqual((rate, to, "owed 15 cr", "Pay"), Berth(List(false, Berthed("#1", owed)), List(false, Rent, Rent.Replace("86400", "null"))), "arrears are no second rent");
            Assert.AreEqual((rate, to, "nothing owed", (string)null), Berth(one, List(false, Rent, Rent.Replace("debtor", "creditor"), Rent.Replace("berth", "locker"))));
            var none = ("nothing owed", (string)null, (string)null, (string)null);
            Assert.AreEqual(none, Berth(List(false, Berthed("#1", NoArrears), Berthed("#2", NoArrears)), List(false, Rent)), "two ships lie at berths");
            Assert.AreEqual(none, Berth(one, List(false, Rent, Rent)), "two berths are paid for");
            Assert.AreEqual(none, Berth(one, List(true, Rent)), "there can be more debts");
            Assert.AreEqual(none, Berth(List(true, Berthed("#1", NoArrears)), List(false, Rent)), "there can be more ships");
            Assert.AreEqual(none, Berth(one, null), "the debts are not read");
            Assert.AreEqual(none, Berth(List(false, Berthed("#1", NoArrears, "under_way"), Berthed("#2", NoArrears)), List(false, Rent)), "the rent is that of the other one");
            Assert.AreEqual(("owed 15 cr", (string)null, (string)null, "Pay"), Berth(List(false, Berthed("#1", owed, "under_way")), List(false)));
            Assert.AreEqual(("not told to you", (string)null, (string)null, (string)null), Berth(List(false, Berthed("#1", "null")), List(false, Rent)));
            Assert.AreEqual(("unknown", (string)null, (string)null, (string)null), Berth(List(false, Berthed("#1", @"{""total_minor"":null}", "under_way")), List(false, Rent)));
        }

        [Test]
        public void TheLinksLeadOn_OverTheDossier() => With("ship-berth-owed", rig =>
        {
            StringAssert.Contains("There is no 78 t of reaction mass for sale at Ceres Freeport.", rig.Words);
            UnityEngine.UI.Button Link(string words) => rig.Window.Into.GetComponentsInChildren<UnityEngine.UI.Button>().Single(one => one.name == TacSimPagePen.LinkName && one.GetComponentInChildren<UnityEngine.UI.Text>().text == words);
            Link("Pay").onClick.Invoke();
            Assert.AreEqual((true, TradeTerminalTab.Money, true), (rig.Hud.IsTradePanelOpen, rig.Hud.ActiveTradeTab, rig.Window.IsOpen));
            rig.Hud.CloseTradeTerminal();
            Link(TacSimShipRows.OpenPlan).onClick.Invoke();
            Assert.AreEqual((TradeTerminalTab.Sailing, TacSimSailingPage.Plan), (rig.Hud.ActiveTradeTab, rig.Hud.Sailing.Page));
            CollectionAssert.IsEmpty(rig.Sent.Where(line => line.StartsWith("+")));
        });

        // ---- The posture ------------------------------------------------------------------------------------------------------

        private static string Segment(string posture) => $"{TacSimPostureCard.SegmentsName}_{posture}";
        private static UnityEngine.UI.Button SegmentOf(DossierShipRig rig, string posture) => rig.Window.Into.GetComponentsInChildren<UnityEngine.UI.Button>().Single(one => one.name == Segment(posture));

        [Test]
        public void AnOrderGoesOutOnOnePress_AndOnce_AndTheOneInForceNot() => With("trade-posture", rig =>
        {
            ScreenStage.AMoment();
            rig.Stage.PressNamed(Segment("guard"));
            CollectionAssert.IsEmpty(rig.Sent, "it is in force");
            ScreenStage.AMoment();
            SegmentOf(rig, "hold").onClick.Invoke();
            CollectionAssert.AreEqual(new[] { "+ship/posture hold" }, rig.Sent);
            StringAssert.Contains("Sent. The ship has not answered yet.", rig.Words);
            Assert.IsFalse(SegmentOf(rig, "return").interactable);
            rig.Settle();
            ScreenStage.AMoment();
            rig.Stage.PressNamed(Segment("return"));
            CollectionAssert.AreEqual(new[] { "+ship/posture hold", "+ship/posture return" }, rig.Sent);
        });

        [Test]
        public void WhileNothingCanBeOrdered_TheServerSaysWhy_AndTheOneInForceStaysMarked() => With("trade-captives", rig =>
        {
            StringAssert.Contains("Set the Salt Moth's from aboard her.", rig.Words);
            Assert.IsFalse(SegmentOf(rig, "hold").interactable);
            SegmentOf(rig, "hold").onClick.Invoke();
            CollectionAssert.IsEmpty(rig.Sent);
        });

        [TestCase("null", "The posture is not told to you.")]
        [TestCase(null, "The posture is unknown.")]
        public void APostureThatNobodyTold_IsNotGuessed(string posture, string says) => With("trade-posture", rig => StringAssert.Contains(says, rig.Words), stage =>
        {
            if (posture == null) RowOf(stage).AsObject().Remove("posture");
            else RowOf(stage)["posture"] = JsonNode.Null;
        });

        [Test]
        public void AnOldListOfTheShipsOrdersNoPosture() => With("trade-posture", rig =>
        {
            rig.Stage.Server.Refusal = "Too many requests.";
            rig.Changes("port.fleet/hulls");
            rig.Settle();
            StringAssert.Contains("This may be out of date. Too many requests.", rig.Words);
            Assert.IsFalse(rig.Window.Into.GetComponentsInChildren<UnityEngine.UI.Button>().Any(one => one.name.StartsWith(TacSimPostureCard.SegmentsName) && one.interactable));
        });

        // ---- Who is held ------------------------------------------------------------------------------------------------------

        private static string[] Shown(DossierShipRig rig) => rig.Page.Held.List.Table.Shown.ToArray();

        [Test]
        public void FourOnTwoShips_HaveAHeadForEach_WhicheverShipIsPicked() => With("trade-captives", rig =>
        {
            StringAssert.Contains("HELD ABOARD · 4", rig.Words);
            var shown = Shown(rig);
            Assert.AreEqual(6, shown.Length);
            StringAssert.StartsWith("Red Moth", shown[0]);
            StringAssert.StartsWith("Birch | fit · held aboard the Red Moth for 5 min (2.0 game hours)", shown[1]);
            StringAssert.Contains("Yara has no way off this ground; hand them over at a port.", shown[2]);
            StringAssert.StartsWith("Salt Moth", shown[3]);
            StringAssert.StartsWith("Ash | ", shown[4]);
            StringAssert.StartsWith("Cedar | ", shown[5]);
            Assert.IsFalse(rig.Reads("release:#898").IsOn);
            rig.GoesAtTheSecondPress("release:#893", "releases Birch, who stays aboard the Red Moth as a passenger.", "+ship/release #893", "Confirm release");
        });

        [Test]
        public void AnOldListOfTheHeldReleasesNobody() => With("coop-charter", rig =>
        {
            rig.Stage.Server.Refusal = "Too many requests.";
            rig.Changes("port.fleet/captives");
            rig.Settle();
            StringAssert.Contains("This may be out of date. Too many requests.", rig.Words);
            Assert.IsFalse(rig.Reads("release:#892").IsOn);
            CollectionAssert.IsEmpty(rig.Press("release:#892"));
        });

        [Test]
        public void OnOneShipThereIsNoHead_AndAPortIsNamed() => With("coop-charter", rig =>
        {
            Assert.AreEqual(2, Shown(rig).Length);
            StringAssert.StartsWith("Cedar | injured · held aboard the Salt Moth for 3 h 00 min (3.0 game days)", Shown(rig)[1]);
            rig.GoesAtTheSecondPress("release:#892", "releases Ash to the arrivals of Ceres Freeport.", "+ship/release #892", "Confirm release");
        });

        [Test]
        public void NobodyIsReleasedWithoutKnowingWhereTo()
        {
            var row = RecordedPortServer.Sample("port_fleet_captives.json")["captives"]["rows"][0].Clone();
            TacSimAct Act() => TacSimHeldCard.RowOf(row, null, 0).Acts[0];
            Assert.AreEqual(("+ship/release #892", "releases Ash to the arrivals of Stickney Yards.", TacSimKitKind.Destructive), (Act().Command, Act().Names, Act().Kind));
            StringAssert.EndsWith("for an unknown time", TacSimHeldCard.RowOf(row, null, 0).Cells[0].Second);
            long since = row.Long("since_ic");
            StringAssert.EndsWith("for 5 min (2.0 game hours)", TacSimHeldCard.RowOf(row, since, 7_200).Cells[0].Second);
            row["released_to"] = JsonNode.Null;
            Assert.AreEqual((false, "The server did not say where it leaves them."), (Act().IsOn, Act().Reason));
            row.AsObject().Remove("person_id");
            Assert.AreEqual((false, "The server did not say which one it is."), (Act().IsOn, Act().Reason));
        }

        /// <summary>Nobody confirms what they could not read: the sentence of the last one of a long list comes into it.</summary>
        [Test]
        public void TheSentenceOfTheLastCaptive_ComesIntoView() => With("trade-captives", rig =>
        {
            var list = rig.Page.Held.List;
            list.Show("release:#950");
            float was = list.Down;
            Assert.Greater(was, 0f);
            CollectionAssert.IsEmpty(rig.Press("release:#950"));
            Assert.Greater(list.Down, was);
        }, stage =>
        {
            var rows = stage.Server.Frames["port.fleet"]["captives"]["rows"];
            for (int i = 931; i <= 950; i++)
            {
                var one = rows[0].Clone();
                one["person_id"] = JsonNode.FromString($"#{i}");
                rows.Add(one);
            }
        });

        [Test]
        public void TwoPeopleOfOneNameAreToldApart()
        {
            JsonNode Person(string id) => JsonNode.Parse($@"{{""person_id"":""{id}"",""person_name"":""Ash"",""condition"":""fit"",""carrier_id"":""#1"",""carrier_name"":""Salt Moth"",""since_ic"":0,""can_release"":true,""released_to"":{{""kind"":""port"",""port_name"":""Ceres Freeport""}}}}");
            var rows = TacSimHeldCard.RowsOf(new List<JsonNode> { Person("#8"), Person("#9") }, 60, 0d);
            CollectionAssert.AreEqual(new[] { "Ash #8", "Ash #9" }, rows.Select(row => row.Cells[0].Words));
            Assert.AreEqual(("+ship/release #9", "releases Ash #9 to the arrivals of Ceres Freeport."), (rows[1].Acts[0].Command, rows[1].Acts[0].Names));
        }

        [Test]
        public void TheEndOfTheSentenceIsAskedForAgain_WhenTheShipDocks() => With("trade-captives", rig =>
        {
            rig.Press("release:#893");
            Set(rig.Fleet["captives"]["rows"].AsArray().First(row => row.Str("person_id") == "#893")["released_to"], @"{""kind"":""port"",""port_name"":""Ceres Freeport""}");
            rig.Changes("port.fleet/hulls");
            rig.Settle();
            Assert.AreNotEqual(TacSimKitState.Armed, rig.ButtonOf("release:#893").State, "the first press was about another end");
            rig.Press("release:#893");
            StringAssert.Contains("releases Birch to the arrivals of Ceres Freeport.", rig.Words);
        });

        [TestCase(@"{""kind"":""captured""}", "You are held yourself, so this is not told to you.")]
        [TestCase(@"{""kind"":""pickup""}", "You are waiting for your pickup, so this is not told to you.")]
        [TestCase(@"{""kind"":""stranded""}", "This is not told to you now.")]
        [TestCase("null", "This is not told to you now.")]
        public void WhoIsToldNothing_IsNeverToldThatNobodyIsHeld(string hold, string says) => With("coop-charter", rig =>
        {
            StringAssert.Contains(says, rig.Words);
            StringAssert.DoesNotContain(TacSimHeldCard.Nobody, rig.Words);
        }, stage =>
        {
            stage.Server.Frames["port.fleet"]["captives"] = JsonNode.Null;
            stage.Server.Frames["port.fleet"]["crew_status"]["hold"] = JsonNode.Parse(hold);
        });

        [Test]
        public void AListThatCannotBeReadWhole_SaysThatThereCanBeMore() => With("coop-charter", rig =>
        {
            StringAssert.Contains("A record cannot be read, so there can be more.", rig.Words);
            StringAssert.DoesNotContain(TacSimHeldCard.Nobody, rig.Words);
        }, stage => stage.Server.Frames["port.fleet"]["captives"] = JsonNode.Parse(@"{""rows"":[],""total"":0,""truncated"":false,""record_unreadable"":true}"));

        // ---- The whole page ---------------------------------------------------------------------------------------------------

        /// <summary>At the smallest window: nothing of the left column reaches under its foot, and the foot ends at the edge of the page.</summary>
        [Test]
        public void TheFootHasItsRoom_InEveryPicture([ValueSource(typeof(DossierShipRig), nameof(Ships))] string id) => With(id, rig =>
        {
            var view = rig.Page.View;
            float end = -view.anchoredPosition.y + view.sizeDelta.y;
            Assert.LessOrEqual(end, rig.Window.Size.y);
            if (rig.ButtonOf(TacSimShipRows.ReleaseId) is { } button) Assert.GreaterOrEqual(-button.Root.anchoredPosition.y, end);
            Assert.Greater(view.sizeDelta.y, 200f, "what is over the foot can be read");
        }, plays: true);

        [Test]
        public void NothingIsAmber_AndNoWordIsAgainstTheRules([ValueSource(typeof(DossierShipRig), nameof(Ships))] string id) => With(id, rig =>
        {
            string says = rig.Words;
            foreach (string ofTheServer in new[] { rig.Row?.Str("set_posture_blocked_text", null) }) if (!string.IsNullOrEmpty(ofTheServer)) says = says.Replace(ofTheServer, string.Empty);
            WorksOrdersStage.KeepsTheRules(says);
            Assert.IsFalse(Regex.IsMatch(says, @"recommended|forecast|runs on|earns most", RegexOptions.IgnoreCase), says);
            CollectionAssert.IsEmpty(rig.Window.Frame.Root.GetComponentsInChildren<TacSimKitTouch>().Where(one => one.On?.Kind == TacSimKitKind.Quest || one.On?.Kind == TacSimKitKind.Way));
        }, plays: true);
    }
}
