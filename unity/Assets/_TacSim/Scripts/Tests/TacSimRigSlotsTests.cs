#if !UNITY_5_3_OR_NEWER
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>The six slots of a rig: their acts, what stands under each name, why one is off, and the keys.</summary>
    public sealed partial class TacSimPortFeedTests
    {
        private TacSimRigSlotsView SlotsView => (TacSimRigSlotsView)NewGround.PartOf(TacSimGroundPlace.Slots);
        private string[] Slots => SlotsView.Words.Split('\n');
        /// <summary>The numbers of the slots that are on.</summary>
        private string SlotsOn => string.Concat(SlotsView.Bar.Slots.Select((slot, i) => (slot.Act.IsOn, Key: i + 1)).Where(one => one.IsOn).Select(one => one.Key));
        private TacSimSlot DrillSlot => SlotsView.Bar.Slots[TacSimRigSlots.Drill];

        /// <summary>The ground with its real foot. The other places have boxes.</summary>
        private void TheFoot(JsonNode frame = null, double nowIc = 7_978) => TheNewGround(frame, nowIc, all: false);

        private static JsonNode DoingNow(JsonNode frame, string kind, string run = null, int slot = 1)
        {
            var rig = frame.Rig(slot);
            rig["doing"] = JsonNode.Parse($@"{{ ""kind"": ""{kind}"", ""started_ic"": 7978, ""due_ic"": 8938{(kind == "mine" ? @", ""k"": 1, ""cycles"": 4, ""ore"": ""metal ore""" : string.Empty)} }}");
            if (run != null) rig["run"] = JsonNode.Parse(run);
            rig["ask"] = JsonNode.Null;
            return frame;
        }

        private const string ACore = @"{ ""addr"": ""M165"", ""blind"": true, ""k"": 1, ""cycles"": 1 }";

        /// <summary>The server never loses a client here, so the client is told that it did.</summary>
        private void Loses(bool on = true)
        {
            var ws = _server.Client;
            _coord.Hud.BindWsClient(ws);
            typeof(MushWsClient).GetProperty("State").SetValue(ws, on ? MushWsConnectionState.Reconnecting : MushWsConnectionState.Online);
            foreach (var (field, value) in new[] { ("_isConnected", !on), ("_hasAttemptedConnect", true) })
                typeof(MushWsClient).GetField(field, System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic).SetValue(ws, value);
        }

        [Test]
        public void TheSixSlots_OfARigAtRest()
        {
            TheFoot();
            CollectionAssert.AreEqual(new[]
            {
                "1 Scan | 25 s", "2 Sound | 50 s [quietly]", "3 Mine metal ore | as many as fit", "4 Claims | the chart", "5 Unload | in the bay (off)", "6 Bring the rig in | the drive and 13 s",
            }, Slots);
            Assert.IsFalse(NewGround.PartOf(TacSimGroundPlace.GoesOn).Words.Length > 0, "what the slot says itself is not said again");
        }

        /// <summary>In the bay the ramp comes before the mast, and it opens nothing else of the drill.</summary>
        [Test]
        public void TheSixSlots_OfARigInTheBay()
        {
            TheFoot();
            Asks();
            PickRigTwo();
            var bay = PickedRigTwo();
            bay.Rig(2)["hopper_kg"] = JsonNode.FromLong(5_000);
            Maps2(bay);
            CollectionAssert.AreEqual(new[]
            {
                "1 Scan | 38 s", "2 Sound | 1:03 [quietly]", "3 Mine metal ore | as many as fit (off)", "4 Claims | the chart", "5 Unload | 5 t · 25 s", "6 Launch | 13 s",
            }, Slots);
            StringAssert.Contains("Rig 2 | Rig 2 is in the bay. It drills only on a pocket.", NewGround.PartOf(TacSimGroundPlace.GoesOn).Words);
            _sent.Clear();
            foreach (int key in new[] { 0, 4, 5 })
            {
                _coord.Hud.TriggerContextActionSlot(key);
                Status(2, "bay");
                Maps2(bay);
            }
            CollectionAssert.AreEqual(new[] { "+tv/2 scan go", "+tv/2 unload go", "+tv/2 launch go" }, _sent);
            bay.Rig(2)["hopper_kg"] = JsonNode.FromLong(0);
            Maps2(bay);
            Assert.AreEqual("5 Unload | empty (off)", Slots[4]);
            bay.Rig(2)["hopper_kg"] = JsonNode.Null;
            Maps2(bay);
            Assert.AreEqual("5 Unload | 25 s", Slots[4], "unknown takes nothing away, and is no 0");
        }

        /// <summary>What the server refuses while a rig works, by `busy_refusal`, `run_refusal` and `plan_holds`.</summary>
        [TestCase("drive", "4")]
        [TestCase("scan", "4")]
        [TestCase("sound", "4")]
        [TestCase("dump", "4")]
        [TestCase("recover", "4")]
        [TestCase("launch", "4")]
        [TestCase("mine", "124")]
        public void WhatARigDoes_TakesItsSlotsAway(string kind, string on)
        {
            TheFoot(DoingNow(TacSimGroundFrames.Site("rest"), kind));
            Assert.AreEqual(on, SlotsOn);
            Assert.AreEqual(on.Contains("2"), SlotsView.Bar.Slots[1].Beside.IsOn, "the quiet way is on and off with the other one");
            Maps2(DoingNow(TacSimGroundFrames.Site("rest"), "mine", ACore));
            Assert.AreEqual(("124", "3 Core | 0:40 left (off)"), (SlotsOn, Slots[2]), "a core from a pocket that nobody read");
            Maps2(TacSimGroundFrames.Site("plan"));
            // Between two steps of a plan the way home is open: the server takes it from a rig that has left a field, and does not say which one has.
            Assert.AreEqual(("46", "3 Mine metal ore | the plan mines (off)"), (SlotsOn, Slots[2]));
            Maps2(DoingNow(TacSimGroundFrames.Site("plan"), kind));
            Assert.AreEqual("4", SlotsOn, "and while a step of it runs nothing is");
        }

        [Test]
        public void TheTimeThatIsLeft_StandsUnderTheActThatRuns()
        {
            TheFoot(DoingNow(TacSimGroundFrames.Site("rest"), "recover"));
            Assert.AreEqual("6 Bring the rig in | 0:40 left (off)", Slots[5]);
            Frame(41f);
            Assert.AreEqual("6 Bring the rig in | finishing (off)", Slots[5]);
            Maps2(DoingNow(TacSimGroundFrames.Site("rest"), "launch"));
            Assert.AreEqual("6 Bring the rig in | 13 s (off)", Slots[5], "it is on the ramp");
            // The name is that of the ore that it drills, whichever tab is open.
            var run = DoingNow(TacSimGroundFrames.Site("rest"), "mine");
            run.Rig()["doing"]["ore"] = JsonNode.FromString("ice ore");
            Maps2(run);
            StringAssert.StartsWith("3 Mine ice ore | ", Slots[2]);
        }

        [Test]
        public void AnOpenField_TakesAllButTheWayHome()
        {
            TheFoot();
            Trade.Rigs.ReadField(JsonNode.Parse(@"{ ""rows"": [{ ""ordinal"": 1, ""port_name"": ""Ahuna Flank"" }] }"), JsonNode.Parse(@"{ ""aboard_docked_port_name"": ""Ahuna Flank"" }"));
            Frame();
            Assert.AreEqual("46", SlotsOn);
            Assert.IsFalse(SlotsView.Bar.Slots[1].Beside.IsOn);
            Assert.AreEqual("! Field 1 is open | Field 1 is being fought on Ahuna Flank. Surface work there waits until it settles.", NewGround.PartOf(TacSimGroundPlace.GoesOn).Words, "once, whole");
        }

        /// <summary>A run takes what is left, a core needs its whole room in the hopper and in the hold.</summary>
        [Test]
        public void TheRoom_ByTheTonne()
        {
            TheFoot();
            string Drill(JsonNode frame, int? hopper, int? hold)
            {
                frame.Rig()["hopper_kg"] = hopper == null ? JsonNode.Null : JsonNode.FromLong(12_000 - hopper.Value * 1_000);
                frame["site"]["hold"] = hold == null ? JsonNode.Null : JsonNode.Parse($@"{{ ""room_t"": {hold} }}");
                if (frame.Rig()["ask"].IsObject && hopper < 3) (frame.Rig()["ask"]["yes"], frame.Rig()["ask"]["full"]) = (JsonNode.Null, JsonNode.FromString("The hopper has less than 3 t of room: bring the rig in first (+tv/1 recover go)."));
                Maps2(frame);
                return $"{(DrillSlot.Act.IsOn ? "on" : "off")} {DrillSlot.Second}";
            }
            JsonNode Unread() => RigWith(TacSimGroundFrames.Site("rest"), "ores", "null");
            JsonNode Trial() => RigWith(TacSimGroundFrames.Trial("ask"), "ask", "null");
            foreach (bool isHold in new[] { false, true })
            {
                string[] Each(System.Func<JsonNode> frame) => new int?[] { 0, 1, 2, 3, null }.Select(room => Drill(frame(), isHold ? 12 : room, isHold ? room : 86)).ToArray();
                CollectionAssert.AreEqual(new[] { "off 0 t of room", "on 1 t of room", "on 2 t of room", "on as many as fit", "on as many as fit" }, Each(() => TacSimGroundFrames.Site("rest")), $"a run, hold {isHold}");
                CollectionAssert.AreEqual(new[] { "off one cycle", "off one cycle", "off one cycle", "on one cycle", "on one cycle" }, Each(Unread), $"a core, hold {isHold}");
                CollectionAssert.AreEqual(new[] { "off 30 s", "off 30 s", "off 30 s", "on 30 s", "on 30 s" }, Each(Trial), $"the trial site, hold {isHold}");
                CollectionAssert.AreEqual(new[] { "off 82%", "off 82%", "off 82%", "on 82%", "on 82%" }, Each(() => TacSimGroundFrames.Trial("ask")), $"deeper, hold {isHold}");
            }
        }

        /// <summary>Of an ore by name, always: without one the server picks.</summary>
        [Test]
        public void KeyThree_OfEachPocket()
        {
            TheFoot(RigWith(TacSimGroundFrames.Site("rest"), "ores", "null"));
            void Presses(params string[] lines)
            {
                _sent.Clear();
                Assert.AreEqual(lines.Length > 0, _coord.Hud.TriggerContextActionSlot(2));
                CollectionAssert.AreEqual(lines, _sent);
                Status(1, "out");
            }
            Assert.AreEqual("3 Core metal ore | one cycle", Slots[2], "nobody has read this pocket");
            Presses("+tv/1 mine metals go");
            Maps2(RigWith(TacSimGroundFrames.Site("rest"), "ores", "[]"));
            Presses();
            StringAssert.Contains("Rig 1 | Your reading of M165 is barren: nothing to mine here.", NewGround.PartOf(TacSimGroundPlace.GoesOn).Words);
            Maps2(RigWith(TacSimGroundFrames.Site("rest"), "ores", @"[""carbon"", ""volatiles""]"));
            Assert.AreEqual("3 Mine | as many as fit (off)", Slots[2]);
            StringAssert.Contains("Rig 1 | Pick an ore.", NewGround.PartOf(TacSimGroundPlace.GoesOn).Words);
            NewGround.PickOre("volatiles");
            Frame();
            Presses("+tv/1 mine volatiles go");
            // The block of somebody else: nobody tells who may mine there, so the server answers.
            var claimed = TacSimGroundFrames.Site("rest");
            claimed["site"]["claims"] = JsonNode.Parse(@"[{ ""letter"": ""M"", ""state"": ""held"", ""holder"": ""Aster"", ""yours"": false }]");
            claimed.Rig()["cell"] = JsonNode.Parse("[19, 22]");
            Maps2(claimed);
            Presses("+tv/1 mine metals go");
        }

        /// <summary>The slot and the card have one act: one line goes out, and both read `Sent`.</summary>
        [Test]
        public void TheKeyAndTheButton_GoDeeperOnce()
        {
            foreach (bool byKey in new[] { true, false })
            {
                if (!byKey) CloseClient();
                TheFoot(TacSimGroundFrames.Trial("ask"), 9_984);
                var card = (TacSimDrillCard)NewGround.PartOf(TacSimGroundPlace.Drill);
                Assert.AreEqual(("3 Go deeper | 82%", "Go deeper · 82%"), (Slots[2], card.GoButton.Says));
                float leave = card.LeaveButton.Root.anchoredPosition.x;
                if (byKey) Assert.IsTrue(_coord.Hud.TriggerContextActionSlot(2));
                else card.GoButton.Button.onClick.Invoke();
                CollectionAssert.AreEqual(new[] { "+tv/1 mine metals at=N241:5 go" }, _sent, "one press, and the line of the server");
                Frame();
                Assert.AreEqual(("3 Sent | 82%", "Sent"), (Slots[2], card.GoButton.Says));
                Assert.AreEqual(leave, card.LeaveButton.Root.anchoredPosition.x, "the other answer does not move under the mouse");
                _coord.Hud.TriggerContextActionSlot(2);
                card.GoButton.Button.onClick.Invoke();
                Assert.AreEqual(1, _sent.Count);
            }
        }

        /// <summary>A key does what its slot shows. What has come since the last draw the player has not seen.</summary>
        [Test]
        public void AKey_NeverDoesWhatItsSlotDoesNotShow()
        {
            TheFoot();
            Gets("site.map", TacSimGroundFrames.Trial("ask"));
            Assert.AreEqual("3 Mine metal ore | as many as fit", Slots[2]);
            Assert.IsFalse(_coord.Hud.TriggerContextActionSlot(2));
            CollectionAssert.IsEmpty(_sent);
            Frame();
            Assert.IsTrue(_coord.Hud.TriggerContextActionSlot(2));
            CollectionAssert.AreEqual(new[] { "+tv/1 mine metals at=N241:5 go" }, _sent);
            Assert.IsFalse(_coord.Hud.TriggerContextActionSlot(6) || _coord.Hud.TriggerContextActionSlot(7), "six slots");
        }

        [Test]
        public void WithoutAConnection_AllThatSendsIsOff_AndNothingMoves()
        {
            TheFoot(TacSimGroundFrames.Site("run"), 8_200);
            string Line() => NewGround.PartOf(TacSimGroundPlace.GoesOn).Words;
            StringAssert.StartsWith("Rig 1: Mining metal ore at M165, cycle 1 of 4 | 1:06 left | Mine, Drive,", Line());
            Loses();
            Frame();
            string was = Line();
            StringAssert.StartsWith("! No connection | Reconnecting. ", was);
            StringAssert.Contains("Nothing can be sent until then.", was);
            StringAssert.Contains("\nRig 1: Mining metal ore at M165, cycle 1 of 4 | 1:06 left", was);
            StringAssert.DoesNotContain("Stop the run ends it", was);
            CollectionAssert.AreEqual(new[] { 4 }, Enumerable.Range(1, 6).Where(key => SlotsView.Bar.ButtonOf(SlotsView.Bar.Slots[key - 1].Act.Id).State != TacSimKitState.Off));
            Frame(30f);
            Assert.AreEqual(("1:06 left", "3 Mine metal ore | 1:06 left (off)"), (Line().Split('|')[2].Trim(), Slots[2]), "the time stands where the connection was lost");
            Assert.IsFalse(_coord.Hud.TriggerContextActionSlot(0));
            CollectionAssert.IsEmpty(_sent);
            Loses(false);
            Frame();
            StringAssert.Contains("| 0:36 left |", Line());
            Assert.IsTrue(_coord.Hud.TriggerContextActionSlot(0));
        }

        [Test]
        public void WhileTheClockOfTheGameStands_NoTimeIsSaid()
        {
            TheFoot(TacSimGroundFrames.Site("run"), 8_200);
            var stopped = TacSimGroundFrames.Site("run");
            stopped["site"]["clock"] = JsonNode.Parse(@"{ ""now_ic"": 8200, ""rate"": 0 }");
            Maps2(stopped);
            CollectionAssert.AreEqual(new[] { "1 Scan", "2 Sound [quietly]", "3 Mine metal ore (off)", "4 Claims | the chart", "5 Unload | in the bay (off)", "6 Bring the rig in | the drive (off)" }, Slots);
            string line = NewGround.PartOf(TacSimGroundPlace.GoesOn).Words;
            StringAssert.StartsWith("Rig 1: Mining metal ore at M165, cycle 1 of 4 | The game clock stands. Mine, Drive,", line);
            Assert.AreEqual(1, line.Split("clock stands").Length - 1);
        }

        [Test]
        public void BeforeAnyMap_TheSlotsSayWhy()
        {
            TheFoot();
            Stage.Ground.Forget();
            Frame();
            Assert.AreEqual(("4", "The ground | Asking for the map."), (SlotsOn, NewGround.PartOf(TacSimGroundPlace.GoesOn).Words));
            Gets("site.map", TacSimGroundFrames.Refused);
            Frame();
            Assert.AreEqual($"The ground | {TacSimGroundFrames.Refused.Str("title")}", NewGround.PartOf(TacSimGroundPlace.GoesOn).Words);
        }

        /// <summary>Each line that a slot can send is one that the server knows, by the words in `port/tv.rs`.</summary>
        [Test]
        public void EverySlot_SendsACommandTheServerKnows()
        {
            string acts = System.Text.RegularExpressions.Regex.Match(System.IO.File.ReadAllText(TacSimDeadControlTests.RepoPath("crates/tacsim/src/port/tv.rs")), @"const ACT_WORDS: \[&str; \d+\] = \[(.*?)\];", System.Text.RegularExpressions.RegexOptions.Singleline).Groups[1].Value;
            var lines = new HashSet<string>();
            TheFoot();
            void Reads()
            {
                foreach (var slot in SlotsView.Bar.Slots)
                    foreach (var act in new[] { slot.Act, slot.Beside }.Where(act => act?.Command != null)) lines.Add(act.Command);
            }
            foreach (var frame in new[] { TacSimGroundFrames.Site("rest"), TacSimGroundFrames.Site("run"), TacSimGroundFrames.Trial("ask"), RigWith(TacSimGroundFrames.Trial("ask"), "ask", "null"), RigWith(TacSimGroundFrames.Site("rest"), "ores", "null") })
            {
                Maps2(frame);
                Reads();
            }
            Asks();
            PickRigTwo();
            var loaded = PickedRigTwo();
            loaded.Rig(2)["hopper_kg"] = JsonNode.FromLong(5_000);
            Maps2(loaded);
            Reads();
            CollectionAssert.AreEquivalent(new[]
            {
                "+tv/1 scan go", "+tv/1 sound go", "+tv/1 sound quiet go", "+tv/1 mine metals go", "+tv/1 mine metals at=N241:5 go", "+tv/1 recover go",
                "+tv/2 scan go", "+tv/2 sound go", "+tv/2 sound quiet go", "+tv/2 unload go", "+tv/2 launch go",
            }, lines);
            foreach (string line in lines) StringAssert.Contains($"\"{line.Split(' ')[1]}\"", acts, line);
        }

        /// <summary>The names and the second lines in the letters of the client: none is cut, in no state.</summary>
        [Test]
        public void EveryNameAndEverySecondLine_StandsWhole()
        {
            FontFile strong = new FontFile("IBMPlexSans-SemiBold"), figures = new FontFile("IBMPlexMono-Regular");
            const float pad = 9f, cap = TacSimKitCap.Size + 6f;
            var ever = new[]
            {
                (new[] { "Scan", "Sent" }, new[] { "25 s", "38 s" }), (new[] { "Sound", "Sent" }, new[] { "50 s", "1:03" }),
                (new[] { "Mine metal ore", "Mine carbon ore", "Mine strategic ore", "Go deeper", "Core" }, new[] { TacSimRigSlots.AsMany, TacSimRigSlots.OneCycle, TacSimRigSlots.ThePlanMines, "2 t of room", "up to 92%", "1 h 05 m left" }),
                (new[] { "Claims" }, new[] { TacSimRigSlots.TheChart }), (new[] { "Unload" }, new[] { TacSimGroundWords.InTheBay, "12 t · 25 s", "0.4 t · 25 s", "0:20 left" }),
                (new[] { "Bring the rig in", "Launch" }, new[] { $"{TacSimRigSlots.TheDrive} and 13 s", "12:20 left" }),
            };
            for (int i = 0; i < ever.Length; i++)
            {
                foreach (string name in ever[i].Item1) Assert.LessOrEqual(strong.Width(name, 13) + 2f * pad + cap, TacSimRigSlots.Shares[i], name);
                foreach (string second in ever[i].Item2) Assert.LessOrEqual(figures.Width(second, 12) + 2f * pad, TacSimRigSlots.Shares[i], second);
            }
            Assert.AreEqual(TacSimSlotBar.Width, TacSimRigSlots.Shares.Sum() + 5f * TacSimSlotBar.Gap);
            Assert.LessOrEqual(figures.Width("1:03", 12) + 8f + strong.Width("quietly", 12) + 16f + 2f * pad, TacSimRigSlots.Shares[1], "the quiet way stands beside the time");
        }
    }
}
#endif
