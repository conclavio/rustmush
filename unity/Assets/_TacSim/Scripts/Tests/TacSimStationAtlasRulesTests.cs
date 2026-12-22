using System;
using System.Collections.Generic;
using System.IO;
using NUnit.Framework;
using TacSim.Core;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// The stories of `web/src/lib/content/station-atlas-rules.test.ts`. The rules follow
    /// `crates/mush-atlas/src/validate.rs`, which judges the shipped packs clean.
    /// </summary>
    [TestFixture]
    public sealed class TacSimStationAtlasRulesTests
    {
        private static readonly string[] Wings = { "market_wing", "dock_airlock", "repair_bay", "hab_quarters" };

        private static JsonNode Ceres() => TacSimStationTestGround.Shipped("atlas/neighborhood.ceres_freeport.json");
        private static JsonNode Lane() => TacSimStationTestGround.Shipped("lane/ceres_phobos.json");

        private static List<KeyValuePair<string, JsonNode>> Shipped()
        {
            var files = Directory.GetFiles(Path.Combine(TacSimStationTestGround.ContentDir(), "atlas"), "neighborhood.*.json");
            Array.Sort(files, StringComparer.Ordinal);
            var packs = new List<KeyValuePair<string, JsonNode>>();
            foreach (string f in files)
                packs.Add(new KeyValuePair<string, JsonNode>(Path.GetFileName(f), JsonNode.Parse(File.ReadAllText(f))));
            Assert.GreaterOrEqual(packs.Count, 17);
            return packs;
        }

        private static ContentStudioCatalog LaneCatalog()
        {
            var ports = JsonNode.NewArray();
            foreach (var kv in Lane()["entries"].AsObject())
            {
                if (kv.Value.Str("kind") != "port") continue;
                var port = JsonNode.NewObject();
                port["id"] = JsonNode.FromString(kv.Key);
                foreach (string field in new[] { "venue", "location", "area", "gallery", "rooms" })
                    if (kv.Value["def"].ContainsKey(field)) port[field] = kv.Value["def"][field];
                ports.Add(port);
            }
            var catalog = JsonNode.NewObject();
            catalog["ports"] = ports;
            return ContentStudioCatalog.Parse(catalog);
        }

        private static List<string> Errors(JsonNode doc, string butRoom = null)
        {
            var found = new List<string>();
            foreach (var i in TacSimStationLayoutModel.Validate(TacSimStationLayoutModel.ParseBlueprint(doc)))
                if (i.IsError && !(i.Code == "no_public_way" && i.FocusId == butRoom)) found.Add(i.Code + " " + i.Message);
            return found;
        }

        private static StationRoomInfo Room(JsonNode doc, string id) =>
            TacSimStationLayoutModel.ParseBlueprint(doc).Rooms.Find(r => r.Id == id);

        [Test]
        public void ShippedStations_HaveNoErrorAreReadyAndComeBackUnchanged()
        {
            var warned = new List<string>();
            foreach (var pack in Shipped())
            {
                CollectionAssert.IsEmpty(Errors(pack.Value), pack.Key);
                foreach (var catalog in new[] { null, LaneCatalog() })
                {
                    Assert.IsTrue(TacSimStationReleaseGateModel.AnalyzeReleaseGate(pack.Value, catalog).ReadyForRelease, pack.Key);
                    Assert.AreSame(pack.Value, TacSimStationReleaseGateModel.HealStationFull(pack.Value, catalog).Doc, pack.Key);
                }
                Assert.AreSame(pack.Value, TacSimStationAutoLayoutModel.AutoPackAndRepairGeometry(pack.Value).Doc, pack.Key);
                var issues = TacSimStationLayoutModel.Validate(TacSimStationLayoutModel.ParseBlueprint(pack.Value));
                if (issues.Exists(i => i.Code == "no_public_way")) warned.Add(pack.Key);
            }
            // No dock opens on these: an access point leads in, and only the server sees that.
            CollectionAssert.AreEqual(
                new[]
                {
                    "neighborhood.kirkwood_depot.json",
                    "neighborhood.malapert_exchange.json",
                    "neighborhood.mercury_relay.json",
                },
                warned);
        }

        [TestCase("outside_hull")]
        [TestCase("room_budget")]
        [TestCase("invalid_exit_mode")]
        [TestCase("unlocked_restricted_room")]
        [TestCase("dangling_feature_room")]
        [TestCase("room_overlap")]
        [TestCase("room_overlap", true)]
        [TestCase("unknown_kind")]
        [TestCase("lore_budget")]
        public void ReleaseGate_RefusesWhatTheAtlasRefuses(string code, bool polygon = false)
        {
            var doc = Ceres();
            JsonNode Def(string id) => doc["entries"][id]["def"];
            if (code == "outside_hull") Def("room.c07_exchange")["footprint"]["rect"] = JsonNode.Parse("[[0, 0], [10, 10]]");
            if (code == "room_budget") Def("neighborhood")["room_budget"]["maximum"] = JsonNode.FromLong(3);
            if (code == "invalid_exit_mode") Def("exit.c03_c14")["portal"]["mode"] = JsonNode.FromString("lift");
            if (code == "unlocked_restricted_room") Def("room.c03_arrivals")["access"] = JsonNode.FromString("restricted");
            if (code == "dangling_feature_room") Def("feature.counter_c07")["room"] = JsonNode.FromString("room.gone");
            // The walkability tool sees rectangles only, so no pair of its own names the polygon's lap.
            if (polygon)
                Def("room.c03_arrivals")["footprint"] = JsonNode.Parse(@"{""polygon"":[[110,140],[145,140],[145,165],[110,165]]}");
            else if (code == "room_overlap")
                Def("room.c03_arrivals")["footprint"]["rect"] = Def("room.c04_concourse")["footprint"]["rect"].Clone();

            if (code == "unknown_kind") doc["entries"]["feature.counter_c07"]["kind"] = JsonNode.FromString("chamber");
            if (code == "lore_budget")
                doc["entries"]["lore.long"] = JsonNode.Parse(
                    @"{""kind"":""lore"",""def"":{""tag"":""long"",""entries"":[""" + new string('x', 16 * 1024) + @"""]}}");

            Assert.IsTrue(Errors(doc).Exists(e => e.StartsWith(code + " ", StringComparison.Ordinal)));
            Assert.IsFalse(TacSimStationReleaseGateModel.AnalyzeReleaseGate(doc).ReadyForRelease);
        }

        [Test]
        public void AutoArrange_KeepsTheHullAndTheRoomSizesOrMovesNothing()
        {
            int tidied = 0;
            foreach (var pack in Shipped())
            {
                var before = TacSimStationLayoutModel.ParseBlueprint(pack.Value);
                foreach (var deck in before.Decks)
                {
                    var next = TacSimStationAutoLayoutModel.AutoArrangeDeck(pack.Value, deck.Index, out int moved, out string error);
                    if (error.Length > 0)
                    {
                        Assert.AreSame(pack.Value, next, pack.Key);
                        Assert.AreEqual(0, moved);
                        continue;
                    }
                    tidied += moved;
                    CollectionAssert.IsEmpty(Errors(next), $"{pack.Key} deck {deck.Index}");
                    foreach (var room in before.Rooms)
                    {
                        var now = Room(next, room.Id);
                        Assert.AreEqual(room.X1 - room.X0, now.X1 - now.X0, 0.02f, room.Id);
                        Assert.AreEqual(room.Y1 - room.Y0, now.Y1 - now.Y0, 0.02f, room.Id);
                    }
                }
            }
            Assert.Greater(tidied, 0);
        }

        [Test]
        public void MovedRoom_CarriesItsCounter()
        {
            var doc = Ceres();
            var room = Room(doc, "room.c07_exchange");
            var next = TacSimStationLayoutModel.UpdateRoomRect(doc, room.Id, room.X0 + 5f, room.Y0 - 5f, room.X1 + 5f, room.Y1 - 5f);
            var from = doc["entries"]["feature.counter_c07"]["def"]["polyline"][0];
            var to = next["entries"]["feature.counter_c07"]["def"]["polyline"][0];
            Assert.AreEqual(from[0].AsDouble() + 5, to[0].AsDouble(), 1e-6);
            Assert.AreEqual(from[1].AsDouble() - 5, to[1].AsDouble(), 1e-6);
        }

        [Test]
        public void StampWing_UsesFreeGroundOrRefuses()
        {
            int stamped = 0, refused = 0;
            foreach (var pack in Shipped())
            {
                var bp = TacSimStationLayoutModel.ParseBlueprint(pack.Value);
                foreach (var deck in bp.Decks)
                {
                    var anchor = bp.Rooms.Find(r => r.FloorIndex == deck.Index && r.Access != "restricted");
                    if (anchor == null) continue;
                    foreach (string kind in Wings)
                    {
                        var res = TacSimStationAutoLayoutModel.StampWingTemplate(pack.Value, deck.Index, kind, anchor.Id);
                        if (res.Error.Length > 0)
                        {
                            Assert.AreSame(pack.Value, res.Doc, pack.Key);
                            refused++;
                            continue;
                        }
                        CollectionAssert.IsEmpty(Errors(res.Doc), $"{pack.Key} deck {deck.Index} {kind}");
                        stamped++;
                    }
                }
            }
            Assert.Greater(stamped, 0);
            Assert.Greater(refused, 0);
        }

        [Test]
        public void DuplicateRoom_UsesFreeGroundOrRefuses()
        {
            int copied = 0, refused = 0;
            foreach (var pack in Shipped())
            {
                foreach (var room in TacSimStationLayoutModel.ParseBlueprint(pack.Value).Rooms)
                {
                    var next = TacSimStationLayoutModel.DuplicateRoom(pack.Value, room.Id, out string copyId, out string error);
                    if (copyId.Length == 0)
                    {
                        Assert.IsNotEmpty(error, room.Id);
                        Assert.AreSame(pack.Value, next);
                        refused++;
                        continue;
                    }
                    // The copy has no exit yet: that is for the author to add.
                    CollectionAssert.IsEmpty(Errors(next, copyId), $"{pack.Key} {room.Id}");
                    copied++;
                }
            }
            Assert.Greater(copied, 0);
            Assert.Greater(refused, 0);
        }

        [Test]
        public void AddExit_LocksANewWayIntoARestrictedRoom()
        {
            var doc = Ceres();
            var secret = TacSimStationLayoutModel.ParseBlueprint(doc).Rooms.Find(r => r.Access == "restricted");
            var open = TacSimStationLayoutModel.ParseBlueprint(doc).Rooms.Find(r => r.Access != "restricted");
            var next = TacSimStationLayoutModel.AddExit(doc, open.Id, secret.Id, out string exitId);
            Assert.AreEqual("staff", next["entries"][exitId]["def"].Str("lock"));
        }

        [Test]
        public void RemoveRoom_TakesTheCounterAndTheViewAsksFirst()
        {
            var doc = Ceres();
            var next = TacSimStationLayoutModel.RemoveRoom(doc, "room.c07_exchange");
            StringAssert.DoesNotContain("room.c07_exchange", next.ToJson());
            Assert.IsFalse(next["entries"].ContainsKey("feature.counter_c07"));

            string told = string.Join("; ", TacSimStationLayoutModel.RoomRemovalWarnings(
                TacSimStationLayoutModel.ParseBlueprint(doc), null,
                TacSimStationTestGround.Shipped("cast/ceres_freeport.json"), Lane(), "room.c07_exchange"));
            StringAssert.Contains("1 feature(s) go with it", told);
            StringAssert.Contains("port roles left without a room: exchange", told);

            var host = new GameObject("RemoveRoomHost");
            try
            {
                JsonNode committed = null;
                var view = new TacSimStationLayoutView(host.transform, null, (d, _) => committed = d, _ => { });
                view.Refresh(doc, LaneCatalog(), "room.c07_exchange");
                view.TriggerDeleteSelectedRoom();
                Assert.IsNull(committed, "the first press only says what goes");
                view.TriggerDeleteSelectedRoom();
                Assert.IsFalse(committed["entries"].ContainsKey("room.c07_exchange"));
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        [Test]
        public void RoomThatChangesDeck_TurnsItsStairIntoADoorAndBack()
        {
            var doc = Ceres();
            var r = Room(doc, "room.c14_dockmaster");
            JsonNode Portal(JsonNode d) => d["entries"]["exit.c03_c14"]["def"]["portal"];
            Assert.AreEqual("stair", Portal(doc).Str("mode"));

            var up = TacSimStationLayoutModel.UpdateRoomRect(doc, r.Id, r.X0, r.Y0, r.X1, r.Y1, 1);
            Assert.AreEqual("door", Portal(up).Str("mode"));
            Assert.IsFalse(Portal(up).ContainsKey("dz_m"));

            var down = TacSimStationLayoutModel.UpdateRoomRect(up, r.Id, r.X0, r.Y0, r.X1, r.Y1, 0);
            Assert.AreEqual("stair", Portal(down).Str("mode"));
            Assert.AreEqual(-6, Portal(down).Double("dz_m"));
            CollectionAssert.IsEmpty(Errors(down));
        }

        [Test]
        public void RebalancePlan_SparesRestrictedRoomsAndOtherPacks()
        {
            var station = TacSimStationTestGround.Give(JsonNode.Parse(@"{
                ""manifest"": { ""id"": ""neighborhood.hub"", ""version"": 1, ""kind"": ""neighborhood"" },
                ""entries"": {
                    ""structure.hub"": { ""kind"": ""structure"", ""def"": { ""floors"": [{ ""index"": 0, ""name"": ""Main"", ""z_offset_m"": 0 }] } },
                    ""room.authority"": { ""kind"": ""room"", ""def"": { ""name"": ""Authority"", ""access"": ""restricted"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[0, 0], [10, 10]] } } },
                    ""room.market"": { ""kind"": ""room"", ""def"": { ""name"": ""Market"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[10, 0], [30, 20]] } } },
                    ""room.berth"": { ""kind"": ""room"", ""def"": { ""name"": ""Berth"", ""surface"": { ""floor"": [""structure.hub"", 0] }, ""footprint"": { ""rect"": [[30, 0], [50, 20]] } } },
                    ""item.kiosk"": { ""kind"": ""item"", ""def"": { ""name"": ""Kiosk"", ""room"": ""room.market"" } }
                }
            }"));
            string Npc(string pack, string id, string room) =>
                $@"{{ ""pack_id"": ""{pack}"", ""entry_id"": ""{id}"", ""name"": ""{id}"", ""tier"": ""major"", ""room_pack"": ""neighborhood.hub"", ""room"": ""{room}"" }}";
            StudioOccupancyRebalancePlan Plan(params string[] npcs) =>
                TacSimStationOccupancyModel.PlanOccupancyRebalance(
                    TacSimStationLayoutModel.ParseBlueprint(station),
                    ContentStudioCatalog.Parse(JsonNode.Parse("{ \"npcs\": [" + string.Join(",", npcs) + "] }")));

            Assert.AreEqual(0, Plan(Npc("tacsim.cast.hub", "npc.a", "room.authority"), Npc("tacsim.cast.hub", "npc.b", "room.authority")).Moves.Count);
            Assert.AreEqual(0, Plan(Npc("tacsim.crew.hub", "npc.a", "room.berth"), Npc("tacsim.crew.hub", "npc.b", "room.berth")).Moves.Count);
            var own = Plan(Npc("tacsim.cast.hub", "npc.a", "room.berth"), Npc("tacsim.cast.hub", "npc.b", "room.berth"));
            Assert.AreEqual(1, own.Moves.Count);
            Assert.AreEqual("room.market", own.Moves[0].ToRoomId);
            Assert.AreEqual("major", own.Moves[0].NpcTier);
        }
    }
}
