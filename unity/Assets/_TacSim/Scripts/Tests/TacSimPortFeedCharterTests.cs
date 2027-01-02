using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The Co-op's charter on the character sheet, against the recorded server.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private JsonNode Coop => Section(Finance, "coop");

        // ---- The Co-op ----------------------------------------------------------------------------------

        [Test]
        public void TheSheetShowsTheCharter_AndGivesTheReasonsOfTheGatesThatAreShut()
        {
            OpenSheet(CharacterSheetTab.ShipCargo);
            string shown = Sheet.CoopSnapshot;
            StringAssert.Contains($"{Coop.Str("hull_name")} ({Coop.Str("mark")}) — in force", shown);
            foreach (string key in new[] { "buyout_text", "share_words", "buyout_gap_text", "shares_text" }) StringAssert.Contains(Coop.Str(key), shown);
            StringAssert.Contains($"BUY HER OUT: {Coop.Str("buy_out_blocked_text")}", shown);
            StringAssert.Contains($"HAND HER BACK: {Coop.Str("release_blocked_text")}", shown);
            Assert.IsFalse(Sheet.PressBuyOut());
            Assert.IsFalse(Sheet.PressHandBack());
            CollectionAssert.IsEmpty(_sent);
        }

        [Test]
        public void TheBuyoutAsksTwice_AsksAnewForAnotherPrice_AndGoesOutOnce()
        {
            Set(Coop, @"{""can_buy_out"":true,""buy_out_blocked_text"":null}");
            OpenSheet(CharacterSheetTab.ShipCargo);
            Assert.IsFalse(Sheet.PressBuyOut());
            StringAssert.Contains($"Press again to send: pays {Coop.Str("buyout_text")} and takes the ship's title", Sheet.CoopSnapshot);
            Set(Coop, @"{""buyout_text"":""7.00cr""}");
            Hint("coop");
            Sheet.RefreshContents();
            Assert.IsFalse(Sheet.PressBuyOut(), "the figures are not those of the first press");
            StringAssert.Contains("pays 7.00cr", Sheet.CoopSnapshot);
            CollectionAssert.IsEmpty(_sent);
            Assert.IsTrue(Sheet.PressBuyOut());
            for (int press = 0; press < 3; press++) Assert.IsFalse(Sheet.PressBuyOut(), "it waits for the feed");
            CollectionAssert.AreEqual(new[] { "+coop/buyout" }, _sent);
        }

        [Test]
        public void HandingHerBackNamesWhatIsGivenUp_AndIsOffWhereNobodyCanReadIt()
        {
            Set(Coop, @"{""can_release"":true,""release_blocked_text"":null}");
            var left = Coop["release_forfeits"];
            OpenSheet(CharacterSheetTab.ShipCargo);
            Sheet.PressHandBack();
            StringAssert.Contains($"with {left.Str("reaction_mass_t")} t of reaction mass and {left.Str("crew_days")} crew-days of stores", Sheet.CoopSnapshot);
            Set(left, @"{""crew_days"":null}");
            Hint("coop");
            Sheet.RefreshContents();
            Assert.IsFalse(Sheet.PressHandBack());
            Assert.IsFalse(Sheet.PressHandBack());
            StringAssert.Contains("The server did not say all of its terms.", Sheet.CoopSnapshot);
            CollectionAssert.IsEmpty(_sent);
        }

        [TestCase(@"{""in_force"":false}", " — not in force")]
        [TestCase(@"{""status"":""graduated"",""in_force"":false,""title_is_own"":true}", " — bought out, and the ship is yours")]
        [TestCase(@"{""status"":""graduated"",""in_force"":false,""title_is_own"":false}", " — bought out, and the ship is not yours any more")]
        [TestCase(@"{""record_unreadable"":true}", "Your charter cannot be read.")]
        public void ACharterIsCalledWhatItIs(string changes, string words)
        {
            Set(Coop, changes);
            OpenSheet(CharacterSheetTab.ShipCargo);
            StringAssert.Contains(words, Sheet.CoopSnapshot);
        }

        [Test]
        public void ACharterWithoutAField_SaysThatItIsUnknown()
        {
            Coop.RemoveKey("in_force");
            Coop.RemoveKey("buyout_gap_minor");
            Coop.RemoveKey("buyout_gap_text");
            Coop.RemoveKey("can_release");
            OpenSheet(CharacterSheetTab.ShipCargo);
            StringAssert.Contains(" — unknown", Sheet.CoopSnapshot);
            StringAssert.Contains("You still have to save unknown.", Sheet.CoopSnapshot);
            StringAssert.Contains("HAND HER BACK: The server did not say whether you can.", Sheet.CoopSnapshot);
        }
    }
}
