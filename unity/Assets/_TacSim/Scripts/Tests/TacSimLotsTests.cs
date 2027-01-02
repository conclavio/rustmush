using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;
using static TacSim.Tests.PricesFrames;

namespace TacSim.Tests
{
    /// <summary>The lots as rows: what each says, what its acts send, and what can be made of loose goods.</summary>
    [TestFixture]
    internal sealed class TacSimLotsTests
    {
        private static JsonNode Recorded => RecordedPortServer.Sample("port_finance.json");
        private static List<TacSimKitTableRow> Rows(JsonNode lots, TacSimLotAsks asks = null) => TacSimLotRows.Of(lots, asks ?? new TacSimLotAsks { Vaults = Recorded["vaults"] });
        private static string Read(TacSimKitTableRow row) => string.Join(" | ", row.Cells.Select(cell => $"{cell.Words}{(cell.Second == null ? string.Empty : $" / {cell.Second}")}").Concat(row.Acts.Select(act => $"<{act.Label}{(act.IsOn ? string.Empty : " off")}{(act.Reason == null ? string.Empty : $": {act.Reason}")}>")));
        private static TacSimAct Act(TacSimKitTableRow row, string label) => row.Acts.First(act => act.Label.StartsWith(label));

        [Test]
        public void TheRecordedLots_SayWhereTheyLie_AndWhatCanBeDone()
        {
            var rows = Rows(Recorded["lots"]);
            const string reserved = "that lot is reserved or its identity is retired";
            CollectionAssert.AreEqual(new[]
            {
                "4 t metal concentrate, grade 4 / The hold of the Passenger Moth | <Split off 2 t> | <Merge with 1 alike> | <Dissolve> | <Sell it>",
                "4 t metal concentrate, grade 4 / The hold of the Passenger Moth | <Split off 2 t> | <Merge with 1 alike> | <Dissolve> | <Sell it>",
                $"20 t structural alloy stock, grade 4 / The hold of the Passenger Moth · held by a listing | <Split off: {reserved}> | <Merge off: {reserved}> | <Dissolve off: {reserved}> | <Sell it off>",
            }, rows.Select(Read));
            Assert.AreEqual(($"{Metals}:split", $"@inv/split {Metals}=2", (string)null, true), (Act(rows[0], "Split").Id, Act(rows[0], "Split").Command, Act(rows[0], "Split").Names, Act(rows[0], "Split").GoesOnce));
            Assert.AreEqual(($"{Metals}:merge", $"@inv/merge {Metals},{MetalsToo}", (string)null), (Act(rows[0], "Merge").Id, Act(rows[0], "Merge").Command, Act(rows[0], "Merge").Names));
            var ends = Act(rows[0], "Dissolve");
            Assert.AreEqual(($"{Metals}:dissolve", $"@inv/dissolve {Metals}", "turns 4 t metal concentrate, grade 4 into a mere quantity", TacSimKitKind.Destructive, "Confirm dissolve"), (ends.Id, ends.Command, ends.Names, ends.Kind, ends.Asks));
            Assert.AreEqual(new TacSimLotAmount.Of(Metals, 2, 3), rows[0].Part);
            Assert.IsNull(rows[2].Part, "nothing of it can be split off");
        }

        [Test]
        public void ThePart_IsWhatThePlayerPicked_WithinTheLot()
        {
            string Split(int? part) => Act(Rows(Recorded["lots"], new TacSimLotAsks { Parts = lot => lot == Metals ? part : null })[0], "Split").Command;
            CollectionAssert.AreEqual(new[] { $"@inv/split {Metals}=2", $"@inv/split {Metals}=3", $"@inv/split {Metals}=3", $"@inv/split {Metals}=1" }, new int?[] { null, 3, 40, 0 }.Select(Split));
        }

        [Test]
        public void WhatIsNotKnown_IsNotSaidAsIfItWere()
        {
            string Row(params (string, JsonNode)[] more) => Read(Rows(List(LotRow(Metals, "metals", "metal concentrate", 4, 0, 169, "FPC-D-0403 hold", more)))[0]);
            StringAssert.StartsWith("4 t metal concentrate / The hold of the Passenger Moth |", Row(), "goods without a grade have none");
            StringAssert.Contains("· aboard a lost ship |", Row(("lost_ship_id", Text("#411"))));
            StringAssert.EndsWith("<Sell it off: Whether a listing holds it cannot be read.>", Row(("is_listed", JsonNode.Null)));
            StringAssert.Contains(", grade unknown /", Row(("grade", JsonNode.Null)));
            StringAssert.DoesNotContain("Merge", Row(("can_merge", JsonNode.Null)), "there is nothing to merge it with");
            StringAssert.Contains("<Merge off: The lot to merge it with is not in the list.>", Row());
            StringAssert.Contains("· of Larkline |", Row(OfLarkline));
            StringAssert.Contains("/ Some other vault |", Read(Rows(List(LotRow(Metals, "metals", "metal concentrate", 4, 0, 7, "Some other vault")))[0]));
        }

