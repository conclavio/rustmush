using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using TacSim.Core;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>The frame of a fight, typed: what the server did not say is not there, and no figure of the client stands in for it.</summary>
    public sealed class TacSimFightFrameTests
    {
        internal static JsonNode Json(string name) => ScreenStage.Fixture($"cockpit/{name}.json");
        internal static TacSimFightFrame Frame(string name) => TacSimFightFrame.Read(Json(name));

        /// <summary>The recorded frame with something else in it.</summary>
        internal static TacSimFightFrame With(string change, string name = "cockpit_frame")
        {
            var frame = Json(name);
            foreach (var one in JsonNode.Parse(change).AsObject()) frame[one.Key] = one.Value;
            return TacSimFightFrame.Read(frame);
        }

        [Test]
        public void TheRecordedFrameOfATankIsReadWhole()
        {
            var frame = Frame("cockpit_frame");
            Assert.AreEqual((7L, "RA", "tacsim.unit.line_tank", "R", "skirmish"), (frame.Match, frame.Callsign, frame.UnitType, frame.Party, frame.Mode));
            Assert.AreEqual(TacSimFightPower.Online, frame.Power);
            Assert.AreEqual((6, 4), frame.Cell);
            Assert.AreEqual(new Vector2(65f, 45f), frame.At);
            Assert.AreEqual((45f, 43, 600), (frame.HeadingDeg, frame.SpeedKph, frame.SightM));
            Assert.AreEqual("BA", frame.Lock.Name);
            Assert.AreEqual(4, frame.Contacts.Count);
            Assert.AreEqual(new[] { "cannon", "machine_gun" }, frame.Guns.Select(gun => gun.Id).ToArray());
            Assert.AreEqual("cannon", frame.MainGun.Id);
            Assert.IsNull(frame.JammerOn, "it has no jammer");
            Assert.IsNull(frame.ReachPercent, "nothing jams it");
            Assert.IsNull(frame.Leads);
            Assert.IsNull(frame.Command);
            Assert.IsFalse(frame.IsField);
            var rule = frame.Rules.Single();
            Assert.AreEqual((1, true, "cannon", "lock"), (rule.Slot, rule.Fires, rule.Gun, rule.Aim));
            StringAssert.StartsWith("cannon fires at your identified lock", rule.Text);
            Assert.AreEqual("I", frame.Mind.Class);
            var gone = frame.Parts.Single(part => part.IsGone);
            Assert.AreEqual("right_track", gone.Id);
        }

        [Test]
        public void TheFrameOfAHoldSaysWhoLeadsAndHowLongToHold()
        {
            var frame = Frame("cockpit_hold");
            Assert.AreEqual(true, frame.Leads);
            Assert.AreEqual(2, frame.Command.Squads.Count);
            Assert.AreEqual("red-2", frame.Command.Squads[1].Id);
            Assert.AreEqual(2, frame.Command.Squads[1].Units.Count);
            Assert.IsNull(frame.Command.Wingman);
            Assert.AreEqual(((129, 97), "B", 6, 120, 130f), (frame.Objective.Cell, frame.Objective.Letter, frame.Objective.Radius, frame.Objective.HoldS, frame.Objective.Side));
            Assert.IsNull(frame.Heat);
            Assert.AreEqual(2, frame.Rules.Count(one => one.Fires), "one for each gun");
            Assert.AreEqual("best_hostile", frame.Rules[0].Aim);
        }

        [Test]
        public void TheFrameOfADetachmentHasItAndNoSquad()
        {
            var frame = Frame("cockpit_detachment");
            Assert.IsNotNull(frame.Detachment);
            Assert.AreEqual(false, frame.Leads);
            Assert.IsNull(frame.Command);
            Assert.AreEqual(TacSimFightPower.Off, frame.Power);
        }

        [Test]
        public void AFrameOfAnOpenFieldNamesItsSite()
        {
            var frame = Frame("field_frame");
            Assert.IsTrue(frame.IsField);
            Assert.AreEqual(("Ahuna Flank", 1), (frame.Campaign.Site, frame.Campaign.No));
            Assert.IsNull(frame.TimeLeftMs, "a field has no end");
        }

        [Test]
        public void WhatTheServerLeavesOutIsNotThere()
        {
            foreach (var key in Json("cockpit_frame").AsObject().Keys.Concat(Json("cockpit_hold").AsObject().Keys).Distinct().ToList())
                foreach (bool isNull in new[] { true, false })
                {
                    var json = Json("cockpit_hold");
                    if (isNull) json[key] = JsonNode.Null;
                    else json.RemoveKey(key);
                    var frame = TacSimFightFrame.Read(json);
                    if (key == "match")
                    {
                        Assert.IsNull(frame);
                        continue;
                    }
                    Assert.IsNotNull(frame, key);
                    string said = key switch
                    {
                        "heat" => Null(frame.Heat), "speed_kph" => Null(frame.SpeedKph), "max_speed_kph" => Null(frame.MaxKph), "reverse_kph" => Null(frame.ReverseKph), "sight_m" => Null(frame.SightM),
                        "time_left_ms" => Null(frame.TimeLeftMs), "t_ms" => Null(frame.TMs), "leads" => Null(frame.Leads), "command" => Null(frame.Command), "objective" => Null(frame.Objective), "mind" => Null(frame.Mind),
                        "score" => Null(frame.Score), "cell" => Null(frame.Cell), "x_cm" => Null(frame.At), "lock" => Null(frame.Lock), "lock_range_m" => Null(frame.LockRangeM), "ecm" => Null(frame.JammerOn), "receiver" => Null(frame.ReachPercent),
                        "weapons_free" => Null(frame.FireIsFree), "weapons" => frame.Guns.Count == 0 && frame.MainGun == null ? null : "guns", "contacts" => frame.Contacts.Count == 0 ? null : "contacts", "sections" => frame.Parts.Count == 0 ? null : "parts",
                        "rules" => frame.Rules.Count == 0 ? null : "rules", "power" => frame.Power == TacSimFightPower.Unknown ? null : "power", "odds_floor_permille" => Null(frame.FloorPercent), "motor" => Null(frame.Goal), _ => null,
                    };
                    Assert.IsNull(said, $"{key} {(isNull ? "is null" : "is missing")}");
                }
        }

        private static string Null(object it) => it?.ToString();

        [Test]
        public void AGunWithoutAChanceHasNone()
        {
            var json = Json("cockpit_frame");
            json["weapons"][0]["percent"] = JsonNode.Null;
            json["weapons"][0]["range_band"] = JsonNode.Null;
            var frame = TacSimFightFrame.Read(json);
            Assert.IsNull(frame.Guns[0].Percent, "and not that of the lock");
            Assert.IsFalse(frame.Guns[0].IsInReach);
            Assert.AreEqual(3_000, frame.Guns[0].ReachM);
        }

        [Test]
        public void APartWithNothingInsideSaysSo()
        {
            var json = Json("cockpit_frame");
            json["sections"][0]["internals"] = JsonNode.Null;
            json["sections"][0]["internals_max"] = JsonNode.Null;
            var part = TacSimFightFrame.Read(json).Parts[0];
            Assert.IsNull(part.Inside);
            Assert.IsNull(part.InsideMax);
        }

        [Test]
        public void AContactThatNobodyCanPlaceStaysOnTheList()
        {
            var json = Json("cockpit_frame");
            json["contacts"][0]["cell"] = JsonNode.Null;
            var frame = TacSimFightFrame.Read(json);
            Assert.AreEqual(4, frame.Contacts.Count);
            Assert.IsNull(frame.Contacts[0].Cell);
            Assert.IsNull(frame.Contacts[0].At);
        }

        [TestCase("hostile", TacSimFightSide.Hostile), TestCase("own", TacSimFightSide.Friend), TestCase("friend", TacSimFightSide.Friend), TestCase("neutral", TacSimFightSide.Neutral), TestCase("unknown", TacSimFightSide.NotToldApart)]
        public void EachRelationHasItsSide(string word, object side)
        {
            var json = Json("cockpit_frame");
            json["contacts"][1]["relation"] = JsonNode.FromString(word);
            Assert.AreEqual(side, TacSimFightFrame.Read(json).Contacts[1].Side);
        }

        [Test]
        public void AReadingHasItsPartsByName()
        {
            var read = Frame("cockpit_frame").Lock.Read;
            Assert.AreEqual(5, read.Parts.Count);
            Assert.AreEqual(('g', 'd'), (read.Parts[0].Letter, read.Parts[4].Letter));
            Assert.IsNotNull(read.AgeMs);
            Assert.IsNull(Frame("cockpit_frame").Contacts[1].Read, "nobody has read the friend");
        }

        [Test]
        public void TheShipStaysWhenAFrameOfTheSameMatchLeavesItOut()
        {
            var aboard = With(@"{ ""ship_sim"": { ""hull_name"": ""Salt Moth"", ""drill_title"": ""Belt Gunnery"", ""target_s"": 180, ""docked"": false, ""voyage_dest"": ""Ceres Freeport"", ""voyage_eta_s"": 29, ""others"": true } }");
            Assert.AreEqual(("Salt Moth", "Belt Gunnery", 180, "Ceres Freeport", 29L, true), (aboard.ShipSim.Hull, aboard.ShipSim.Drill, aboard.ShipSim.TargetS, aboard.ShipSim.Destination, aboard.ShipSim.ArrivesInS, aboard.ShipSim.Others));
            var without = Frame("cockpit_frame");
            Assert.AreEqual("Salt Moth", without.After(aboard).ShipSim.Hull);
            Assert.AreEqual(without.Guns.Count, without.After(aboard).Guns.Count, "the rest is of the new frame");
            Assert.IsNull(With(@"{ ""match"": 8 }").After(aboard).ShipSim, "another match can be in the center");
            Assert.IsNull(With(@"{ ""ship_sim"": { ""hull_name"": ""Salt Moth"" } }").ShipSim.Others, "an older server does not say who else is there");
        }

        [Test]
        public void NobodyAtTheControlsHasNoFrame()
        {
            Assert.IsNull(TacSimFightFrame.Read(null));
            Assert.IsNull(TacSimFightFrame.Read(JsonNode.Parse(@"{ ""schema"": { ""id"": ""arena.cockpit"" }, ""seated"": false }")));
        }

        [Test]
        public void TheGoalIsThereWhileTheDriveGoesOn()
        {
            Assert.AreEqual((120, 88), With(@"{ ""motor"": { ""goal"": [120, 88], ""outcome"": null } }").Goal);
            Assert.IsNull(With(@"{ ""motor"": { ""goal"": [120, 88], ""outcome"": ""arrived"" } }").Goal);
            Assert.IsNull(With(@"{ ""motor"": null }").Goal);
        }
    }
}
