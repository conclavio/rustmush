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
    /// <summary>The cargo window against the recorded server: its states, its moves, and its ways to other windows.</summary>
    [TestFixture]
    internal sealed class TacSimCargoWindowTests
    {
        private static readonly List<string> Sent = new List<string>();
        private static readonly string[] All = ScreenPictures.All.Where(one => one.Id.StartsWith("cargo-")).Select(one => one.Id).ToArray();

        /// <summary>A picture of the window, as a stage that can be played on.</summary>
        private static void With(string id, Action<ScreenStage> check, Action<ScreenStage> more = null, bool plays = true)
        {
            var picture = ScreenPictures.All.Single(one => one.Id == id);
            using var stage = new ScreenStage(new ScreenPicture { Id = id, Room = picture.Room, At = picture.At, Words = picture.Words, Before = stage => { picture.Before?.Invoke(stage); more?.Invoke(stage); } });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var go in plays ? picture.Go : picture.Go.Take(1))
            {
                go(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            Frame(stage);
            Sent.Clear();
            stage.Game.OnCommandDispatched += Sent.Add;
            check(stage);
        }

        private static void Frame(ScreenStage stage)
        {
            ((RectTransform)stage.Hud.Cargo.Frame.Root.transform.parent).sizeDelta = new Vector2(1600f, 900f);
            typeof(TacSimHudController).GetMethod("LateUpdate", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(stage.Hud, null);
        }

        private static TacSimCargoWindow Window(ScreenStage stage) => stage.Hud.Cargo;
        private static JsonNode Trade(ScreenStage stage) => stage.Server.Frames["port.trade"];

        private static string Row(ScreenStage stage, string key)
        {
            foreach (var table in new[] { Window(stage).List.Table, Window(stage).Locker.List.Table })
                for (int i = 0; i < table.Standing.Count; i++)
                    if (table.Standing[i].Key == key) return table.Shown[i];
            return null;
        }

        private static (string Says, bool IsOn) Reads(ScreenStage stage, string id) => Window(stage).ButtonOf(id) is { } button ? (button.Says, button.Button.interactable) : (null, false);

        private static void Press(ScreenStage stage, string id)
        {
            SaleRig.AMoment();
            Window(stage).ButtonOf(id).Button.onClick.Invoke();
        }

        private static List<string> Moves => Sent.Where(line => line.StartsWith("@inv/move")).ToList();

        private static void Changes(ScreenStage stage)
        {
            stage.Server.Change("port.trade/ship");
            stage.Server.Change("port.trade/locker");
            stage.Pass(ScreenStage.SettleMs);
        }

        // ---- The states ---------------------------------------------------------------------------------------

        private const string Ways = "Refresh|Fuel and stores|Sell in the Exchange";

        [TestCase("cargo-charter", FullHoldFeed.StaysAboard, false, false, Ways)]
        [TestCase("cargo-own", null, true, true, Ways)]
        [TestCase("cargo-charter-locker", FullHoldFeed.StaysAboard, false, true, Ways)]
        [TestCase("cargo-aboard", "You are aboard: goods are moved and sold from the port.", false, false, "Refresh|Step ashore")]
        [TestCase("cargo-under-way", "Under way: the hold can be read, and nothing can be moved or sold until the ship is docked.", false, false, "Refresh")]
        [TestCase("cargo-stopped", "The ship is at no port: the hold can be read, and nothing can be moved or sold until the ship is docked.", false, false, "Refresh")]
        [TestCase("cargo-cleared", "The Salt Moth is cleared to sail, so its hold is closed.", false, false, Ways)]
        [TestCase("cargo-pilot", "You may fly the Salt Moth, but not trade from its hold.", false, false, Ways)]
        [TestCase("cargo-no-ship", "You have no ship here.", false, false, Ways)]
        public void EachStateHasItsLine_ItsMovesAndItsFoot(string id, string line, bool goesIn, bool goesOut, string foot) => With(id, stage =>
        {
            if (line != null) StringAssert.Contains(line, Window(stage).Words);
            string words = Window(stage).Words;
            Assert.AreEqual((goesIn, goesOut), (words.Contains("Into the locker"), words.Contains("Into the hold") || words.Contains("Confirm")));
            Assert.AreEqual(foot, string.Join("|", Window(stage).FootButtons));
        });

        /// <summary>The server says under way only of a ship on a passage. The head and the line over the list say the same.</summary>
        [TestCase("elsewhere", "STOPPED, AT NO PORT AND ON NO PASSAGE")]
        [TestCase("free_flight", "IN FREE FLIGHT")]
        public void AShipAtNoPortAndOnNoPassageIsNotCalledUnderWay(string berth, string head) => With("cargo-stopped", stage =>
        {
            StringAssert.Contains(head, Window(stage).Words);
            StringAssert.Contains("The ship is at no port:", Window(stage).Words);
            StringAssert.DoesNotContain("nder way", Window(stage).Words);
        }, stage => Trade(stage)["ship"]["berth_state"] = JsonNode.FromString(berth));

        private static void Reconnects(ScreenStage stage)
        {
            stage.SetConnection(MushWsConnectionState.Reconnecting, 5.0);
            Window(stage).Desk.Tick();
            Window(stage).Redraw();
        }

        /// <summary>Over the list of the hold, or where that does not stand, over what does.</summary>
        [Test]
        public void ALostConnectionIsSaidOnce_AlsoWithoutAShipAndWithoutAHold()
        {
            void IsSaid(ScreenStage stage)
            {
                StringAssert.DoesNotContain("Nothing can be sent now.", Window(stage).Words);
                Reconnects(stage);
                Assert.AreEqual(1, Regex.Matches(Window(stage).Words, "Reconnecting. Nothing can be sent now.").Count);
                Assert.IsFalse(Reads(stage, TacSimCargoWindow.RefreshId).IsOn);
            }
            With("cargo-own", IsSaid, plays: false);
            With("cargo-no-ship", IsSaid);
            With("cargo-own", IsSaid, stage => Trade(stage)["ship"]["stowage"] = JsonNode.Null, plays: false);
            With("cargo-no-ship", IsSaid, stage => Trade(stage)["locker"]["open"] = JsonNode.FromBool(false));
        }

        [Test]
        public void WithoutTheListOfTheHoldAnOldAnswerSaysThatItIsOld() => With("cargo-own", stage =>
        {
            stage.Server.Refusal = "Too many requests. Wait a moment.";
            Changes(stage);
            StringAssert.Contains("This may be out of date. Too many requests. Wait a moment.", Window(stage).Words);
        }, stage => Trade(stage)["ship"]["stowage"] = JsonNode.Null, plays: false);

        private static void IsAt(ScreenStage stage, string port, string name)
        {
            Trade(stage)["ship"]["port"] = JsonNode.FromString(port);
            Trade(stage)["ship"]["port_name"] = JsonNode.FromString(name);
        }

        [Test]
        public void WithTheShipAtAnotherPortBothListsAreRead_AndNothingMoves() => With("cargo-own", stage =>
        {
            StringAssert.Contains("The Salt Moth lies at Stickney Yards. Nothing moves between its hold and this locker.", Window(stage).Words);
            StringAssert.DoesNotContain("Into the", Window(stage).Words);
            Assert.IsNotNull(Row(stage, "CargoLocker_carbon_ore"));
            Assert.AreEqual(Ways, string.Join("|", Window(stage).FootButtons));
        }, stage => IsAt(stage, "stickney_port", "Stickney Yards"), plays: false);

        [Test]
        public void AShipThatIsForSaleIsClosed_AndOtherListingsCloseNothing()
        {
            void Lists(ScreenStage stage, string hull, bool open) => stage.Server.Frames["port.finance"]["my_listings"]["rows"].Add(JsonNode.Parse($@"{{""id"":91,""side"":""ask"",""is_open"":{(open ? "true" : "false")},""is_personal"":true,""object_id"":""{hull}"",""quantity"":1,""venue"":""ceres""}}"));
            With("cargo-own", stage =>
            {
                StringAssert.Contains("The Salt Moth is for sale, so its hold is closed until the sale is over or withdrawn.", Window(stage).Words);
                StringAssert.DoesNotContain("Into the", Window(stage).Words);
                Assert.IsNotNull(Row(stage, "CargoLocker_carbon_ore"));
            }, stage => Lists(stage, "#412", true), plays: false);
            foreach (var (hull, open) in new[] { ("#413", true), ("#412", false) })
                With("cargo-own", stage => StringAssert.Contains("Into the locker", Window(stage).Words), stage => Lists(stage, hull, open), plays: false);
        }

        [Test]
        public void OnAPadThereIsNoMarketAndNoWayAshore() => With("cargo-aboard", stage =>
        {
            var bridge = stage.Parts["rooms"]["bridge"].Clone();
            bridge["ambient"]["tacsim"].MergeObjectDelta(JsonNode.Parse(@"{""port"":""ahuna_port"",""settled_pad"":true}"));
            stage.Tell("room", bridge);
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.Contains("Goods are moved and sold only in a port.", Window(stage).Words);
            Assert.AreEqual("Refresh", string.Join("|", Window(stage).FootButtons));
        }, stage =>
        {
            Trade(stage)["aboard_docked_port"] = JsonNode.Null;
            Trade(stage)["ship"]["berth_state"] = JsonNode.FromString("settled");
        });

        [Test]
        public void WhatIsNotToldIsUnknown_AndNeverEmpty()
        {
            With("cargo-own", stage =>
            {
                StringAssert.Contains("What is in the hold of the Salt Moth is not known.", Window(stage).Words);
                CollectionAssert.AreEqual(new[] { "Hold unknown", "Volume unknown", "Tank unknown", "Stores unknown" }, Window(stage).Meters.Select(meter => meter.Says));
                Assert.IsNotNull(Row(stage, "CargoLocker_carbon_ore"), "the locker is read all the same");
                StringAssert.DoesNotContain("empty.", Window(stage).Words);
            }, stage => Trade(stage)["ship"]["stowage"] = JsonNode.Null, plays: false);
            With("cargo-own", stage =>
            {
                StringAssert.Contains(TacSimTradeAndShipState.LockerUnreadText, Window(stage).Words);
                Assert.AreEqual(("Mass unknown", "Volume unknown"), (Window(stage).Locker.Mass.Says, Window(stage).Locker.Volume.Says));
                StringAssert.DoesNotContain("Open a locker", Window(stage).Words);
                StringAssert.DoesNotContain("Into the locker", Window(stage).Words);
            }, stage => Trade(stage)["locker"] = JsonNode.Null, plays: false);
        }

        [Test]
        public void BeforeTheFirstAnswerThereIsOneListOverAll_AndNoAnswerHasAWayToAskAgain()
        {
            With("cargo-own", stage =>
            {
                StringAssert.Contains("Loading...", Window(stage).Words);
                Assert.IsFalse(Window(stage).Locker.Block.Root.gameObject.activeSelf);
                stage.Pass(12_000);
                StringAssert.Contains("No answer from the game.", Window(stage).Words);
                StringAssert.Contains(TacSimKitList.TryAgain, Window(stage).Words);
                StringAssert.DoesNotContain("You have no ship", Window(stage).Words);
            }, stage => stage.Server.Silent = true, plays: false);
        }

        [Test]
        public void WhileTheLastAnswerCouldNotBeReadNothingIsSent() => With("cargo-own", stage =>
        {
            Assert.IsTrue(Reads(stage, "cargo:in:metals").IsOn);
            stage.Server.Refusal = "Too many requests. Wait a moment.";
            Changes(stage);
            StringAssert.Contains("Too many requests. Wait a moment.", Window(stage).Words);
            foreach (string id in new[] { "cargo:in:metals", "cargo:in:metals:all", "cargo:out:carbon_ore", TacSimCargoRows.AllIn, TacSimCargoRows.AllOut }) Assert.IsFalse(Reads(stage, id).IsOn, id);
            Assert.IsNotNull(Row(stage, "CargoHold_metals"), "the old rows stay");
        });

        // ---- Nothing is sold, and nothing is praised ----------------------------------------------------------

        [TestCaseSource(nameof(All))]
        public void ItSellsNothing_AndSaysNothingOfWorth(string id) => With(id, stage =>
        {
            foreach (string word in new[] { "SELL", "worth", "best", "bids?:", "profit", "gain", "she", "her", "he" })
                Assert.IsFalse(Regex.IsMatch(Window(stage).Words, $@"\b{word}\b"), word);
            foreach (var button in Window(stage).Frame.Root.GetComponentsInChildren<Button>().Where(one => one.interactable && one.name != TacSimWindowFrame.CloseName).ToList())
            {
                if (button == null || !button.isActiveAndEnabled) continue;
                SaleRig.AMoment();
                button.onClick.Invoke();
                SaleRig.AMoment();
                if (button != null && button.interactable) button.onClick.Invoke();
            }
            CollectionAssert.IsEmpty(Sent.Where(line => line.Contains("+market/")));
        });

        [TestCaseSource(nameof(All))]
        public void NothingInItIsAmber(string id) => With(id, stage =>
        {
            foreach (var graphic in Window(stage).Frame.Root.GetComponentsInChildren<Graphic>())
                Assert.AreNotEqual(TacSimPalette.Amber, graphic.color, graphic.name);
        });

        // ---- The moves ----------------------------------------------------------------------------------------

        [Test]
        public void OnePressMovesAnAmount_AndTheBoxBeginsWithWhatFits() => With("cargo-own", stage =>
        {
            StringAssert.EndsWith("Into the locker | What fits, 3 t", Row(stage, "CargoHold_metals"));
            Assert.AreEqual(3, Amount(stage, "CargoHold_metals"));
            Window(stage).SetAmount("cargo:in:metals", 2);
            Assert.AreEqual(("What fits, 3 t", true), Reads(stage, "cargo:in:metals:all"), "the second button does not follow the amount");
            Press(stage, "cargo:in:metals");
            CollectionAssert.AreEqual(new[] { "@inv/move 167/metals:2=77" }, Moves);
            Assert.AreEqual(("Sent", false), Reads(stage, "cargo:in:metals"));
            Assert.IsFalse(Reads(stage, "cargo:out:carbon_ore").IsOn, "the server takes one act at a time");
            Press(stage, "cargo:in:metal_ore");
            Assert.AreEqual(1, Moves.Count);
        }, plays: false);

        private static int Amount(ScreenStage stage, string key) => int.Parse(((TacSimMoveAmount)(Window(stage).List.Table.PartOf(key) ?? Window(stage).Locker.List.Table.PartOf(key))).Box.Says);

        [Test]
        public void TheSecondButtonMovesAllThatFits() => With("cargo-own", stage =>
        {
            Press(stage, "cargo:out:provisions:all");
            CollectionAssert.AreEqual(new[] { "@inv/move 77/provisions:30=167" }, Moves, "the stores have room for 30 of 120");
        }, plays: false);

        [Test]
        public void AnAmountOverWhatFitsIsOffWithTheRoom_AndCanBeTyped() => With("cargo-own", stage =>
        {
            StringAssert.Contains(" | Into the locker | What fits, 3 t | Room for 3 t", Row(stage, "CargoHold_volatiles"));
            Assert.IsFalse(Reads(stage, "cargo:in:volatiles").IsOn);
            var box = ((TacSimMoveAmount)Window(stage).List.Table.PartOf("CargoHold_volatiles")).Box;
            box.Box.Number.onClick.Invoke();
            box.Input.text = "2";
            Assert.IsTrue(Reads(stage, "cargo:in:volatiles").IsOn, "with each key");
            Assert.IsTrue(box.IsTyping);
            StringAssert.DoesNotContain("Room for", Row(stage, "CargoHold_volatiles"));
            box.Input.text = "900";
            box.Input.onEndEdit.Invoke(box.Input.text);
            Assert.AreEqual(30, Amount(stage, "CargoHold_volatiles"), "no more than may move");
        });

        [Test]
        public void WhenAMoveIsDoneTheAmountBeginsAnew() => With("cargo-own", stage =>
        {
            Window(stage).SetAmount("cargo:in:metal_ore", 1);
            Press(stage, "cargo:in:metal_ore");
            FullHoldFeed.Load(Trade(stage), 100, FullHoldFeed.Held("metal_ore", 17, 0, source: "mined"));
            Trade(stage)["locker"]["mass_kg"] = JsonNode.FromLong(17_500);
            Changes(stage);
            Assert.IsFalse(Window(stage).Queue.IsInFlight);
            Assert.AreEqual(2, Amount(stage, "CargoHold_metal_ore"), "what fits now");
            Assert.IsTrue(Reads(stage, "cargo:in:metal_ore").IsOn);
        }, plays: false);

        [Test]
        public void AllThatFitsGoesOutOneAfterAnother_AndStopsWithTheWindow() => With("cargo-own", stage =>
        {
            Assert.AreEqual(("All that fits, 10.1 t", true), Reads(stage, TacSimCargoRows.AllOut));
            StringAssert.Contains("in the order of this list", Window(stage).Words);
            Press(stage, TacSimCargoRows.AllOut);
            CollectionAssert.AreEqual(new[] { "@inv/move 77/carbon_ore:10=167" }, Moves);
            StringAssert.Contains("Goods are being moved. When this window closes, what has not gone out yet stays where it is.", Window(stage).Words);
            StringAssert.DoesNotContain("A run of trades", Window(stage).Words);
            Window(stage).SetOpen(false);
            Assert.IsFalse(Window(stage).Queue.IsInFlight);
            StringAssert.Contains("The window closed. 1 of 2 went out. Not sent: @inv/move 77/provisions:30=167.", string.Join("\n", stage.Hud.GetRecentCommsLogLines()));
        }, plays: false);

        [Test]
        public void OnACharterTheWayAboardTakesTwoPresses_AlsoForAll()
        {
            With("cargo-charter-locker", stage =>
            {
                CollectionAssert.IsEmpty(Moves);
                StringAssert.Contains("Press again to send: 5 t of metal concentrate go into the hold of the Salt Moth. On a charter they stay there until they are sold, and the Co-op takes its share.", Row(stage, "CargoLocker_metals_acts"));
                Press(stage, "cargo:out:metals");
                CollectionAssert.AreEqual(new[] { "@inv/move 77/metals:5=167" }, Moves);
            });
            With("cargo-charter-locker", stage =>
            {
                Press(stage, "cargo:out:propellant");
                StringAssert.Contains("8 t of reaction mass go into the Salt Moth. On a charter they stay aboard.", Window(stage).Words);
                Press(stage, TacSimCargoRows.AllOut);
                StringAssert.Contains("Press again to send: 5 t of goods go into the hold of the Salt Moth. On a charter they stay there until they are sold, and the Co-op takes its share. 8 t of reaction mass go into the Salt Moth. On a charter they stay aboard.", Window(stage).Words);
                CollectionAssert.IsEmpty(Moves);
                Press(stage, TacSimCargoRows.AllOut);
                CollectionAssert.AreEqual(new[] { "@inv/move 77/metals:5=167" }, Moves);
            }, plays: false);
        }

        /// <summary>Else the mouse that pressed its right end lies beside it for the second press.</summary>
        [Test]
        public void TheButtonForAllKeepsItsPlaceForTheSecondPress() => With("cargo-charter-locker", stage =>
        {
            (float, float) Place() => (Window(stage).Locker.All.Root.anchoredPosition.x, ((RectTransform)Window(stage).Locker.All.Button.transform).sizeDelta.x);
            var before = Place();
            Press(stage, TacSimCargoRows.AllOut);
            Assert.AreEqual(TacSimKitState.Armed, Window(stage).Locker.All.State);
            Assert.AreEqual(before, Place());
            Assert.Greater(before.Item2, 0f);
        }, plays: false);

        [Test]
        public void AllOfSuppliesAloneSaysNothingOfTheHoldOrOfASale() => With("cargo-charter-locker", stage =>
        {
            Press(stage, TacSimCargoRows.AllOut);
            StringAssert.Contains("Press again to send: 8 t of reaction mass go into the Salt Moth. On a charter they stay aboard.", Window(stage).Words);
            StringAssert.DoesNotContain("until they are sold", Window(stage).Words);
        }, stage => Trade(stage)["locker"]["items"].AsArray().RemoveAt(0), plays: false);

        private static void Refuses(ScreenStage stage, string says)
        {
            stage.Tell("sys", JsonNode.Parse($@"[{{""text"":""{says}"",""tag"":""error""}}]"));
            stage.Pass(ScreenStage.SettleMs);
        }

        /// <summary>The server looks for the room after it took the line, so the hold can have been read anew by then, without a change.</summary>
        [Test]
        public void ARefusalAfterTheHoldWasReadAgainStandsUnderItsRowToo() => With("cargo-own", stage =>
        {
            Press(stage, "cargo:in:metals");
            Changes(stage);
            Changes(stage);
            Assert.IsTrue(Window(stage).Queue.IsInFlight);
            Assert.IsFalse(Window(stage).Desk.IsOut("cargo:in:metals"), "the desk has its answer");
            Refuses(stage, "The stores have no room for that.");
            Assert.IsFalse(Window(stage).Queue.IsInFlight);
            StringAssert.EndsWith(" | The stores have no room for that.", Row(stage, "CargoHold_metals"));
            Assert.IsTrue(Reads(stage, "cargo:in:metals").IsOn);
        }, plays: false);

        [Test]
        public void ARefusalOfTheSecondLineEndsTheRunAndIsShown() => With("cargo-own", stage =>
        {
            Press(stage, TacSimCargoRows.AllOut);
            var items = Trade(stage)["locker"]["items"].AsArray();
            items.RemoveAt(0);
            FullHoldFeed.Load(Trade(stage), 100, FullHoldFeed.Held("carbon_ore", 10, null, source: "mined"), FullHoldFeed.Held("metals", 7, 20_000, loose: 4));
            Changes(stage);
            CollectionAssert.AreEqual(new[] { "@inv/move 77/carbon_ore:10=167", "@inv/move 77/provisions:30=167" }, Moves);
            Changes(stage);
            Refuses(stage, "The stores have no room for that.");
            Assert.IsFalse(Window(stage).Queue.IsInFlight);
            StringAssert.Contains("The stores have no room for that.", Window(stage).Words);
            Assert.IsTrue(Reads(stage, "cargo:in:metals").IsOn);
        }, plays: false);

        /// <summary>The hold of a Dray takes no ore, and the server says so (`accepts`). The good behind it goes all the same.</summary>
        [Test]
        public void WhatTheShipHasNoPlaceForIsOffWithTheReason_AndIsNotInAllThatFits() => With("cargo-no-place", stage =>
        {
            StringAssert.Contains("This ship has no place for it", Row(stage, "CargoLocker_carbon_ore_acts"));
            Assert.IsFalse(Reads(stage, "cargo:out:carbon_ore").IsOn || Reads(stage, "cargo:out:carbon_ore:all").IsOn);
            Assert.AreEqual(("All that fits, 5 t", true), Reads(stage, TacSimCargoRows.AllOut));
            StringAssert.DoesNotContain("in the order of this list", Window(stage).Words, "its place in the list changes nothing");
            Press(stage, TacSimCargoRows.AllOut);
            CollectionAssert.AreEqual(new[] { "@inv/move 77/metals:5=167" }, Moves);
        });

        [Test]
        public void AServerThatDoesNotSayWhatTheShipTakesAnswersByItself() => With("cargo-no-place",
            stage => Assert.IsTrue(Reads(stage, "cargo:out:carbon_ore").IsOn), stage => Trade(stage)["ship"]["stowage"]["accepts"] = JsonNode.Null);

        [Test]
        public void AnAmountLivesAsLongAsTheWindowAndTheLocker() => With("cargo-own", stage =>
        {
            Window(stage).SetAmount("cargo:in:metal_ore", 1);
            Changes(stage);
            Assert.AreEqual(1, Amount(stage, "CargoHold_metal_ore"), "the same stores, read again");
            Window(stage).SetOpen(false);
            Window(stage).SetOpen(true);
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(3, Amount(stage, "CargoHold_metal_ore"));
            Window(stage).SetAmount("cargo:in:metal_ore", 1);
            Trade(stage)["locker"]["vault_id"] = JsonNode.FromLong(99);
            Changes(stage);
            Assert.AreEqual(3, Amount(stage, "CargoHold_metal_ore"), "another locker");
            Window(stage).SetAmount("cargo:in:metal_ore", 1);
            Trade(stage)["ship"]["stowage"]["vault_id"] = JsonNode.FromLong(168);
            Changes(stage);
            Assert.AreEqual(3, Amount(stage, "CargoHold_metal_ore"), "another hold");
        }, plays: false);

        [Test]
        public void ARefusalStandsUnderItsRow_AndEndsTheRun() => With("cargo-own", stage =>
        {
            Press(stage, TacSimCargoRows.AllOut);
            Assert.IsTrue(Window(stage).Queue.IsInFlight);
            stage.Tell("sys", JsonNode.Parse(@"[{""text"":""The locker is sealed."",""tag"":""error""}]"));
            stage.Pass(ScreenStage.SettleMs);
            Assert.IsFalse(Window(stage).Queue.IsInFlight);
            StringAssert.Contains("The locker is sealed.", Window(stage).Words);
            Press(stage, "cargo:in:metals");
            StringAssert.DoesNotContain("The locker is sealed.", Window(stage).Words);
            stage.Tell("sys", JsonNode.Parse(@"[{""text"":""No, not now."",""tag"":""error""}]"));
            stage.Pass(ScreenStage.SettleMs);
            StringAssert.EndsWith(" | No, not now.", Row(stage, "CargoHold_metals"));
        }, plays: false);

        // ---- What a row says ----------------------------------------------------------------------------------

        [Test]
        public void WhatCannotMoveSaysWhy_OnlyWhereOneThingExplainsAllOfIt()
        {
            With("cargo-own", stage =>
            {
                StringAssert.Contains(" | 3 t of it are held for the job | ", Row(stage, "CargoHold_metals"));
                StringAssert.Contains("yard fittings, crated | 14 t | 32.2 m³ | 510 cr a tonne | bought | 5 t going out | ", Row(stage, "CargoHold_industrial_parts"));
                Assert.AreEqual("structural alloy stock | 6 t | 1.8 m³ | 6 t held by a listing", Row(stage, "CargoLocker_structural_alloys"));
                Assert.IsNull(Row(stage, "CargoLocker_structural_alloys_acts"), "and no button");
                SaleRig.AMoment();
                Window(stage).List.Table.LinkOf("CargoHold_metals", "3 t of it are held for the job").onClick.Invoke();
                Assert.AreEqual((true, TradeTerminalTab.Jobs), (stage.Hud.Terminal.IsSeen, stage.Hud.ActiveTradeTab));
            }, plays: false);
            // 2 t are not the 3 t of the haul, and two stores with held alloy leave open which one the listing is of.
            With("cargo-own", stage =>
            {
                StringAssert.Contains(" | 2 t of it are held and cannot be moved | ", Row(stage, "CargoHold_metals"));
                StringAssert.EndsWith(" | cannot be moved", Row(stage, "CargoHold_structural_alloys"));
                StringAssert.EndsWith(" | cannot be moved", Row(stage, "CargoLocker_structural_alloys"));
            }, stage => FullHoldFeed.Load(Trade(stage), 100, FullHoldFeed.Held("metals", 7, 20_000, loose: 5), FullHoldFeed.Held("structural_alloys", 1, 45_000, loose: 0)), plays: false);
        }

        [Test]
        public void AnAskOfAnOrganizationExplainsNothing() => With("cargo-own", stage => StringAssert.EndsWith(" | cannot be moved", Row(stage, "CargoLocker_structural_alloys")),
            stage => stage.Server.Frames["port.finance"]["my_listings"]["rows"].AsArray().Last()["is_personal"] = JsonNode.FromBool(false), plays: false);

        [Test]
        public void EachRowSaysItsUnit_AndAPartHasNoButton() => With("cargo-many", stage =>
        {
            StringAssert.Contains(" | 40 rounds | ", Row(stage, "CargoHold_ammo_missile"));
            StringAssert.Contains(" | 8 cases · all of it going out", Row(stage, "CargoHold_boot_clay_ore"));
            StringAssert.EndsWith(" | 2 pieces · cannot be moved", Row(stage, "CargoHold_tacsim.part.weapon.autocannon_30"));
            Assert.AreEqual(12, Window(stage).Bar.Places.Count);
            foreach (string code in new[] { "crew_day", "ammo_", "tacsim." }) StringAssert.DoesNotContain(code, Window(stage).Words);
        });

        [Test]
        public void APressOnARowOrOnItsPartOfTheBarOpensIt() => With("cargo-hold-full", stage =>
        {
            StringAssert.Contains(" | Ore as it comes out of the ground. A works makes concentrate of it. | 1 t takes 0.4 m³.", Row(stage, "CargoHold_metal_ore"));
            Window(stage).List.Table.OpenOf("CargoHold_metals").onClick.Invoke();
            Assert.AreEqual("CargoHold_metals", Window(stage).OpenedRow);
            StringAssert.DoesNotContain("out of the ground", Window(stage).Words, "one at a time");
            Window(stage).List.Table.OpenOf("CargoHold_metals").onClick.Invoke();
            Assert.IsNull(Window(stage).OpenedRow);
        });

        [Test]
        public void WhatWasPaidInAllStandsInTheOpenRow() => With("cargo-own", stage =>
        {
            Window(stage).Bar.PressOf("CargoHold_volatiles").onClick.Invoke();
            StringAssert.Contains(" | 2,940 cr paid in all.", Row(stage, "CargoHold_volatiles"));
        }, plays: false);

        [Test]
        public void TheSearchFindsInBothLists_AndMovesOnlyWhatItShows() => With("cargo-own", stage =>
        {
            Window(stage).SearchField.Input.text = "ore";
            Assert.AreEqual((false, true, true, false), (Row(stage, "CargoHold_metals") != null, Row(stage, "CargoHold_metal_ore") != null, Row(stage, "CargoLocker_carbon_ore") != null, Row(stage, "CargoLocker_provisions") != null));
            StringAssert.Contains("1 OF 4 GOODS", Window(stage).Words);
            Assert.AreEqual(("All that fits, 10 t", true), Reads(stage, TacSimCargoRows.AllOut));
            Window(stage).SearchField.Input.text = "nothing like it";
            StringAssert.Contains("No good matches \"nothing like it\".", Window(stage).Words);
            StringAssert.Contains("No good of the locker matches.", Window(stage).Words);
            Window(stage).SearchField.Input.text = string.Empty;
            Assert.IsNotNull(Row(stage, "CargoHold_metals"));
        }, plays: false);

        [Test]
        public void ASpaceBetweenTwoWordsCanBeTyped() => With("cargo-own", stage =>
        {
            foreach (string typed in new[] { "metal", "metal ", "metal o" })
            {
                Window(stage).SearchField.Input.text = typed;
                Assert.AreEqual(typed, Window(stage).SearchField.Input.text);
            }
            Assert.AreEqual((false, true), (Row(stage, "CargoHold_metals") != null, Row(stage, "CargoHold_metal_ore") != null));
        }, plays: false);

        [Test]
        public void TheLockerOfThePortBeforeIsNotThatOfThisOne() => With("cargo-own", stage =>
        {
            StringAssert.Contains("Loading...", Window(stage).Words);
            Assert.IsNull(Row(stage, "CargoLocker_carbon_ore"));
            StringAssert.DoesNotContain("Into the", Window(stage).Words);
        }, stage => Trade(stage)["locker"]["venue"] = JsonNode.FromString("stickney"), plays: false);

        // ---- The locker ---------------------------------------------------------------------------------------

        [TestCase("cargo-own", "17 cr an hour now (each game day)")]
        [TestCase("cargo-empty", "An empty one costs nothing.")]
        [TestCase("cargo-locker", "Its rent is 1 cr a started tonne each hour (each game day).")]
        [TestCase("cargo-charter", "20 cr an hour")]
        public void TheRentIsSaidByTheHour(string id, string says) => With(id, stage => StringAssert.Contains(says, Window(stage).Words));

        /// <summary>An empty one costs nothing, so it can be opened on a charter too, though its cargo stays aboard.</summary>
        [TestCase("cargo-locker")]
        [TestCase("cargo-charter")]
        public void ALockerIsOpenedOnOnePress(string id) => With(id, stage =>
        {
            Press(stage, TacSimLockerCard.OpenId);
            CollectionAssert.AreEqual(new[] { "+locker/open" }, Sent.Where(line => line.StartsWith("+locker")));
            Assert.IsFalse(Reads(stage, TacSimLockerCard.OpenId).IsOn);
            stage.Server.Asked.Clear();
            Trade(stage)["locker"]["open"] = JsonNode.FromBool(true);
            Trade(stage)["locker"]["vault_id"] = JsonNode.FromLong(77);
            Trade(stage)["locker"]["items"] = JsonNode.NewArray();
            Changes(stage);
            StringAssert.Contains("The locker is empty.", Window(stage).Words);
        });

        /// <summary>Both ways open the debts, also where the trade window lies open behind this one with another tab or another section of the money.</summary>
        [Test]
        public void RentThatIsOwedAndTheCredits_LeadToTheDebts_AndPayNothing([Values] bool byTheCredits, [Values("closed", "jobs", "accounts")] string behind) => With("cargo-rent", stage =>
        {
            StringAssert.Contains("You owe 32 cr of rent for this locker.", Window(stage).Words);
            if (behind != "closed")
            {
                Window(stage).SetOpen(false);
                if (behind == "jobs") stage.Hud.OpenTerminal(TradeTerminalTab.Jobs);
                else stage.Hud.OpenMoney(TacSimMoneySection.Accounts);
                stage.Pass(ScreenStage.SettleMs);
                Window(stage).SetOpen(true);
                stage.Pass(ScreenStage.SettleMs);
            }
            Frame(stage);
            Assert.AreEqual((true, false), (Window(stage).Frame.IsSeen, stage.Hud.Terminal.IsSeen));
            stage.Server.Asked.Clear();
            if (byTheCredits) Window(stage).Frame.Root.transform.Find(TacSimWindowFrame.CreditsName).GetComponent<Button>().onClick.Invoke();
            else Press(stage, TacSimLockerCard.RentId);
            stage.Pass(ScreenStage.SettleMs);
            Frame(stage);
            Assert.AreEqual((true, TradeTerminalTab.Money, "Debts"), (stage.Hud.Terminal.IsSeen, stage.Hud.ActiveTradeTab, stage.Hud.Money.OpenSection));
            if (behind != "accounts") Assert.IsTrue(stage.Server.Asked.Any(ask => ask.StartsWith("port.finance") && ask.Contains("obligations")), "the debts are asked for at once");
            CollectionAssert.IsEmpty(Sent.Where(line => line.StartsWith("+") && !line.StartsWith("+quest")));
            // The window of the cargo waits behind it.
            Assert.IsTrue(stage.Hud.TryCloseTopmostModal());
            Frame(stage);
            Assert.AreEqual((true, false), (Window(stage).Frame.IsSeen, stage.Hud.Terminal.IsSeen));
        });

        /// <summary>The cargo window stays open behind the debts, so nothing opens it anew: the server's hint about the locker brings it up to date.</summary>
        [Test]
        public void AfterTheRentIsPaid_TheWindowBehindOwesNothing() => With("cargo-rent", stage =>
        {
            Assert.IsTrue(Reads(stage, TacSimLockerCard.RentId).IsOn);
            Press(stage, TacSimLockerCard.RentId);
            stage.Pass(ScreenStage.SettleMs);
            MoneyStage.Twice(stage, "debt:70:pay", "pays 32 cr", "+debts/pay 70");
            MoneyStage.Only(stage, "obligations");
            Trade(stage)["locker"]["arrears_minor"] = JsonNode.FromLong(0);
            stage.Server.Asked.Clear();
            MoneyStage.Changed(stage, "obligations", "port.trade/locker");
            Assert.IsTrue(stage.Server.Asked.Any(ask => ask.StartsWith("port.trade") && ask.Contains("locker")), "the locker is asked for again behind the trade window");
            Assert.IsTrue(stage.Hud.TryCloseTopmostModal());
            Frame(stage);
            Assert.AreEqual((true, false), (Window(stage).Frame.IsSeen, stage.Hud.Terminal.IsSeen));
            StringAssert.DoesNotContain("of rent for this locker", Window(stage).Words);
            Assert.IsNull(Window(stage).ButtonOf(TacSimLockerCard.RentId));
        }, stage => MoneyStage.Only(stage, "obligations", MoneyStage.Like(MoneyStage.Row(stage, "obligations"),
            @"{""id"":70,""cause"":""locker"",""repeats"":false,""can_pay"":true,""in_debts"":true,""amount_minor"":3200,""amount_text"":""32.00cr""}")));

        [Test]
        public void ThreeGoodsOfTheLockerStandWithoutAScroll() => With("cargo-own", stage =>
        {
            var list = Window(stage).Locker.List;
            Assert.AreEqual(5, list.Table.Standing.Count, "two of them have their acts under them");
            Assert.LessOrEqual(list.Needs, ((RectTransform)Window(stage).Locker.Block.Root.Find("CargoLockerList")).sizeDelta.y + 0.5f);
        });

        // ---- The ways out of it -------------------------------------------------------------------------------

        [Test]
        public void TheFootLeadsToTheHoldAndToTheShopWithFuel() => With("cargo-own", stage =>
        {
            Press(stage, TacSimCargoWindow.SellId);
            Assert.AreEqual((true, TradeTerminalTab.Exchange, TacSimTradeView.InHold), (stage.Hud.Terminal.IsSeen, stage.Hud.ActiveTradeTab, stage.Hud.Exchange.View));
            Assert.IsTrue(stage.Hud.TryCloseTopmostModal());
            Press(stage, TacSimCargoWindow.SuppliesId);
            Assert.AreEqual((TacSimTradeView.ForSale, "ice"), (stage.Hud.Exchange.View, stage.Hud.Trade.OpenShop?.Id));
            CollectionAssert.IsEmpty(Moves);
        }, plays: false);

        [Test]
        public void StepAshoreGoesTheWayOfTheExchange() => With("cargo-aboard", stage =>
        {
            var goes = new List<string>();
            stage.Hud.OnCommandSubmitted += goes.Add;
            Press(stage, TacSimCargoWindow.AshoreId);
            CollectionAssert.AreEqual(new[] { "+ship/leave" }, goes);
            Assert.AreEqual(("Sent", false), Reads(stage, TacSimCargoWindow.AshoreId));
        });

        [Test]
        public void AnEmptyHoldNamesTwoPlaces_AndAtSeaOnlyTheJobs()
        {
            With("cargo-empty", stage =>
            {
                StringAssert.Contains("The hold is empty. Exchange · Job board", Row(stage, "CargoEmpty"));
                Window(stage).List.Table.LinkOf("CargoEmpty", "Exchange").onClick.Invoke();
                Assert.AreEqual(TradeTerminalTab.Exchange, stage.Hud.ActiveTradeTab);
            });
            With("cargo-under-way", stage => Assert.IsNull(Window(stage).List.Table.LinkOf("CargoEmpty", "Exchange")), stage => FullHoldFeed.Load(Trade(stage), 86));
        }

        [Test]
        public void OverTheTradeWindowItHidesThatWhole_AndEscBringsItBackAsItWas() => With("cargo-own", stage =>
        {
            Window(stage).SetOpen(false);
            stage.Hud.OpenTerminal(TradeTerminalTab.Exchange, view: TacSimTradeView.Wanted);
            stage.Pass(ScreenStage.SettleMs);
            Window(stage).SetOpen(true);
            Frame(stage);
            Assert.AreEqual((true, false), (Window(stage).Frame.IsSeen, stage.Hud.Terminal.IsSeen));
            Assert.IsTrue(stage.Hud.TryCloseTopmostModal());
            Frame(stage);
            Assert.AreEqual((false, true, TacSimTradeView.Wanted), (Window(stage).IsOpen, stage.Hud.Terminal.IsSeen, stage.Hud.Exchange.View));
        }, plays: false);

        /// <summary>It is larger than the other windows and would look out behind them.</summary>
        [Test]
        public void UnderASmallerWindowItStepsBackWhole_AndTheWorldBehindItIsDark() => With("cargo-charter-locker", stage =>
        {
            Color Behind() => stage.Hud.Cargo.Frame.Root.transform.parent.Find(TacSimWindowRoom.Shield).GetComponent<Image>().color;
            Assert.AreEqual(TacSimPalette.WorldDim, Behind());
            stage.Hud.CharacterSheet.SetOpen(true);
            Frame(stage);
            Assert.AreEqual((true, false, Color.clear), (Window(stage).IsOpen, Window(stage).Frame.IsSeen, Behind()));
            Window(stage).Redraw();
            Assert.AreNotEqual(TacSimKitState.Armed, Window(stage).ButtonOf("cargo:out:metals").State, "a first press does not live on there");
            Assert.IsTrue(stage.Hud.TryCloseTopmostModal());
            Frame(stage);
            Assert.IsTrue(Window(stage).Frame.IsSeen);
        });

        // ---- What it asks for ---------------------------------------------------------------------------------

        [Test]
        public void ItAsksForReasonsOnlyWhereTheyCanMatter()
        {
            int Asked(ScreenStage stage, string what) => stage.Server.Asked.Count(ask => ask.Contains(what));
            With("cargo-charter", stage => Assert.AreEqual((0, 0, 1), (Asked(stage, @"""work"""), Asked(stage, "my_listings"), Asked(stage, @"""hulls"""))), plays: false);
            With("cargo-own", stage =>
            {
                Assert.AreEqual((1, 1, 1), (Asked(stage, @"""work"""), Asked(stage, "my_listings"), Asked(stage, @"""hulls""")));
                Window(stage).SetOpen(false);
                stage.Pass(ScreenStage.SettleMs);
                stage.Server.Asked.Clear();
                stage.Server.Change("port.jobs/work");
                stage.Server.Change("port.finance/my_listings");
                stage.Pass(ScreenStage.SettleMs);
                Assert.AreEqual((0, 0), (Asked(stage, @"""work"""), Asked(stage, "my_listings")), "a closed window asks for nothing");
            }, plays: false);
        }

        [Test]
        public void AnotherCharacterFindsNothingOfTheLastOne() => With("cargo-own", stage =>
        {
            Window(stage).SearchField.Input.text = "ore";
            Window(stage).SetAmount("cargo:in:metal_ore", 1);
            Window(stage).Bar.PressOf("CargoHold_metal_ore").onClick.Invoke();
            Press(stage, "cargo:in:metal_ore");
            Window(stage).Reset();
            Assert.IsFalse(Window(stage).IsOpen || Window(stage).Queue.IsInFlight);
            Window(stage).SetOpen(true);
            stage.Pass(ScreenStage.SettleMs);
            Assert.AreEqual(((string)null, "", 3), (Window(stage).OpenedRow, Window(stage).SearchField.Input.text, Amount(stage, "CargoHold_metal_ore")));
        }, plays: false);

        [Test]
        public void AllOfItLiesInTheWindow([ValueSource(nameof(All))] string id, [Values(1600, 2560)] int wide) => With(id, stage =>
        {
            var frame = Window(stage).Frame;
            frame.LayOut(new Vector2(wide, 900f));
            Window(stage).Redraw();
            float end = frame.BodyWidth + 0.5f;
            // The places of a list are measured from its own edge.
            foreach (var (list, box) in new[] { (Window(stage).List, "CargoHoldList"), (Window(stage).Locker.List, "CargoLockerList") })
            {
                float wideOfBox = frame.Root.GetComponentsInChildren<RectTransform>(true).Single(one => one.name == box).sizeDelta.x + 0.5f;
                if (list.Table.Standing.Count > 0) Assert.Greater(wideOfBox, 300f);
                foreach (var place in Places(list)) Assert.IsTrue(place.Left >= 0f && place.Right <= wideOfBox, $"{place.Id}: {place.Left} to {place.Right} of {wideOfBox}");
            }
            if (Window(stage).List.Table.Shown.Count > 0) Assert.Less(Window(stage).Bar.Places.Select(part => part.X + part.Width).DefaultIfEmpty(0f).Max(), end);
        });

        private static List<TacSimKitPlace> Places(TacSimKitList list)
        {
            var places = new List<TacSimKitPlace>();
            list.Table.AddPlaces(places);
            return places;
        }
    }
}
