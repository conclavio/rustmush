using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The accounts and people that the boxes of the money offer. The boxes of an operation have the same, and their tests hold what was taken out of there.</summary>
    [TestFixture]
    internal sealed class TacSimAccountPicksTests
    {
        private static JsonNode Account(long id, string organization = "null", string name = "null", string instrument = "tacsim.credit") =>
            JsonNode.Parse($@"{{""id"":{id},""name"":""A{id}"",""organization_id"":{organization},""organization_name"":{name},""instrument"":""{instrument}"",""available_minor"":150,""available_text"":""150 x""}}");
        private static readonly JsonNode Accounts = BookFeed.List(Account(43), Account(47, "30", @"""Larkline"""), Account(48, "0", "null"), Account(51, instrument: "scrip"), JsonNode.Parse(@"{""instrument"":""tacsim.credit""}"));
        private static readonly JsonNode Parties = JsonNode.Parse(@"{""rows"":[{""leader"":{""id"":""#2"",""name"":""Ann""},""members"":[{""id"":""#2"",""name"":""Ann""},{""id"":""#3"",""name"":""Bob""},{""id"":""#5"",""name"":""Eve""}],""invited"":[{""id"":""#4"",""name"":""Cid""}]}]}");

        private static string Shown(IEnumerable<TacSimKitPickGroup> groups) => string.Join(" | ", groups.Select(group => $"{group.Head}: {string.Join(", ", group.Rows.Select(row => $"{row.Id} {row.Words}"))}"));

        /// <summary>The player is in the party too, and offers nothing to themselves. Who stands in the room is not in the party a second time, and who is only invited is in none.</summary>
        [Test]
        public void EachOne_IsOfferedOnce_InTheirFirstGroup()
        {
            var groups = TacSimAccountPicks.People("Nobody", Accounts, Parties, new[] { ("#9", "Zoe"), ("#3", ""), ("#7", "Dan") }, "#2");
            Assert.AreEqual(": none Nobody | People here: #3 Bob, #7 Dan, #9 Zoe | Your party: #5 Eve | Organizations: org:30 Larkline, org:0 org:0 | Other: type Type a number", Shown(groups));
            Assert.AreEqual("#9", groups[1].Rows[2].Aside, "the number beside a name");
            Assert.IsNull(groups[3].Rows[1].Aside, "and only once for one that has no name");
        }

        [Test]
        public void WithoutAnybody_OneCanStillBeTyped() =>
            Assert.AreEqual("Other: type Type a number", Shown(TacSimAccountPicks.People(null, JsonNode.Null, JsonNode.Null, Array.Empty<(string, string)>(), null)));

        [Test]
        public void AnAccountOfAnotherInstrument_IsNoneOfThese()
        {
            string[] Of(string instrument, string except = null) => TacSimAccountPicks.OfInstrument(Accounts, instrument, except).Select(one => TacSimAccountPicks.Number(one, "id")).ToArray();
            CollectionAssert.AreEqual(new[] { "43", "47", "48" }, Of("tacsim.credit"));
            CollectionAssert.AreEqual(new[] { "47", "48" }, Of("tacsim.credit", "43"));
            CollectionAssert.AreEqual(new[] { "51" }, Of("scrip"));
            CollectionAssert.IsEmpty(Of(null));
            Assert.AreEqual(("1.50 cr free", "150 x free"), (TacSimAccountPicks.FreeOn(TacSimAccountPicks.AccountOf(Accounts, "43")), TacSimAccountPicks.FreeOn(TacSimAccountPicks.AccountOf(Accounts, "51"))));
        }

        /// <summary>The last view of the room says who is there. People of the station, things and the player are not offered.</summary>
        [Test]
        public void ThePeopleHere_AreThePlayersInTheRoom_WithoutTheReader()
        {
            using var stage = new ScreenStage(new ScreenPicture { Id = "people-here" });
            stage.Hud.BindWsClient(stage.Server.Client);
            stage.Pass(ScreenStage.SettleMs);
            string me = stage.Hud.OwnId;
            Assert.IsNotEmpty(me);
            JsonNode Ids(string[] players) => JsonNode.Parse("[" + string.Join(",", players.Select(id => $@"""{id}""")) + "]");
            JsonNode Room(params string[] players)
            {
                var room = stage.Parts["rooms"]["exchange"].Clone();
                room["contents"] = JsonNode.Parse($@"[{{""id"":""{me}"",""name"":""Me""}},{{""id"":""#71"",""name"":""Bix""}},{{""id"":""#72"",""name"":""A keeper""}},{{""id"":""#73"",""name"":""Corva""}}]");
                room["ambient"]["occupants"]["players"] = Ids(players);
                return room;
            }
            void Hears(JsonNode room)
            {
                stage.Tell("room", room);
                stage.Pass(ScreenStage.SettleMs);
            }
            Hears(Room(me, "#73", "#71"));
            CollectionAssert.AreEqual(new[] { ("#71", "Bix"), ("#73", "Corva") }, stage.Hud.PeopleHere);
            // Somebody came in, and the room itself is not sent again for that.
            var people = JsonNode.Parse($@"{{""rooms"":[{{""room_id"":""{stage.Parts["rooms"]["exchange"].Str("id")}"",""contents"":[{{""id"":""#73"",""name"":""Corva""}},{{""id"":""#74"",""name"":""Ivo""}}],""occupants"":{{""players"":[""#73"",""#74""]}}}}]}}");
            stage.Push("tacsim.people", people);
            stage.Pass(ScreenStage.SettleMs);
            CollectionAssert.AreEqual(new[] { ("#73", "Corva"), ("#74", "Ivo") }, stage.Hud.PeopleHere);
            Hears(Room(me));
            CollectionAssert.IsEmpty(stage.Hud.PeopleHere);
            Hears(Room("#73"));
            stage.Hud.ResetSessionState();
            CollectionAssert.IsEmpty(stage.Hud.PeopleHere, "another character reads the room anew");
        }
    }
}
