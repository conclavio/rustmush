using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>How the tabs of the money and of the prices write a sum, a time and a store. The rows are made, with the fields of `port.finance`.</summary>
    [TestFixture]
    internal sealed class TacSimMoneyWordsTests
    {
        private static JsonNode Row(string fields) => JsonNode.Parse("{" + fields + "}");

        // ---- Sums -------------------------------------------------------------------------------------------------------

        [TestCase(@"""amount_minor"":1250000,""amount_text"":""12500.00cr""", "12,500 cr")]
        [TestCase(@"""amount_minor"":50,""amount_text"":""0.50cr""", "0.50 cr")]
        [TestCase(@"""amount_minor"":0,""amount_text"":""0.00cr""", "0 cr")]
        [TestCase(@"""amount_minor"":7,""amount_text"":""7 scrip""", "7 scrip")]
        [TestCase(@"""amount_text"":""12500.00cr""", "12500.00cr")]
        [TestCase(@"""amount_minor"":1250000", "unknown")]
        [TestCase("", "unknown")]
        [TestCase(@"""amount_minor"":null,""amount_text"":null", "not kept")]
        public void ASum_IsInCreditsWithItsCents_AndNeverZeroForNothingSaid(string fields, string says) =>
            Assert.AreEqual(says, TacSimMoneyWords.Amount(Row(fields), "amount", "not kept"));

        // ---- Times ------------------------------------------------------------------------------------------------------

        private static readonly JsonNode Frame = Row(@"""now_utc"":1000000,""now_ic"":24000000");

        [TestCase(86_220, 0d, "23 h 57 min")]
        [TestCase(86_220, 120d, "23 h 55 min")]
        [TestCase(13 * 86_400 + 23 * 3_600 + 3_599, 0d, "13 d 23 h")]
        [TestCase(3_540, 0d, "59 min")]
        [TestCase(3_600, 0d, "1 h 00 min")]
        [TestCase(3_600, 0.5d, "59 min")]
        [TestCase(59, 0d, "under 1 min")]
        [TestCase(0, 0d, "")]
        [TestCase(-5, 0d, "")]
        [TestCase(30, 31d, "")]
        public void WhatIsLeftOnTheRealClock_IsNeverMoreThanThereIs(int ahead, double passed, string says) =>
            Assert.AreEqual(says, TacSimMoneyWords.Left(JsonNode.FromLong(1_000_000L + ahead), Frame, passed));

        [Test]
        public void ATimeThatNobodyTold_IsNotNow()
        {
            Assert.IsNull(TacSimMoneyWords.Left(JsonNode.Null, Frame, 0d));
            Assert.IsNull(TacSimMoneyWords.Left(JsonNode.FromLong(5), Row(""), 0d));
            Assert.AreEqual("at an unknown time", TacSimMoneyWords.Clock(Row(@"""clock"":""utc"""), Frame, 0d));
            Assert.AreEqual("at an unknown time", TacSimMoneyWords.Clock(Row(@"""clock"":""tide"",""at"":5"), Frame, 0d));
            Assert.IsNull(TacSimMoneyWords.SecondsTo(Row(@"""clock"":""manual"""), Frame, 0d));
        }

        [TestCase(@"""clock"":""utc"",""at"":1086220", 0d, "in 23 h 57 min")]
        [TestCase(@"""clock"":""utc"",""at"":1000000", 0d, "now")]
        [TestCase(@"""clock"":""ic"",""at"":24084960", 0d, "in 59 min (23.6 game hours)")]
        [TestCase(@"""clock"":""ic"",""at"":24084960", 600d, "in 49 min (19.6 game hours)")]
        [TestCase(@"""clock"":""ic"",""at"":25209600", 0d, "in 14 h 00 min (14.0 game days)")]
        [TestCase(@"""clock"":""ic"",""at"":23999999", 0d, "now")]
        [TestCase(@"""clock"":""manual"",""at"":null", 0d, "when the one who is owed says so")]
        public void AMomentIsToldOnItsOwnClock_RealTimeFirst(string deadline, double passed, string says) =>
            Assert.AreEqual(says, TacSimMoneyWords.Clock(Row(deadline), Frame, passed));

        /// <summary>A debt by the clock of the game and a request by the real one stand in one order.</summary>
        [Test]
        public void BothClocks_AreComparedInRealTime()
        {
            double Secs(string clock, long at) => TacSimMoneyWords.SecondsTo(Row($@"""clock"":""{clock}"",""at"":{at}"), Frame, 10d).Value;
            Assert.AreEqual(3_590d, Secs("ic", 24_000_000L + 86_400L), 0.001);
            Assert.AreEqual(3_590d, Secs("utc", 1_003_600L), 0.001);
            Assert.Less(Secs("ic", 24_000_000L + 24_000L), Secs("utc", 1_002_000L));
        }

        // ---- Whose it is, and a payment that waits ----------------------------------------------------------------------

        [TestCase(@"""is_personal"":true,""organization_name"":null", "")]
        [TestCase(@"""is_personal"":false,""organization_name"":""Larkline""", "of Larkline")]
        [TestCase(@"""is_personal"":false,""organization_name"":null", "of an organization that is hidden from you")]
        [TestCase(@"""organization_name"":""Larkline""", "of unknown")]
        public void WhatBelongsToAnOrganization_SaysSo(string fields, string says) => Assert.AreEqual(says, TacSimMoneyWords.OfOrganization(Row(fields)));

        /// <summary>The server tells it in a line alone. These are all the places that do, and each tells it as no error.</summary>
        [Test]
        public void ThePaymentThatWaitsForSignatures_IsKnownByTheWordsOfTheServer()
        {
            var said = new List<string>();
            foreach (string file in new[] { "commands.rs", "contract_live.rs" })
                foreach (Match one in Regex.Matches(ShippedLane.Rust("mush-economy/src/" + file), @"info\(\s*ctx,\s*format!\(\s*""(Approval[^""]*)"""))
                    said.Add(one.Groups[1].Value);
            Assert.AreEqual(4, said.Count, string.Join("\n", said));
            Assert.AreEqual(4, new[] { "commands.rs", "contract_live.rs" }.Sum(file => Regex.Matches(ShippedLane.Rust("mush-economy/src/" + file), "Approval required").Count), "none of them as an error");
            foreach (string line in said) Assert.IsTrue(TacSimMoneyWords.AsksForSignatures(line), line);
            Assert.IsFalse(TacSimMoneyWords.AsksForSignatures("Once it is approved, run the same command again to post it."));
            Assert.IsFalse(TacSimMoneyWords.AsksForSignatures(null));
        }

        // ---- Stores -----------------------------------------------------------------------------------------------------

        private static JsonNode Vault(long id, string kind, string name, string hull = "null", string hullName = "null") =>
            Row($@"""vault_id"":{id},""kind"":""{kind}"",""vault_name"":""{name}"",""hull_id"":{hull},""hull_name"":{hullName}");

        [Test]
        public void AStoreIsCalledWhatItIs()
        {
            string port = TacSimReference.MarketPortIds.First();
            foreach (var (vault, says) in new[]
            {
                (Vault(1, "hold", "FPC-D-0403 hold", @"""#449""", @"""Salt Moth"""), "the hold of the Salt Moth"),
                (Vault(1, "lost_ship", "FPC-D-0401 hold", @"""#411""", @"""Grey Tern"""), "the hold of the Grey Tern"),
                (Vault(1, "hold", "FPC-D-0403 hold", @"""#449"""), "FPC-D-0403 hold"),
                (Vault(1, "order_escrow", "Order 170 escrow"), "the goods of order 170"),
                (Vault(1, "order_escrow", "Goods in trust"), "the goods of an order"),
                (Vault(1, "locker", $"locker at {port}"), $"the locker at {TacSimReference.PortName(port)}"),
                (Vault(1, "locker", "locker at farside"), "locker at farside"),
                (Vault(1, "scrap", "scrap at ceres"), "scrap at ceres"),
                (Vault(1, "other", "Larkline stores"), "Larkline stores"),
                (Row(@"""kind"":""other"""), "unknown"),
            }) Assert.AreEqual(says, TacSimMoneyWords.Store(vault));
        }

        [Test]
        public void TwoStoresThatReadAlike_HaveTheirNumbers_AndNoOther()
        {
            var stores = TacSimMoneyWords.StoresOf(BookFeed.List(Vault(170, "order_escrow", "Order 170 escrow"), Vault(171, "order_escrow", "Order 171 escrow"), Vault(5, "other", "Stores"), Vault(6, "other", "Stores")));
            Assert.AreEqual(("the goods of order 170", (string)null), stores["170"]);
            Assert.AreEqual(("the goods of order 171", (string)null), stores["171"]);
            CollectionAssert.AreEqual(new[] { ("Stores", "#5"), ("Stores", "#6") }, new[] { stores["5"], stores["6"] });
        }

        [Test]
        public void OnlyTheHoldOfADockedShip_HasAPlace()
        {
            var hulls = JsonNode.Parse(@"{""rows"":[{""hull_id"":""#1"",""berth_state"":""docked"",""port_name"":""Ceres Freeport""},{""hull_id"":""#2"",""berth_state"":""departing"",""port_name"":""Ceres Freeport""}]}");
            Assert.AreEqual("Ceres Freeport", TacSimMoneyWords.PortOf(Vault(1, "hold", "x", @"""#1""", @"""A"""), hulls));
            foreach (var vault in new[] { Vault(1, "hold", "x", @"""#2""", @"""B"""), Vault(1, "hold", "x", @"""#3""", @"""C"""), Vault(1, "locker", "locker at ceres"), Vault(1, "lost_ship", "x", @"""#1""", @"""A""") })
                Assert.IsNull(TacSimMoneyWords.PortOf(vault, hulls));
            Assert.IsNull(TacSimMoneyWords.PortOf(Vault(1, "hold", "x", @"""#1""", @"""A"""), JsonNode.Null));
        }
    }
}
