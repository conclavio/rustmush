using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// The vaults, the cargo of a lost ship, and the lists to choose from (doc 53c unit CL.54a), in a whole client that talks to
    /// the recorded server. Numbers and names are read from the samples, because they are written anew. The twin is
    /// `TacsimVaults.test.ts`.
    /// </summary>
    public sealed partial class TacSimPortFeedTests
    {
        private const string VaultsAsk = @"port.finance {""sections"":[""vaults"",""lots""]}";

        /// <summary>The server answers with the sample of the owner of a lost ship.</summary>
        private void LoseAShip()
        {
            var lost = Sample("port_finance_lost_ship.json");
            foreach (string section in new[] { "vaults", "lots" }) _server.Frames[Finance][section] = lost[section];
        }

        private JsonNode VaultOf(string kind) => Section(Finance, "vaults")["rows"].AsArray().First(row => row.Str("kind") == kind);
        private JsonNode Cargo => Row(Finance, "lots", 0);
        private static string What(JsonNode lot) => $"{lot.Long("quantity")} × {lot.Str("good_label")}, grade {lot.Long("grade")}";
        private static string Named(JsonNode vault) => $"{vault.Str("vault_name")} (#{vault.Long("vault_id")})";

        private void OpenVaults()
        {
            OpenTrade(TradeTerminalTab.History);
            Desk.SetVaultsOpen(true);
            Follow();
        }

        // ---- The vaults ---------------------------------------------------------------------------------

        [Test]
        public void TheVaultsOpenWithoutACommand_AndSayWhatEachOneIs()
        {
            LoseAShip();
            JsonNode ship = VaultOf("lost_ship"), locker = VaultOf("locker");
            OpenVaults();
            CollectionAssert.AreEqual(new[] { VaultsAsk }, _server.Asked);
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains($"#{ship.Long("vault_id")} {ship.Str("vault_name")} — the hold of the {ship.Str("hull_name")}, which is lost", Desk.VaultsShown);
            StringAssert.Contains($"She was last seen at {ship["last_seen"].Str("place_name")}.", Desk.VaultsShown);
            StringAssert.Contains($"#{locker.Long("vault_id")} {locker.Str("vault_name")} — a locker", Desk.VaultsShown);
            StringAssert.Contains("No goods lie in it.", Desk.VaultsShown);
        }

        [Test]
        public void AFullLockerHasNoCloseButton_AndSaysWhy()
        {
            LoseAShip();
            Set(VaultOf("locker"), @"{""has_goods"":true}");
            OpenVaults();
            CollectionAssert.IsEmpty(Desk.VaultButtons("CLOSE"));
            StringAssert.Contains(VaultOf("locker").Str("close_blocked_text"), Desk.VaultsShown);
        }

        [Test]
        public void AVaultIsClosedOnTheSecondPress_WhichNamesIt_AndOnce()
        {
            LoseAShip();
            var locker = VaultOf("locker");
            Set(locker, @"{""can_close"":true,""close_blocked_text"":null}");
            OpenVaults();
            Desk.VaultButtons("CLOSE")[0].onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains($"closes the vault {Named(locker)} for good", Desk.VaultsShown);
            _server.Asked.Clear();
            Desk.VaultButtons("CONFIRM CLOSE")[0].onClick.Invoke();
            foreach (var button in Desk.VaultButtons("SENT")) button.onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@vault/close #{locker.Long("vault_id")}" }, _sent);
            Follow();
            CollectionAssert.AreEqual(new[] { VaultsAsk }, _server.Asked);
        }

        [Test]
        public void AThingIsHandedOutByItsOwnGate_AndOnce()
        {
            LoseAShip();
            var locker = VaultOf("locker");
            var thing = locker["objects"]["rows"][0];
            string label = $"WITHDRAW {thing.Str("object_name")} ({thing.Str("object_id")})";
            OpenVaults();
            Desk.VaultButtons(label)[0].onClick.Invoke();
            Desk.VaultButtons(label)[0].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@vault/withdraw {thing.Str("object_id")}=#{locker.Long("vault_id")}" }, _sent);
            Set(thing, @"{""can_withdraw"":false,""withdraw_blocked_text"":""Not from here.""}");
            Hint("vaults");
            Assert.IsFalse(Desk.VaultButtons(label)[0].interactable);
            StringAssert.Contains($"{label}: Not from here.", Desk.VaultsShown);
        }

        [Test]
        public void ThePoolLedgerAndTheReservationsAreOnlyRead()
        {
            LoseAShip();
            OpenVaults();
            _server.Asked.Clear();
            Desk.VaultButtons("POOL LEDGER")[0].onClick.Invoke();
            Desk.VaultButtons("RESERVATIONS")[0].onClick.Invoke();
            long id = Row(Finance, "vaults", 0).Long("vault_id");
            CollectionAssert.AreEqual(new[] { $"@inv/show {id}", $"@inv/reservations {id}" }, _sent);
            Follow();
            CollectionAssert.IsEmpty(_server.Asked);
        }

        [Test]
        public void NothingIsCalledEmptyWholeOrKnownThatTheServerDidNotSay()
        {
            LoseAShip();
            string Text(string changes, string kind = null)
            {
                var row = kind == null ? JsonNode.NewObject() : VaultOf(kind).Clone();
                Set(row, changes);
                return string.Join("\n", TacSimVaults.VaultCards(BookFeed.List(row)).SelectMany(card => new[] { card.Text }.Concat(card.WhyOff())));
            }
            Assert.AreEqual("<b>#4 unknown, of unknown — unknown</b>\nWhether it is frozen is unknown.\nWhether goods lie in it is unknown.\n" +
                            "Whether anything else lies in it is unknown.\nCLOSE: The server did not say whether you can.", Text(@"{""vault_id"":4}"));
            StringAssert.EndsWith("Staff have frozen it: nothing goes in or out.\nYou may not know where she was last seen.\nWhether goods lie in it cannot be read.\n" +
                                  "Only what lies there as a lot can be brought in. The lots are in the list below.\nWhether anything else lies in it cannot be read.\n" +
                                  VaultOf("lost_ship").Str("close_blocked_text"),
                Text(@"{""has_goods"":null,""objects"":null,""last_seen"":null,""status"":""frozen""}", "lost_ship"));
            var cut = VaultOf("locker")["objects"].Clone();
            Set(cut, @"{""total"":30,""truncated"":true}");
            StringAssert.Contains("29 more not shown.", Text($@"{{""objects"":{cut.ToJson()}}}", "locker"));
            StringAssert.Contains(", of Kestrel — a locker", Text(@"{""is_personal"":false,""organization_name"":""Kestrel""}", "locker"));
            // What somebody named stays plain text.
            StringAssert.DoesNotContain("<size=90>", Text(@"{""vault_name"":""<size=90>""}", "locker"));
        }

        [Test]
        public void NoVaultAndNoCargoAreSaid()
        {
            Rows("vaults");
            OpenVaults();
            StringAssert.Contains(TacSimVaults.NoVaults, Desk.VaultsShown);
            // The lots of the first sample lie aboard no lost ship.
            StringAssert.Contains(TacSimVaults.NoLostCargo, Desk.LostCargoShown);
            StringAssert.DoesNotContain("grade", Desk.LostCargoShown);
        }

        // ---- The cargo of a lost ship -------------------------------------------------------------------

        [Test]
        public void TheCargoOfALostShipIsBroughtInFromTheList_OnTheSecondPress()
        {
            LoseAShip();
            var into = Cargo["recover_into"][0];
            OpenVaults();
            StringAssert.Contains($"{Cargo.Str("lot")}, aboard the {VaultOf("lost_ship").Str("hull_name")}.", Desk.LostCargoShown);
            string label = $"BRING INTO {Named(into)}";
            Desk.LostCargoButtons(label)[0].onClick.Invoke();
            CollectionAssert.IsEmpty(_sent);
            StringAssert.Contains($"brings {What(Cargo)}, into {Named(into)}", Desk.LostCargoShown);
            Desk.LostCargoButtons($"CONFIRM {label}")[0].onClick.Invoke();
            CollectionAssert.AreEqual(new[] { $"@salvage/recover {Cargo.Str("lost_ship_id").Substring(1)}/{Cargo.Long("vault_id")}/{Cargo.Str("lot")}={into.Long("vault_id")}" }, _sent);
        }

        [Test]
        public void AnotherRoomAsksAgain_AndTheSameOneDoesNot()
        {
            LoseAShip();
            OpenVaults();
            void Walk(string id)
            {
                _server.Asked.Clear();
                _server.Deliver("room", $@"{{""id"":""{id}"",""name"":""Dock"",""desc"":[],""exits"":[],""contents"":[],""ambient"":{{}}}}");
                _server.Pass(0);
                Follow();
            }
            Walk("#50");
            Set(Cargo, @"{""can_recover"":false,""recover_into"":[],""recover_blocked_text"":""You stand at no port.""}");
            Walk("#50");
            CollectionAssert.DoesNotContain(_server.Asked, VaultsAsk);
            Walk("#51");
            CollectionAssert.Contains(_server.Asked, VaultsAsk);
            StringAssert.Contains("BRING IN: You stand at no port.", Desk.LostCargoShown);
            Assert.IsFalse(Desk.LostCargoButtons("BRING IN")[0].interactable);
        }

        [Test]
        public void EachVaultHasAButton_ALotElsewhereHasNone_AndNoneThatTheServerDidNotName()
        {
            LoseAShip();
            TacSimActCard[] Cards(string changes)
            {
                var row = Cargo.Clone();
                Set(row, changes);
                return TacSimVaults.LostCargoCards(BookFeed.List(row), JsonNode.Null).ToArray();
            }
            var into = Cargo["recover_into"][0];
            var two = Cards($@"{{""recover_into"":[{into.ToJson()},{{""vault_id"":9,""vault_name"":""hold""}}]}}")[0];
            CollectionAssert.AreEqual(new[] { $"BRING INTO {Named(into)}", "BRING INTO hold (#9)" }, two.Acts.Select(act => act.Label));
            StringAssert.Contains($"aboard a lost ship ({Cargo.Str("lost_ship_id")})", two.Text);
            CollectionAssert.AreEqual(new[] { "BRING IN: The server did not say where it can go." }, Cards(@"{""recover_into"":null}")[0].WhyOff());
            CollectionAssert.IsEmpty(Cards(@"{""lost_ship_id"":null}"));
        }

        [Test]
        public void EachThingInAVaultHasARowOfItsOwn()
        {
            var locker = Sample("port_finance_lost_ship.json")["vaults"]["rows"].AsArray().First(row => row.Str("kind") == "locker");
            var thing = locker["objects"]["rows"][0];
            var other = thing.Clone();
            Set(other, @"{""object_id"":""#99""}");
            locker["objects"]["rows"].Add(other);
            var cards = TacSimVaults.VaultCards(BookFeed.List(locker));
            Assert.AreEqual(3, cards.Count);
            Assert.IsFalse(cards[0].Acts.Exists(act => act.Label.StartsWith("WITHDRAW")));
            foreach (var (card, id) in new[] { (cards[1], thing.Str("object_id")), (cards[2], "#99") })
            {
                Assert.AreEqual($"It holds {thing.Str("object_name")} ({id}).", card.Text);
                Assert.AreEqual($"WITHDRAW {thing.Str("object_name")} ({id})", card.Acts.Single().Label);
            }
        }
    }
}