        [Test]
        public void AHold_SaysAtWhichPortItsShipLies()
        {
            var hulls = List(JsonNode.Parse(@"{""hull_id"":""#449"",""berth_state"":""docked"",""port_name"":""Stickney Yards""}"));
            Assert.AreEqual("the hold of the Passenger Moth at Stickney Yards", TacSimLotRows.StoreOf(Recorded["lots"]["rows"][0], Recorded["vaults"], hulls));
        }

        [Test]
        public void AnOpenRow_HasItsWord_AndWhereItCameFrom()
        {
            string turned = null, sold = null;
            var asks = new TacSimLotAsks { Open = Metals, Turn = lot => turned = lot, Sell = lot => sold = lot, IsOut = id => id == TacSimLotRows.ShowId(Metals) };
            var rows = Rows(Recorded["lots"], asks);
            Assert.AreEqual((4, true, false), (rows.Count, rows[0].IsPicked, rows[2].IsPicked));
            Assert.AreEqual($"{Metals} | <Where it came from>", Read(rows[1]));
            Assert.AreEqual(($"@inv/lot {Metals}", (string)null, TacSimMoneyRows.InTheLog), (rows[1].Acts[0].Command, rows[1].Acts[0].Names, rows[1].Under));
            rows[2].Open();
            Act(rows[0], "Sell it").Local();
            Assert.AreEqual((MetalsToo, Metals), (turned, sold));
            asks.Refused = id => id == TacSimLotRows.DissolveId(Metals) ? "No such lot." : null;
            Assert.AreEqual(("No such lot.", true, (string)null), (Rows(Recorded["lots"], asks)[0].Under, Rows(Recorded["lots"], asks)[0].IsRefused, Rows(Recorded["lots"], asks)[2].Under));
        }

        // ---- Make a lot -------------------------------------------------------------------------------------------------

        private static TacSimTradeAndShipState State(Action<JsonNode> change = null)
        {
            using var server = new RecordedPortServer();
            AtCeres(server);
            change?.Invoke(Trade(server));
            var trade = new TacSimTradeAndShipState();
            trade.ApplyPortTradeFeed(Trade(server));
            return trade;
        }

        [Test]
        public void TheStoresHere_AreTheHoldAndTheLocker_WithWhatLiesLoose()
        {
            string[] Of(Action<JsonNode> change = null) => TacSimLotRows.StoresHere(State(change)).Select(store => $"{store.Vault} {store.Words}: {string.Join(", ", store.Loose.Select(one => $"{one.Free} {one.Name}"))}").ToArray();
            void Locker(JsonNode trade)
            {
                Put(trade["locker"], ("open", Yes(true)), ("vault_id", Num(161)));
                trade["locker"]["items"].Add(FullHoldFeed.Held("volatiles", 9, null));
            }
            CollectionAssert.AreEqual(new[] { "167 the hold of the Salt Moth: 3 metal concentrate" }, Of());
            CollectionAssert.AreEqual(new[] { "167 the hold of the Salt Moth: 3 metal concentrate", "161 the locker at Ceres Freeport: 9 water ice" }, Of(Locker));
            CollectionAssert.IsEmpty(Of(trade => trade["ship"]["stowage"]["items"][0]["movable_qty"] = Num(0)), "a sealed lot lies not loose");
            CollectionAssert.IsEmpty(Of(trade => trade["ship"]["stowage"]["items"][0]["handing_over_qty"] = Num(3)), "sold already");
            CollectionAssert.IsEmpty(Of(trade => Put(trade["ship"], ("port", Text("stickney_port")), ("port_name", Text("Stickney Yards")))), "the ship lies elsewhere");
            CollectionAssert.IsEmpty(TacSimLotRows.StoresHere(null));
        }

        [Test]
        public void ALot_IsMadeOfWhatLiesLoose_AndNobodyTypesAGood()
        {
            var store = TacSimLotRows.StoresHere(State())[0];
            TacSimAct Make(string good, string amount, string grade = "") => TacSimLotRows.MakeAct(store, good, amount, grade);
            Assert.AreEqual(("lot:make", "@inv/crystallize 167/metals=2", (string)null, true), (Make("metals", "2").Id, Make("metals", "2").Command, Make("metals", "2").Names, Make("metals", "2").GoesOnce));
            Assert.AreEqual("@inv/crystallize 167/metals=3/4", Make("metals", "3", "4").Command);
            Assert.AreEqual("Only 3 t of it lie loose there.", Make("metals", "4").Reason);
            foreach (var (good, amount, grade, why) in new[] { (null, "2", "", "Pick a good"), ("metals", "", "", "Pick a good"), (Ice, "2", "", "Pick a good"), ("metals", "0", "", "An amount is"), ("metals", "1.5", "", "An amount is"), ("metals", "2", "-1", "A grade is"), ("metals", "2", "101", "A grade is") })
            {
                StringAssert.StartsWith(why, Make(good, amount, grade).Reason);
                Assert.IsNull(Make(good, amount, grade).Command);
            }
            Assert.AreEqual(TacSimLotRows.NoneLoose, TacSimLotRows.MakeAct(null, null, "", "").Reason);
        }
    }
}
