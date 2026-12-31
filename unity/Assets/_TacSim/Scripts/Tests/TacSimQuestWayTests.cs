using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    /// <summary>
    /// Every quest of the packs, step by step, wherever the player can be: its page leads on, by an act that does something or by words
    /// that say how it goes on here or what is waited for.
    /// </summary>
    [TestFixture]
    public sealed class TacSimQuestWayTests
    {
        private const string Ceres = "neighborhood.ceres_freeport", Stickney = "neighborhood.stickney_yards";
        private const string Exchange = "room.c07_exchange", Chandlery = "room.c08_chandlery", Registry = "room.c05_registry", Slack = "room.c10_slack_line", Receiving = "room.p07_receiving";
        private const string Haul = QuestFrames.Metals, Sell = "quest.guide_07_sell_mined_ore", Readings = "quest.qureshi_first_readings", Jar = "quest.dov_smelling_salt", Stores = "quest.guide_02_provisions_fuel";

        /// <summary>Where a person stands, by the id that the samples give them.</summary>
        private static readonly Dictionary<string, string> RoomOfPerson = new Dictionary<string, string>
        {
            ["#316"] = "room.c03_arrivals", ["#318"] = Registry, ["#326"] = Exchange, ["#401"] = Receiving, ["#317"] = Chandlery, ["#325"] = Slack, ["#808"] = "room.c01_berth_gallery",
        };

        // ---- The server ---------------------------------------------------------------------------------------

        private static string PortOf(string room) => room.StartsWith("room.p", StringComparison.Ordinal) ? "stickney" : "ceres";
        private static JsonNode Text(string words) => JsonNode.FromString(words);
        private static bool InPerson(JsonNode step) => step["objective"].Str("kind") is "contact" or "passenger" or "observation";

        /// <summary>
        /// The quest as `build_quests_payload` of the server sends it: the room of the next step, or the one where the first is recorded, or
        /// that of the person who takes it in, and what each step counts.
        /// </summary>
        /// <param name="met">The first step that is not recorded is met.</param>
        /// <param name="stage">Of a step that has stages, such as `buy` of a run.</param>
        private static JsonNode Said(string pack, string entry, int recorded, bool met, string room, string stage)
        {
            var row = QuestFrames.InHand(pack, entry, recorded, met ? 1 : 0);
            var steps = row["checkpoints"].AsArray();
            string taker = RoomOfPerson[row.Str("turn_in_id")];
            bool takerHere = room == taker, all = recorded == steps.Count, guided = row.Str("category") == "guided";
            for (int i = recorded; i < steps.Count; i++)
            {
                var asks = steps[i]["objective"];
                string kind = asks.Str("kind");
                if (kind == "market_sale") steps[i]["progress"] = Counts(0, asks.Int("quantity"), 0, null);
                else if (kind == "trade") steps[i]["progress"] = stage == "buy" || i > recorded ? Counts(0, asks.Int("quantity"), 0, "buy") : Counts(0, asks.Int("quantity"), 0, "sell");
                else if (kind == "works_order") steps[i]["progress"] = Counts(0, asks.Int("runs"), stage == "order" ? 0 : asks.Int("runs"), stage);
            }
            string next = taker;
            bool anywhere = false;
            if (!all)
            {
                var first = steps[recorded];
                anywhere = guided && !InPerson(first);
                var toDo = !met ? first : recorded + 1 < steps.Count && !InPerson(first) && !InPerson(steps[recorded + 1]) ? steps[recorded + 1] : null;
                next = toDo?.Str("room_entry") ?? (anywhere ? taker : first.Str("room_entry"));
                row["next_step"] = toDo?["title"] ?? Text("Record this step (+quest/check)");
                row["next_instructions"] = toDo?["instructions"] ?? Text("You have done this step. Record it.");
                row["can_check_now"] = JsonNode.FromBool(met && (anywhere || room == first.Str("room_entry")));
            }
            row["next_room_entry"] = Text(next);
            row["next_room_name"] = Text(QuestFrames.RoomName(next));
            row["turn_in_here"] = JsonNode.FromBool(takerHere);
            row["can_finish_now"] = JsonNode.FromBool(all && takerHere);
            return row;
        }

        private static JsonNode Counts(int have, int need, int pending, string stage) =>
            RecordedPortServer.Object(("have", JsonNode.FromLong(have)), ("need", JsonNode.FromLong(need)), ("pending", JsonNode.FromLong(pending)), ("stage", stage == null ? JsonNode.Null : Text(stage)));

        /// <summary>The ship of the player, with all that a flight needs, and some goods.</summary>
        private static void Ship(ScreenStage stage, string port, string berth, string good = null, int amount = 0, string voyage = "null", bool aboard = false, int stores = 90, int tank = 75)
        {
            string items = good == null ? string.Empty : $@"{{""good"":""{good}"",""label"":""{good}"",""qty"":{amount},""movable_qty"":{amount},""unit"":""t"",""unit_mass_kg"":100}}";
            var frame = JsonNode.Parse($@"{{""enabled"":true,""venue"":{(aboard || port == null ? "null" : $"\"{port}\"")},""credits_minor"":2500000,""listings"":[],""aboard_docked_port"":{(aboard && berth == "docked" ? $"\"{port}\"" : "null")},
                ""ship"":{{""hull_id"":""#200"",""hull_name"":""Salt Moth"",""unit"":""tacsim.unit.dray_p"",""docked"":{(berth == "docked" ? "true" : "false")},""berth_state"":""{berth}"",""port"":{(port == null ? "null" : $"\"{port}\"")},""voyage"":{voyage},
                ""stowage"":{{""cargo_kg"":{amount * 100},""cargo_limit_kg"":86000,""tank_kg"":{tank * 1000},""tank_limit_kg"":80000,""stores_days"":{stores},""stores_limit_days"":120,""items"":[{items}]}}}}}}");
            stage.Server.Frames["port.trade"] = frame;
            stage.Game.TradeState.ApplyPortTradeFeed(frame);
        }

        private static void Aboard(ScreenStage stage, string berth, string port, string compartment = "bridge", string rigs = @"[{""slot"":1,""state"":""bay""}]")
        {
            var room = stage.Parts["rooms"][berth == "docked" ? "bridge" : "underWay"].Clone();
            room["ambient"]["ic_time"] = JsonNode.Parse(@"{""unix"":10600,""hour"":14,""minute"":20,""season"":""spring"",""time_of_day"":""day""}");
            room["ambient"]["tacsim"].MergeObjectDelta(JsonNode.Parse($@"{{""unit"":""tacsim.unit.dray_p"",""class"":""Dray-P"",""room"":""{compartment}"",""port"":{(port == null ? "null" : $"\"{port}\"")},""docked"":{(berth == "docked" ? "true" : "false")},
                ""settled_pad"":{(berth == "settled" ? "true" : "false")},""rigs"":{rigs}}}"));
            stage.Tell("room", room);
        }

        private const string OnHerWay = @"{""status"":""under_way"",""origin"":""Ceres Freeport"",""destination"":""Stickney Yards"",""eta_real_seconds"":7500,""eta_ic_days"":""2.1"",""progress_permille"":300}";

        // ---- The walk through all of them -----------------------------------------------------------------------

        public enum Stands { InTheRoom, ElsewhereInThePort, AtAnotherPort, Aboard, UnderWay, OnThePad, OnThePadWithTheRigOut, OnThePadWithoutARig }

        private static readonly ScreenPicture Hall = new ScreenPicture { Id = "way", Before = stage =>
        {
            stage.Server.Frames.Remove("site.map");
            var lease = stage.Server.Frames["port.operations"]["rigs"]["lease_offers"][0];
            lease["can_lease"] = JsonNode.FromBool(true);
            lease["lease_blocked_text"] = JsonNode.Null;
        } };

        private static readonly MethodInfo Frame = typeof(TacSimGameCoordinator).GetMethod("Update", BindingFlags.Instance | BindingFlags.NonPublic);

        private static void Client(Action<ScreenStage, TacSimQuestJournal> check)
        {
            using var stage = new ScreenStage(Hall);
            stage.Pass(ScreenStage.SettleMs);
            check(stage, stage.Hud.QuestJournal);
        }

        /// <summary>What a page has for every quest, and what leads nowhere.</summary>
        private static readonly string[] NoWay = { "Close", "Abandon quest", "Confirm abandon", "Track on HUD" };

        /// <summary>The acts that lead on: that of the next step, and those of the foot. The act of a later step does not.</summary>
        private static List<Button> WaysOf(TacSimQuestJournal journal, string key)
        {
            int next = journal.RowsOf(journal.LatestPanel.Active.Find(quest => quest.Key == key)).FindIndex(row => row.State is TacSimStepState.Next or TacSimStepState.Blocked);
            return ActsOf(journal.QuestPanel).FindAll(button => button.name != "StepAct" || button.transform.parent.name == $"Step{next}" || button.transform.parent.parent.name == $"Step{next}");
        }

        private static List<Button> ActsOf(TacSimSidePanel page) => page.Root.GetComponentsInChildren<Button>()
            .Where(button => button.interactable && button.gameObject.activeInHierarchy && button.name is not ("StepOpen" or "StepMore" or "StepPlace" or "QuestFold"))
            .Where(button => LabelOf(button) is { Length: > 1 } label && Array.IndexOf(NoWay, label) < 0 && !label.StartsWith("Open shop: ", StringComparison.Ordinal) && !label.StartsWith("Open desk: ", StringComparison.Ordinal))
            .ToList();

        private static string LabelOf(Button button) => button.GetComponentInChildren<Text>()?.text;

        /// <summary>The words that say how the quest goes on where the player is, or what they wait for.</summary>
        private static readonly string[] Says =
        {
            "The next step is done here, in this room.", "The works is busy",
        };

        /// <summary>One page: a quest that is so far, and where the player reads it.</summary>
        private sealed class Case
        {
            public string At, Port, Room, Good;
            public int Amount;
            public JsonNode Row;
            public string Key => Row.Str("key");
        }

        [Test]
        public void NoPageIsWithoutAWayOn([Values] Stands stands) => Client((stage, journal) =>
        {
            var faults = new List<string>();
            int pages = 0;
            var other = QuestFrames.InHand(QuestFrames.First, QuestFrames.Table, 0);
            foreach (var place in Cases(stands).GroupBy(one => (one.Port, one.Room, one.Good, one.Amount)))
            {
                Stand(stage, stands, place.First());
                // Each frame has a quest once.
                foreach (var batch in place.GroupBy(one => one.Key).SelectMany(quest => quest.Select((one, at) => (one, at))).GroupBy(one => one.at, one => one.one))
                {
                    var rows = batch.Select(one => one.Row).ToList();
                    if (!rows.Exists(row => row.Str("key") == other.Str("key"))) rows.Add(other);
                    // The server says the same when it is asked again.
                    stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(rows.ToArray(), null, QuestFrames.TourUpTo(2));
                    journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(stage.Server.Frames["tacsim.quests"]));
                    Frame.Invoke(stage.Game, null);
                    // What the client asks the server by itself is over by then.
                    for (int i = 0; i < 6; i++) ScreenStage.AMoment();
                    foreach (var (one, about) in batch.Select(one => (one, one.Key)).Concat(batch.Where(one => one.Key != other.Str("key")).Select(one => (one, other.Str("key")))))
                    {
                        Tracks(stage, journal, about);
                        pages++;
                        LooksAt(stage, journal, one.Key, about, $"{one.At}{(about == one.Key ? string.Empty : ", another quest on the HUD")}", faults);
                    }
                }
            }
            Assert.Greater(pages, 120);
            CollectionAssert.IsEmpty(faults, $"{pages} pages\n{string.Join("\n", faults)}\n");
        });

        /// <summary>The trail of the tracker is worked out in the next frame of the client.</summary>
        private static void Tracks(ScreenStage stage, TacSimQuestJournal journal, string key)
        {
            if (journal.TrackedQuestKey == key) return;
            journal.TrackQuest(key);
            Frame.Invoke(stage.Game, null);
        }

        private static void LooksAt(ScreenStage stage, TacSimQuestJournal journal, string key, string about, string at, List<string> faults)
        {
            var page = Open(stage, journal, key);
            var ways = WaysOf(journal, key).Select(LabelOf).ToList();
            if (ways.Count(label => label == "Show route") > 1) faults.Add($"{at}: the foot shows the way of the row again");
            if (ways.Count == 0 && !Says.Any(page.Words.Contains)) faults.Add($"{at}: no way on. {string.Join(" / ", page.Words.Split('\n').Where(line => line.Length < 90))}");
            foreach (string label in ways.Distinct())
            {
                if (!DoesSomething(stage, journal, key, label, out string said)) faults.Add($"{at}: \"{label}\" does nothing. {said}");
                Tracks(stage, journal, about);
            }
            journal.CloseQuestDialog();
        }

        private static TacSimSidePanel Open(ScreenStage stage, TacSimQuestJournal journal, string key)
        {
            journal.CloseQuestDialog();
            Assert.IsTrue(journal.OpenQuestDialogByKey(key));
            journal.FollowQuestPage();
            ScreenStage.AMoment();
            // The license and the lease are read when a page first asks for them.
            if (journal.QuestPanel.Words.Contains("Loading...")) stage.Pass(ScreenStage.SettleMs);
            ScreenStage.AMoment();
            return journal.QuestPanel;
        }

        private static IEnumerable<Case> Cases(Stands stands)
        {
            foreach (var (pack, entry) in QuestFrames.All)
            {
                var steps = QuestFrames.InHand(pack, entry, 0)["checkpoints"].AsArray();
                for (int recorded = 0; recorded <= steps.Count; recorded++)
                    foreach (bool met in recorded < steps.Count ? new[] { false, true } : new[] { false })
                        foreach (string phase in PhasesOf(recorded < steps.Count ? steps[recorded] : null, met))
                            yield return CaseOf(stands, pack, entry, recorded, met, phase);
            }
        }

        /// <summary>The stages of a step, and whether its goods are aboard.</summary>
        private static string[] PhasesOf(JsonNode step, bool met) => met || step == null ? new[] { string.Empty } : step["objective"].Str("kind") switch
        {
            "trade" => new[] { "buy", "sell goods" },
            "market_sale" => new[] { string.Empty, " goods" },
            "works_order" => new[] { "order", "supply", "working", "collect" },
            _ => new[] { string.Empty },
        };

        private static Case CaseOf(Stands stands, string pack, string entry, int recorded, bool met, string phase)
        {
            string stage = phase.Split(' ')[0];
            var row = Said(pack, entry, recorded, met, string.Empty, stage);
            string next = row.Str("next_room_entry");
            var it = new Case { At = $"{entry} {recorded}{(met ? " met" : string.Empty)} {phase}".Trim(), Port = PortOf(next), Room = string.Empty };
            if (phase.EndsWith("goods", StringComparison.Ordinal)) (it.Good, it.Amount) = (row["checkpoints"][recorded]["objective"].Str("commodity"), row["checkpoints"][recorded]["objective"].Int("quantity"));
            if (stands == Stands.AtAnotherPort) it.Port = it.Port == "ceres" ? "stickney" : "ceres";
            if (stands == Stands.InTheRoom) it.Room = next;
            else if (stands is Stands.ElsewhereInThePort or Stands.AtAnotherPort) it.Room = it.Port != "ceres" ? "room.p03_customs" : next == "room.c03_arrivals" ? "room.c06_concourse" : "room.c03_arrivals";
            else if (stands != Stands.Aboard) it.Port = null;
            it.Row = Said(pack, entry, recorded, met, it.Room, stage);
            return it;
        }

        private static void Stand(ScreenStage stage, Stands stands, Case it)
        {
            switch (stands)
            {
                case Stands.InTheRoom:
                case Stands.ElsewhereInThePort:
                case Stands.AtAnotherPort:
                    stage.StandIn(it.Port == "ceres" ? Ceres : Stickney, it.Room);
                    Ship(stage, it.Port, "docked", it.Good, it.Amount);
                    return;
                case Stands.Aboard:
                    Aboard(stage, "docked", it.Port);
                    Ship(stage, it.Port, "docked", it.Good, it.Amount, aboard: true);
                    return;
                case Stands.UnderWay:
                    Aboard(stage, "under_way", null);
                    Ship(stage, null, "under_way", it.Good, it.Amount, OnHerWay, aboard: true);
                    return;
                default:
                    Aboard(stage, "settled", "ahuna_port", rigs: stands == Stands.OnThePadWithoutARig ? "[]" : $@"[{{""slot"":1,""state"":""{(stands == Stands.OnThePad ? "bay" : "out")}""}}]");
                    Ship(stage, "ahuna_port", "settled", it.Good, it.Amount, aboard: true);
                    return;
            }
        }

        /// <summary>A way that is pressed shows a trail, opens a window, or sends an order. It never answers that there is no way.</summary>
        private static bool DoesSomething(ScreenStage stage, TacSimQuestJournal journal, string key, string label, out string said)
        {
            Open(stage, journal, key);
            stage.Game.Wayfinder.ClearRoute();
            var sent = new List<string>();
            void Sends(string command) => sent.Add(command);
            journal.OnCommandRequested += Sends;
            bool pressed = journal.QuestPanel.Press(label);
            if (journal.QuestPanel.IsOpen && journal.QuestPanel.Words.Contains("Press again to send"))
            {
                journal.OnCommandRequested -= Sends;
                TacSimSecondPress.DropWaiting();
                said = string.Empty;
                return true;
            }
            journal.OnCommandRequested -= Sends;
            string open = stage.Open;
            bool isOpen = open.StartsWith("trade", StringComparison.Ordinal) || open.StartsWith("coop", StringComparison.Ordinal) || open.StartsWith("sheet", StringComparison.Ordinal);
            said = $"pressed {pressed}, trail \"{stage.Game.Wayfinder.TargetId}\", sent {string.Join(",", sent)}, open {open}";
            bool did = pressed && (stage.Game.Wayfinder.HasActiveRoute || sent.Exists(command => command.StartsWith("+", StringComparison.Ordinal)) || isOpen);
            for (int i = 0; i < 4 && stage.Hud.IsModalOpen; i++) stage.Hud.TryCloseTopmostModal();
            stage.Game.Wayfinder.ClearRoute();
            return did;
        }

        // ---- One by one ---------------------------------------------------------------------------------------

        /// <summary>The player reads the page of this quest there, and has it on the HUD.</summary>
        private static TacSimSidePanel Reads(ScreenStage stage, Stands stands, string pack, string entry, int recorded, bool met = false, string phase = "")
        {
            var it = CaseOf(stands, pack, entry, recorded, met, phase);
            Stand(stage, stands, it);
            stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(new[] { it.Row }, null, QuestFrames.TourUpTo(2));
            var journal = stage.Hud.QuestJournal;
            journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(stage.Server.Frames["tacsim.quests"]));
            // The next step of the tour comes before an optional quest that nobody picked.
            journal.TrackQuest(it.Key);
            Frame.Invoke(stage.Game, null);
            for (int i = 0; i < 6; i++) ScreenStage.AMoment();
            Assert.IsTrue(journal.IsOnHud(it.Key));
            return Open(stage, journal, it.Key);
        }

        private static List<string> Foot(TacSimSidePanel page)
        {
            var says = new List<string>();
            page.FootPane.Column.Say(says);
            return says;
        }

        /// <summary>The server records a scan in the hall, and there is nothing to do there before it is made.</summary>
        [Test]
        public void WhereTheQuestGoesOnWithTheShip_ThePageHasTheWayOfTheTracker() => Client((stage, journal) =>
        {
            var page = Reads(stage, Stands.InTheRoom, QuestFrames.Tour, QuestFrames.Mining, 0);
            CollectionAssert.AreEqual(new[] { "Show route", "Abandon quest" }, Foot(page));
            Assert.AreEqual("Show route", journal.TrackerActionLabelSnapshot);
            Assert.IsTrue(page.Press("Show route"));
            Assert.AreEqual(("room.c01_berth_gallery", false), (stage.Game.Wayfinder.TargetId, page.IsOpen));

            // At the berths the way goes through the lock, and the page has the order for it.
            stage.StandIn(Ceres, "room.c01_berth_gallery");
            Frame.Invoke(stage.Game, null);
            page = Open(stage, journal, QuestFrames.KeyOf(QuestFrames.Tour, QuestFrames.Mining));
            CollectionAssert.AreEqual(new[] { "Board ship", "Abandon quest" }, Foot(page));

            page = Reads(stage, Stands.AtAnotherPort, QuestFrames.Tour, Haul, 1, phase: "sell goods");
            CollectionAssert.AreEqual(new[] { "Sail to Stickney Yards", "Abandon quest" }, Foot(page));
            Assert.IsTrue(page.Press("Sail to Stickney Yards"));
            Assert.AreEqual(("stickney", true), (stage.Game.TradeState.SelectedDestinationPort, stage.Open.StartsWith("trade Sailing", StringComparison.Ordinal)));
        });

        /// <summary>What the flight lacks is sold at this port, also for a quest that is not on the HUD.</summary>
        [Test]
        public void WhatTheFlightLacksComesFirst() => Client((stage, journal) =>
        {
            var it = CaseOf(Stands.AtAnotherPort, QuestFrames.Tour, Haul, 1, false, "sell goods");
            Stand(stage, Stands.AtAnotherPort, it);
            Ship(stage, "ceres", "docked", "metals", 60, stores: 0);
            stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(new[] { it.Row, QuestFrames.InHand(QuestFrames.First, QuestFrames.Table, 0) }, null, QuestFrames.TourUpTo(6));
            journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(stage.Server.Frames["tacsim.quests"]));
            journal.TrackQuest(QuestFrames.KeyOf(QuestFrames.First, QuestFrames.Table));
            Frame.Invoke(stage.Game, null);
            Open(stage, journal, it.Key);
            CollectionAssert.AreEqual(new[] { "Show route" }, WaysOf(journal, it.Key).Select(LabelOf), "in the row or in the foot");
            Assert.IsTrue(journal.QuestPanel.Press("Show route"));
            Assert.AreEqual((Chandlery, it.Key), (stage.Game.Wayfinder.TargetId, journal.TrackedQuestKey));
            stage.StandIn(Ceres, Chandlery);
            Frame.Invoke(stage.Game, null);
            CollectionAssert.AreEqual(new[] { "Open shop", "Abandon quest" }, Foot(Open(stage, journal, it.Key)));

            // Before the flight to a landing site too, and nobody sails there without stores.
            string mining = QuestFrames.KeyOf(QuestFrames.Tour, QuestFrames.Mining);
            stage.StandIn(Ceres, Exchange);
            stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(new[] { Said(QuestFrames.Tour, QuestFrames.Mining, 0, false, Exchange, null), QuestFrames.InHand(QuestFrames.First, QuestFrames.Table, 0) }, null, QuestFrames.TourUpTo(3));
            journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(stage.Server.Frames["tacsim.quests"]));
            Tracks(stage, journal, QuestFrames.KeyOf(QuestFrames.First, QuestFrames.Table));
            CollectionAssert.AreEqual(new[] { "Track on HUD", "Show route", "Abandon quest" }, Foot(Open(stage, journal, mining)));
            Ship(stage, "ceres", "docked");
            CollectionAssert.AreEqual(new[] { "Track on HUD", "Sail to Ahuna Flank", "Abandon quest" }, Foot(Open(stage, journal, mining)));
        });

        /// <summary>The player is still aboard at the port where the goods of the run are bought, so the way begins at the lock.</summary>
        [Test]
        public void ARunThatBeginsHereLeadsAshore() => Client((stage, journal) =>
        {
            Aboard(stage, "docked", "stickney");
            Ship(stage, "stickney", "docked", aboard: true);
            var row = Said(QuestFrames.Tour, QuestFrames.Return, 0, false, string.Empty, "buy");
            stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(new[] { row }, null, QuestFrames.TourUpTo(7));
            journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(stage.Server.Frames["tacsim.quests"]));
            Frame.Invoke(stage.Game, null);
            CollectionAssert.Contains(Foot(Open(stage, journal, row.Str("key"))), "Show route");
            Assert.IsTrue(journal.QuestPanel.Press("Show route"));
            Assert.AreEqual("airlock", stage.Game.Wayfinder.TargetId);
        });

        /// <summary>The scan can be recorded, and the sounding is made with the ship.</summary>
        [Test]
        public void BesideTheRecordOfOneStepStandsTheWayToTheNext() => Client((stage, journal) =>
        {
            var foot = Foot(Reads(stage, Stands.InTheRoom, QuestFrames.Tour, QuestFrames.Mining, 0, met: true));
            Assert.AreEqual((3, "Verify and turn in", "Abandon quest"), (foot.Count, foot[0], foot.Last()));
            // By the trail of the tracker, or without one.
            CollectionAssert.Contains(new[] { "Show route", "Sail to Ahuna Flank" }, foot[1]);
        });

        [Test]
        public void ThePageIsDrawnAgainWhenTheTrackerKnowsTheWay() => Client((stage, journal) =>
        {
            var page = Reads(stage, Stands.InTheRoom, QuestFrames.Tour, QuestFrames.Mining, 0);
            journal.SetTrackerRouteBreadcrumb(string.Empty, string.Empty, 0);
            journal.FollowQuestPage();
            CollectionAssert.Contains(Foot(page), "Sail to Ahuna Flank");
            journal.SetTrackerRouteBreadcrumb("Freeport Concourse", "goto room.c06_concourse", 3);
            journal.FollowQuestPage();
            CollectionAssert.Contains(Foot(page), "Show route");
        });

        /// <summary>The row of the next step has the way, so the foot does not say it again. One that is done for the most part has its own acts too.</summary>
        [Test]
        public void TheFootDoesNotRepeatTheActOfTheNextStep() => Client((stage, journal) =>
        {
            var page = Reads(stage, Stands.ElsewhereInThePort, QuestFrames.Tour, QuestFrames.Milling, 0, phase: "supply");
            CollectionAssert.AreEqual(new[] { "Close", "Abandon quest" }, Foot(page));
            CollectionAssert.AreEqual(new[] { "Show route" }, WaysOf(journal, journal.DialogQuestKey).Select(LabelOf));
            StringAssert.Contains("0 of 5 runs collected", page.Words);
            StringAssert.Contains("0 of 16 t sold", page.Words);
            StringAssert.Contains("0 of 5 runs collected", journal.TrackerDetailSnapshot);
        });

        [TestCase(QuestFrames.First, "quest.leila_second_reading", false)]
        [TestCase("survey_work", "quest.qureshi_signed_work", true)]
        [TestCase("safe_passage", "quest.ma_safe_passage", true)]
        [TestCase(QuestFrames.Port, QuestFrames.Movers, true)]
        public void WhatIsDoneInThisRoomIsNotCalledNothing(string pack, string entry, bool isGiver) => Client((stage, journal) =>
        {
            if (entry == "quest.leila_second_reading") pack = "../passengers/stickney";
            Reads(stage, Stands.InTheRoom, pack, entry, 0);
            // From the person too, who takes the quest in.
            var page = journal.QuestPanel;
            journal.OpenNpcQuestDialog(journal.LatestPanel.Active[0].TurnInId, journal.DialogQuestKey);
            StringAssert.Contains("The next step is done here, in this room. Its instructions say how.", page.Words);
            StringAssert.DoesNotContain("Nothing to do here yet", page.Words);
            foreach (var elsewhere in new[] { Stands.ElsewhereInThePort, Stands.AtAnotherPort })
                StringAssert.DoesNotContain("is done here", Reads(stage, elsewhere, pack, entry, 0).Words);
        });

        /// <summary>A scan and a sounding ask for no ore, and when both are made there is nothing left to fly for.</summary>
        [Test]
        public void ASurveyAsksForNoOre_AndLeadsBackToTheHallWhenItIsMade() => Client((stage, journal) =>
        {
            var page = Reads(stage, Stands.ElsewhereInThePort, QuestFrames.First, Readings, 0);
            var quest = journal.LatestPanel.Active[0];
            StringAssert.DoesNotContain("arbon ore", page.Words);
            StringAssert.DoesNotContain("arbon ore", journal.TrackerDetailSnapshot);
            Assert.IsFalse(journal.TryGetQuestHoldReadinessSummary(quest, out _, out _));
            Assert.IsTrue(journal.NeedsSurfaceExpeditionBoarding());
            Assert.IsTrue(page.Press("Show route"));
            Assert.AreEqual("room.c01_berth_gallery", stage.Game.Wayfinder.TargetId);

            var row = Said(QuestFrames.First, Readings, 0, true, "room.c03_arrivals", null);
            row["checkpoints"][1]["live_ready"] = JsonNode.FromBool(true);
            foreach (var (at, name) in new[] { ("next_room_entry", Exchange), ("next_room_name", "Exchange Hall") }) row[at] = Text(name);
            stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(new[] { row });
            journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(stage.Server.Frames["tacsim.quests"]));
            Assert.IsFalse(journal.NeedsSurfaceExpeditionBoarding());
            Frame.Invoke(stage.Game, null);
            page = Open(stage, journal, quest.Key);
            Assert.IsTrue(page.Press("Show route"));
            Assert.AreEqual(Exchange, stage.Game.Wayfinder.TargetId);
            // Aboard in the port it leads ashore, and not to the helm.
            Aboard(stage, "docked", "ceres");
            Ship(stage, "ceres", "docked", aboard: true);
            Assert.IsTrue(journal.TryGetActiveShipTargetCompartment("ceres", out string deck));
            Assert.AreEqual("airlock", deck);

            // The ore of the tour is asked for as before.
            Reads(stage, Stands.InTheRoom, QuestFrames.Tour, QuestFrames.Mining, 0);
            Assert.IsTrue(journal.TryGetQuestHoldReadinessSummary(journal.LatestPanel.Active[0], out string hold, out _));
            StringAssert.Contains("CARBON ORE: 0/1 t", hold);
        });

        [Test]
        public void OnThePadARigScansAndSounds_AndComesBack() => Client((stage, journal) =>
        {
            string Act(int recorded, bool met, Stands stands)
            {
                Reads(stage, stands, QuestFrames.First, Readings, recorded, met);
                return WaysOf(journal, journal.DialogQuestKey).Select(LabelOf).SingleOrDefault();
            }
            Assert.AreEqual("Launch and scan", Act(0, false, Stands.OnThePad));
            CollectionAssert.DoesNotContain(Foot(journal.QuestPanel), "Launch and scan", "it stands in the row of its step");
            Assert.AreEqual("Sound pockets", Act(1, false, Stands.OnThePadWithTheRigOut), "it asks for no ore, so it needs no map");
            Assert.AreEqual("Recover rig", Act(1, true, Stands.OnThePadWithTheRigOut));
            Assert.AreEqual("Fly home", Act(1, true, Stands.OnThePad));
            Assert.AreEqual("Fly home for a rig", Act(0, false, Stands.OnThePadWithoutARig));
            // While the rig works nobody can press anything, and the page says for how long.
            Reads(stage, Stands.OnThePad, QuestFrames.First, Readings, 0);
            stage.Push("tv.status", RecordedPortServer.RigProgressStatus(1, "bay", @"{""kind"":""unload"",""started_ic"":10300,""due_ic"":10900}", hull: 200));
            stage.Pass(50);
            foreach (var (recorded, met) in new[] { (0, false), (1, true) })
            {
                var row = Said(QuestFrames.First, Readings, recorded, met, string.Empty, null);
                journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(new[] { row })));
                StringAssert.Contains("Rig 1: Unloading", Open(stage, journal, row.Str("key")).Words);
                CollectionAssert.IsEmpty(WaysOf(journal, row.Str("key")));
            }
            Reads(stage, Stands.OnThePadWithoutARig, QuestFrames.First, Readings, 0);
            // The order to fly home is given at the helm, and the way there does not lead to the bay.
            Aboard(stage, "settled", "ahuna_port", "bay", "[]");
            Frame.Invoke(stage.Game, null);
            Open(stage, journal, journal.TrackedQuestKey);
            CollectionAssert.AreEqual(new[] { "Go to the helm" }, WaysOf(journal, journal.TrackedQuestKey).Select(LabelOf));
            Assert.IsTrue(journal.TryGetActiveShipTargetCompartment(null, out string deck, settledPad: true));
            Assert.AreEqual("bridge", deck);
        });

        [TestCase(Stands.InTheRoom, "", "", "No smelling salt is aboard to sell. The step says where it comes from.")]
        [TestCase(Stands.ElsewhereInThePort, "", "", "No smelling salt is aboard to sell.")]
        [TestCase(Stands.InTheRoom, " goods", "Sell here", "")]
        [TestCase(Stands.ElsewhereInThePort, " goods", "Show route", "")]
        [TestCase(Stands.OnThePad, "", "", "On a pad the rigs take their orders in the vehicle bay.")]
        public void WithNothingAboardNobodySells(Stands stands, string phase, string act, string words) => Client((stage, journal) =>
        {
            var page = Reads(stage, stands, "ahuna_minerals", Jar, 0, phase: phase);
            Assert.AreEqual(act, journal.RowsOf(journal.LatestPanel.Active[0]).Single().Act?.Label ?? string.Empty);
            StringAssert.Contains(words, page.Words);
            Assert.AreEqual(words.Length > 0, page.Words.Contains("is aboard to sell"));
            if (stands == Stands.OnThePad)
            {
                Assert.IsTrue(page.Press("Show route"));
                Assert.AreEqual("bay", stage.Game.Wayfinder.TargetId);
                // In the bay no trail leads there.
                Aboard(stage, "settled", "ahuna_port", "bay");
                Frame.Invoke(stage.Game, null);
                page = Open(stage, journal, journal.TrackedQuestKey);
                CollectionAssert.DoesNotContain(Foot(page), "Show route");
                StringAssert.Contains(words, page.Words);
            }
            else if (act.Length == 0) CollectionAssert.Contains(Foot(page), "Open sailing plan");
        });

        [Test]
        public void ARunIsBoughtWhereItBegins_AndSoldHereWithAPartAboard() => Client((stage, journal) =>
        {
            string Act() => journal.RowsOf(journal.LatestPanel.Active[0]).Single().Act?.Label;
            var page = Reads(stage, Stands.InTheRoom, QuestFrames.Tour, QuestFrames.Return, 0, phase: "buy");
            Assert.IsNull(Act());
            CollectionAssert.Contains(Foot(page), "Sail to Stickney Yards");
            Reads(stage, Stands.AtAnotherPort, QuestFrames.Tour, QuestFrames.Return, 0, phase: "buy");
            Assert.AreEqual("Open shop", Act());
            // Ten of twenty are aboard, and the rest cannot be bought here.
            Reads(stage, Stands.InTheRoom, QuestFrames.Tour, QuestFrames.Return, 0, phase: "buy");
            var row = Said(QuestFrames.Tour, QuestFrames.Return, 0, false, Chandlery, "buy");
            row["checkpoints"][0]["progress"] = Counts(10, 20, 0, "buy");
            Ship(stage, "ceres", "docked", "industrial_parts", 10);
            journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(QuestFrames.Frame(new[] { row })));
            Assert.AreEqual(("Sell here", "Sell here"), (Act(), journal.TrackerActionLabelSnapshot));
        });

        /// <summary>4.1 days of the game are about four hours of the player.</summary>
        [Test]
        public void TheFlightHasThePlayersOwnTimeFirst() => Client((stage, journal) =>
        {
            var passage = JsonNode.Parse(@"{""hull_id"":""#200"",""now_utc"":0,""params"":{},""destinations"":[],""passage"":{""to"":{""port_name"":""Stickney Yards"",""venue"":""stickney""},""can_depart"":true,
                ""tank_t"":75,""tank_needed_t"":51,""stores_crew_days"":90,""stores_needed_crew_days"":10,""burn_t"":51,""crew_days"":10,""total_ic_secs"":351360}}");
            TacSimPassages.AnswersForTests = (_, _) => passage;
            try
            {
                var page = Reads(stage, Stands.AtAnotherPort, QuestFrames.Tour, Haul, 1, phase: "sell goods");
                StringAssert.Contains("Fuel 75/51 t · Provisions 90/10 d → Stickney Yards · 4 h 04 min (4.1 game days)", page.Words);
                StringAssert.DoesNotContain("IC days", page.Words);
                // The line with a tag, which older windows read, has the words that all three clients share.
                Assert.IsTrue(journal.TryGetQuestPreflightReadinessSummary(journal.LatestPanel.Active[0], out string line, out _));
                StringAssert.Contains("4.1 IC days, ~4h 04m real", line);
            }
            finally
            {
                TacSimPassages.AnswersForTests = null;
            }
        });

        [TestCase(86_400L, "1 h 00 min (1.0 game days)")]
        [TestCase(600L, "1 min (0.0 game days)")]
        [TestCase(2_505_600L, "1 d 5 h (29.0 game days)")]
        [TestCase(0L, "")]
        public void ASpanOfTheGameInThePlayersTime(long secs, string words) => Assert.AreEqual(words, new TacSimPassage { IcSecs = secs }.OwnTime);

        // ---- The purchases of the fit-out -----------------------------------------------------------------------

        /// <summary>A refusal that can be the answer to either purchase frees none of them, and stands under none.</summary>
        [Test]
        public void ARefusalOfOneOfTwoPurchasesFreesNeither()
        {
            var picture = ScreenPictures.All.First(one => one.Id == "quests-in-hand");
            using var stage = new ScreenStage(picture);
            stage.Pass(ScreenStage.SettleMs);
            foreach (var way in picture.Go)
            {
                way(stage);
                stage.Pass(ScreenStage.SettleMs);
            }
            ScreenStage.AMoment();
            var journal = stage.Hud.QuestJournal;
            var page = journal.QuestPanel;
            stage.Server.Silent = true;
            foreach (string label in new[] { "Buy license", "Lease rig" })
                for (int i = 0; i < 2; i++)
                {
                    Assert.IsTrue(page.Press(label), label);
                    ScreenStage.AMoment();
                }
            stage.Pass(50);
            CollectionAssert.IsSubsetOf(new[] { "+license/buy go", "+tv/lease go" }, stage.Server.Commands);
            stage.Tell("sys", QuestFrames.Refusal("Occator has no rig for you today."));
            stage.Pass(10);
            for (int i = 0; i < 7; i++) ScreenStage.AMoment();
            journal.FollowQuestPage();
            Assert.AreEqual(2, page.Root.GetComponentsInChildren<Button>().Count(button => button.name == "StepAct" && LabelOf(button) == "Sent" && !button.interactable));
            const string unclear = "The game refused something. Its answer is in the log.";
            CollectionAssert.Contains(Foot(page), unclear);
            Assert.AreEqual(1, page.Words.Split('\n').Count(line => line == unclear), "and under no row");
        }

        // ---- The line in the middle of the screen ---------------------------------------------------------------

        private static List<string> News(ScreenStage stage) => stage.Hud.FloatingCallouts.GetComponentsInChildren<Text>()
            .Where(text => text.gameObject.activeInHierarchy && (text.name.StartsWith("Callout_", StringComparison.Ordinal) || text.transform.parent.name == "ArenaMilestoneBanner")).Select(text => text.text).ToList();

        [TestCase(false, false)]
        [TestCase(true, false)]
        [TestCase(false, true)]
        public void TheEndOfAQuestIsSaidOnce_ByThePageOrByALine(bool window, bool ofTour) => Client((stage, journal) =>
        {
            int step = ofTour ? 8 : 2;
            string entry = ofTour ? QuestFrames.Return : QuestFrames.Refit;
            Stand(stage, Stands.ElsewhereInThePort, CaseOf(Stands.ElsewhereInThePort, QuestFrames.Tour, entry, 1, false, string.Empty));
            void Quests(params JsonNode[] rows) => journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(rows, null, QuestFrames.TourUpTo(rows.Length > 0 ? step - 1 : step))));
            Quests(QuestFrames.InHand(QuestFrames.Tour, entry, 1, isTakerHere: true));
            string finish = journal.LatestPanel.Active[0].FinishCmd;
            stage.Hud.FloatingCallouts.ResetSessionState();
            if (window || ofTour) stage.Hud.CommandPalette.SetOpen(true);
            journal.NoteSent(finish);
            Quests();
            Assert.AreEqual(!window && !ofTour, journal.IsQuestDialogOpen);
            if (!window && !ofTour)
            {
                StringAssert.Contains("Quest complete", journal.QuestPanel.Page.Head.Kicker);
                CollectionAssert.IsEmpty(News(stage));
                return;
            }
            CollectionAssert.AreEquivalent(ofTour ? new[] { "Guided tour complete, 8 of 8. The jobs board has hauls and escorts." }
                : new[] { "Quest complete, step 2 of 8: Refit the Dray for Surface Mining", "Next, step 3 of 8: Rosalind Qureshi-Mbeki, Exchange Hall" }, News(stage));
        });

        /// <summary>The next offer of the same person begins with the closing words.</summary>
        [Test]
        public void TheClosingWordsOverTheNextOfferSayItToo() => Client((stage, journal) =>
        {
            void Quests(JsonNode[] active, JsonNode[] offers, int done) => journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(active, offers, QuestFrames.TourUpTo(done))));
            Quests(new[] { QuestFrames.InHand(QuestFrames.Tour, QuestFrames.Refit, 1, isTakerHere: true) }, null, 1);
            stage.Hud.FloatingCallouts.ResetSessionState();
            journal.NoteSent(journal.LatestPanel.Active[0].FinishCmd);
            Quests(null, new[] { QuestFrames.Offer(QuestFrames.Tour, QuestFrames.FitOut) }, 2);
            Assert.AreEqual((true, QuestFrames.KeyOf(QuestFrames.Tour, QuestFrames.FitOut)), (journal.IsQuestDialogOpen, journal.DialogQuestKey));
            CollectionAssert.IsEmpty(News(stage));
        });

        [Test]
        public void WhatThePageOfAQuestSaysIsNotSaidAgainInTheMiddle([Values] bool isOpen) => Client((stage, journal) =>
        {
            void Quests(int recorded) => journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(new[] { QuestFrames.InHand(QuestFrames.Tour, Stores, recorded) }, null, QuestFrames.TourUpTo(5))));
            Quests(0);
            stage.Hud.FloatingCallouts.ResetSessionState();
            if (isOpen) journal.OpenQuestDialogByKey(QuestFrames.KeyOf(QuestFrames.Tour, Stores));
            Quests(1);
            CollectionAssert.AreEqual(isOpen ? new string[0] : new[] { "Recorded, step 6 of 8: Have at least 30 provisions aboard" }, News(stage));
            stage.Hud.FloatingCallouts.ResetSessionState();
            Quests(2);
            CollectionAssert.AreEqual(isOpen ? new string[0] : new[] { $"Ready to turn in, step 6 of 8: Fill Up for the Long Haul · Ilse Oduya-Brandt, {journal.LatestPanel.Active[0].NextRoomName}" }, News(stage));
            // Of another quest than that of the page the line comes.
            stage.Hud.FloatingCallouts.ResetSessionState();
            journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(QuestFrames.Frame(new[] { QuestFrames.InHand(QuestFrames.Tour, Stores, 2), QuestFrames.InHand(QuestFrames.First, QuestFrames.Table, 0) }, null, QuestFrames.TourUpTo(5))));
            CollectionAssert.AreEqual(new[] { "Quest accepted: Someone at the next table" }, News(stage));
        });

        // ---- The palette and the card of a person ---------------------------------------------------------------

        [Test]
        public void AnEntryOfThePaletteOpensTheOfferThatItNames() => Client((stage, journal) =>
        {
            stage.Server.Frames["tacsim.quests"] = QuestFrames.Frame(null, new[] { QuestFrames.Offer(QuestFrames.Tour, QuestFrames.FitOut), QuestFrames.Offer(QuestFrames.Tour, Sell) }, QuestFrames.TourUpTo(2));
            journal.ApplyQuestsPanel(MushProtocol.ParseQuestsPanel(stage.Server.Frames["tacsim.quests"]));
            var palette = stage.Hud.CommandPalette;
            palette.SetOpen(true);
            palette.SetQuery("accept offer Deliver Your Mined Ore");
            StringAssert.StartsWith("Read the offer: Deliver Your Mined Ore to Market", palette.SelectedEntryTitle);
            Assert.IsTrue(palette.ExecuteSelected());
            Assert.AreEqual((QuestFrames.KeyOf(QuestFrames.Tour, Sell), "Quest 2 of 2"), (journal.DialogQuestKey, journal.DialogCycleLabelSnapshot));
        });
    }
}
