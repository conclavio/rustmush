using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;
using static TacSim.Tests.TalkPress;

namespace TacSim.Tests
{
    /// <summary>
    /// The marks over people, `tacsim.marks` (doc 53 unit CL.14b), from the server's own sample. The tests of the
    /// web and the terminal hold the same file.
    /// </summary>
    public class TacSimMarksTests
    {
        private static JsonNode Sample()
        {
            string dir = TestContext.CurrentContext.TestDirectory;
            while (!string.IsNullOrEmpty(dir))
            {
                string path = Path.Combine(dir, "web", "src", "lib", "fixtures", "port", "tacsim_marks.json");
                if (File.Exists(path)) return JsonNode.Parse(File.ReadAllText(path));
                dir = Path.GetDirectoryName(dir);
            }
            Assert.Fail("tacsim_marks.json was not found above the test directory");
            return null;
        }

        private static void Deliver(TacSimGameCoordinator coord, string feed, JsonNode data) =>
            typeof(TacSimGameCoordinator)
                .GetMethod("HandleServerPanelUpdated", BindingFlags.NonPublic | BindingFlags.Instance)
                .Invoke(coord, new object[] { feed, data });

        [Test]
        public void EachPersonHasTheirMark_AndTheTalkWindowSendsItsCommand()
        {
            var root = new GameObject("Marks");
            try
            {
                var coord = root.AddComponent<TacSimGameCoordinator>();
                var hudGo = new GameObject("Hud");
                hudGo.transform.SetParent(root.transform, false);
                coord.Hud = hudGo.AddComponent<TacSimHudController>();
                coord.EnsureSubsystems();
                var sent = new List<string>();
                coord.Hud.OnCommandSubmitted += sent.Add;

                var data = Sample();
                string roomId = data.Str("room_id", string.Empty);
                var marks = MushProtocol.ParseQuestMarkers(data["marks"]);
                CollectionAssert.AreEquivalent(new[] { "!", "$", "#", "#", "#" }, marks.Select(m => m.Symbol).ToArray());

                MushRoomView View(string id, MushNpcQuestMarker only = null)
                {
                    var rv = new MushRoomView
                    {
                        Id = id,
                        Name = "The Slack Line",
                        Atlas = new AtlasRoomAmbient { Pack = "neighborhood.ceres_freeport", Entry = "room.c05_registry" }
                    };
                    foreach (var mark in only == null ? marks : new List<MushNpcQuestMarker> { only })
                    {
                        rv.Contents.Add(new MushObjRef { Id = mark.NpcId, Name = mark.NpcName });
                        rv.NpcIds.Add(mark.NpcId);
                    }
                    return rv;
                }

                coord.SimulateServerRoomViewForTests(View(roomId));
                Assert.AreEqual(0, coord.StationWorld.ActiveQuestMarkerCount, "a room view carries no marks");
                Deliver(coord, "tacsim.marks", data);
                foreach (var mark in marks)
                    Assert.AreEqual(mark.Symbol, coord.StationWorld.GetNpcQuestMarker(mark.NpcId)?.Symbol, mark.NpcName);

                // A quest frame says nothing of marks and takes none away.
                Deliver(coord, "tacsim.quests", JsonNode.Parse(@"{ ""schema"": 1 }"));
                Assert.AreEqual(marks.Count, coord.Hud.QuestJournal.RoomMarkers.Count);

                var hire = marks.First(m => m.Marker == "crew_hire");
                var traveler = marks.First(m => m.Marker == "passenger");
                foreach (var (mark, label) in new[] { (hire, "Crew terms"), (traveler, "Ask for a fare") })
                {
                    Assert.IsNotEmpty(mark.Command);
                    coord.Hud.ShowDetailModal(mark.NpcName, "At the bar", npcName: mark.NpcName);
                    Assert.IsTrue(coord.Hud.DetailModalButton(label) != null && PressInTalk(coord.Hud, label), mark.NpcName);
                    Assert.AreEqual(mark.Command, sent.Last());
                }

                // Their card has the server's line and the act of the mark, and no quest (B-569).
                foreach (var (mark, act, sign) in new[] { (hire, "Crew terms", TacSimMark.Crew), (traveler, "Ask fare", TacSimMark.Passenger) })
                {
                    var who = coord.StationWorld.GetActiveRoomTargetables().Single(w => w.actorId == mark.NpcId);
                    coord.Player.transform.position = who.transform.position + Vector3.forward * 2f;
                    coord.Player.SelectTarget(who);
                    var frame = coord.Hud.TargetFrame;
                    Assert.AreEqual((sign, mark.QuestTitle), (frame.Card.Mark, frame.Card.Line));
                    CollectionAssert.AreEqual(new[] { "Talk", act, "Look" }, frame.ActWords);
                    sent.Clear();
                    Assert.IsTrue(frame.Press(act));
                    CollectionAssert.AreEqual(new[] { mark.Command }, sent);
                }

                // The list of who is here calls neither of them a quest, and its button talks to them.
                var directory = coord.Hud.OpsDirectory;
                directory.SetOpen(true);
                directory.SelectTab(OpsDirectoryTab.RoomPresence);
                foreach (var mark in new[] { hire, traveler })
                {
                    directory.UpdateLiveRoom(View(roomId, mark), TacSimActiveStage.StationWalk);
                    StringAssert.Contains($"[{mark.Symbol}]", directory.FirstPresenceRowLabel);
                    StringAssert.Contains(mark.QuestTitle, directory.FirstPresenceRowLabel);
                    StringAssert.DoesNotContain("QUEST", directory.FirstPresenceRowLabel);
                    Assert.AreEqual("COMMS", directory.FirstPresenceRowButtonLabel);
                    Assert.AreEqual(0, directory.HighlightedQuestPresenceRowCount);
                }

                // The marks of one room never go with another.
                coord.SimulateServerRoomViewForTests(View("#7"));
                Assert.AreEqual(0, coord.Hud.QuestJournal.RoomMarkers.Count);
                Assert.AreEqual(0, coord.StationWorld.ActiveQuestMarkerCount);
                // Back here they are drawn again, and the server sends no new frame.
                coord.SimulateServerRoomViewForTests(View(roomId));
                Assert.AreEqual(marks.Count, coord.StationWorld.ActiveQuestMarkerCount);
            }
            finally
            {
                Object.DestroyImmediate(root);
            }
        }
    }
}
