#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System;
using System.Collections.Generic;
using System.Linq;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;
using UnityEngine.UI;

namespace TacSim.Tests
{
    internal static partial class ScreenPictures
    {
        // ---- A fight on the ground: the slots, the drive, the line of alerts and Exit ----

        private static ScreenPicture[] FightFootPictures() => new[]
        {
            // The cannon loads, the machine drives to B, and nothing is wrong: no line stands.
            Fighting("fight", "drive to", () => FightFrames.Mk2(cannonMs: 5_120).With(@"{ ""motor"": { ""goal"": [129, 97], ""outcome"": null } }").With(Whole)),
            Fighting("fight-heat", "Too hot for the laser: 52 of 60.", () => FightFrames.Mk2(heat: 52, cannonMs: 12_300).With(@"{ ""receiver"": { ""reach_percent"": 40 } }").With(Whole)),
            Fighting("fight-more", "Flank left", () => FightFrames.Mk2().With(Leads).With(Whole), then: stage => stage.Hud.Fight.MoreIsOpen = true),
            Fighting("fight-more-cold", "Flank left", () => FightFrames.Mk2().With(Leads).With(@"{ ""power"": ""off"", ""ecm"": ""off"" }").With(Whole), then: stage => stage.Hud.Fight.MoreIsOpen = true),
            Fighting("fight-jammer", "Jammer off", () => FightFrames.Mk2().With(@"{ ""ecm"": ""on"", ""lock"": null, ""lock_range_m"": null }").With(Whole), then: stage => stage.Hud.Fight.MoreIsOpen = true),
            Fighting("fight-concede", "red gives up the match", () => FightFrames.Mk2().With(Leads).With(Whole), then: stage =>
            {
                stage.Hud.Fight.MoreIsOpen = true;
                stage.Hud.Fight.Acts.Press(stage.Hud.Fight.Concede);
            }),
            Fighting("fight-places", "North Barn", () => FightFrames.Mk2().With(Whole), ground: () =>
            {
                var ground = FightFrames.Ground;
                ground["spots"] = JsonNode.Parse(ground["spots"].ToJson().TrimEnd(']') + @",{""letter"":""G"",""name"":""The Quarry"",""cell"":[60,60]},{""letter"":""H"",""name"":""South Gate"",""cell"":[90,20]}]");
                return ground;
            }, then: stage => stage.Hud.Fight.PlacesAreOpen = true),
            Fighting("fight-exit-center", "the mind of RA flies on", () => FightFrames.Mk2().With(Whole), then: stage => stage.Hud.Fight.Acts.Press(stage.Hud.Fight.Exit)),
            Fighting("fight-exit-bay", "the match ends", () => FightFrames.Mk2().With(FightFrames.Ship).With(Whole), then: stage => stage.Hud.Fight.Acts.Press(stage.Hud.Fight.Exit)),
            // The cannon hung on the arm that is gone: the space key goes to the laser.
            Fighting("fight-lost-gun", "lost", () => FightFrames.Mk2().With(Whole), then: stage => stage.Push("arena.cockpit", FightFrames.Mk2(heat: 52, hasCannon: false).With(Whole))),
            Fighting("fight-two-guns", "380", () => FightFrames.Tank),
            Fighting("fight-immobile", "The machine cannot move.", () => FightFrames.Mk2().With(@"{ ""immobile"": true, ""weapons_free"": false }").With(Whole)),
            Fighting("fight-neutral", "press again to fire on them", () =>
            {
                var frame = FightFrames.Mk2().With(Whole);
                frame["contacts"][0]["relation"] = JsonNode.FromString("neutral");
                return frame;
            }, then: stage =>
            {
                stage.Hud.Fight.Acts.Press(stage.Hud.Fight.Shoot(3));
            }),
            // The pointer is on the slot of the cannon, and the rule of the alert line stands under what it says.
            Fighting("fight-hint", "22 of 24 rounds", () => FightFrames.Mk2(heat: 52).With(@"{ ""lock"": null, ""lock_range_m"": null }").With(Whole), then: stage => ((TacSimFightSlotsView)stage.Hud.Fight.PartOf(TacSimFightPlace.Slots)).Bar.PointForTests(TacSimFight.GunId + "cannon")),
            Fighting("fight-refused", "FIRE refused", () => FightFrames.Mk2().With(Whole), then: stage =>
            {
                stage.Hud.Fight.Acts.Press(stage.Hud.Fight.Fire);
                stage.Push("arena.cockpit", FightFrames.Mk2().With(Whole).With(@"{ ""notices"": [{ ""kind"": ""refused"", ""text"": ""FIRE refused. The cannon has lost its line to BA: woods stand between you and the target at 140 m, and a shell does not go through them."" }] }"));
            }),
            Fighting("fight-line-lost", "Reconnecting", () => FightFrames.Mk2(heat: 52, cannonMs: 5_120).With(Whole), then: stage => stage.SetConnection(MushWsConnectionState.Reconnecting, 9.0)),
            // The fight goes on under the panel, and what cannot wait is said beside it.
            FightUnderPanel(),
            new ScreenPicture { Id = "fight-alerts", At = "StationWalk", Words = "The way is blocked.", Go = Ways(AllAlerts) },
        };

        /// <summary>The recorded tank has a lost track and a weak plate. Without them the line has what the picture is of.</summary>
        private const string Whole = @"{ ""sections"": [] }", Leads = @"{ ""leads"": true }";

        private static ScreenPicture Fighting(string id, string words, Func<JsonNode> frame, Func<JsonNode> ground = null, Action<ScreenStage> then = null)
        {
            Action<ScreenStage> sit = stage =>
            {
                InPod(stage);
                FightFrames.Sit(stage, frame(), ground?.Invoke() ?? FightFrames.Ground);
            };
            return new ScreenPicture { Id = id, Room = "simulator", At = "SimulatorArena", Words = words, Go = then == null ? Ways(sit) : Ways(sit, then) };
        }

        private static ScreenPicture FightUnderPanel()
        {
            var picture = Fighting("fight-beside-panel", "QUESTS, PLANS AND CHARTERS", () => FightFrames.Mk2(heat: 52).With(@"{ ""receiver"": { ""reach_percent"": 40 } }").With(Whole), then: stage => stage.Hud.QuestJournal.SetOpen(true));
            picture.At = "quests";
            return picture;
        }

        /// <summary>The room is a pod of the simulator center. The one that all three clients share says nothing of it, as a field does.</summary>
        private static void InPod(ScreenStage stage)
        {
            var room = stage.Parts["rooms"]["simulator"].Clone();
            room["ambient"]["tacsim"] = JsonNode.Parse(@"{ ""mode"": ""simulator"", ""room"": ""pod"", ""in_pod"": true, ""match_state"": ""running"", ""ai_fill"": 1, ""my_team"": ""red"" }");
            stage.Tell("room", room);
        }

        /// <summary>Every alert that there is, each on a line of its own, and the sentences of a second press.</summary>
        private static void AllAlerts(ScreenStage stage)
        {
            var board = KitBoard.Screen(stage, "A fight: each alert alone, and what a second press says");
            var desk = new TacSimKitDesk(_ => { }, () => null);
            var acts = new Dictionary<string, TacSimAct>
            {
                [TacSimFight.StartupId] = new TacSimAct { Id = "kit:startup", Label = "Startup", Cap = "Z", Command = "example", Kind = TacSimKitKind.Bright },
                [TacSimFight.GateId] = new TacSimAct { Id = "kit:gate", Label = "Hold fire", Cap = "F", Command = "example" },
                [TacSimFight.NextId] = new TacSimAct { Id = "kit:next", Label = "Next", Cap = "Tab", Command = "example" },
            };
            float[] foot = { 74f, 74f };
            void Line(int column, string words, bool isRed, TacSimAct act = null)
            {
                var line = new TacSimGoesOnLine(board, TacSimFonts.Base, desk);
                line.Show(new[] { new TacSimGoesOnRow { Words = words, IsRed = isRed, Act = act, IsWhole = true } });
                TacSimKitWords.Stand(line.Root, 32f + column * 784f, foot[column], TacSimGoesOnLine.Width, line.Height);
                foot[column] += line.Height + 8f;
            }
            foreach (var (frame, kind) in new (JsonNode, TacSimFightAlertKind)[]
            {
                (FightFrames.Mk2().With(@"{ ""power"": ""off"" }"), TacSimFightAlertKind.Power), (FightFrames.Mk2().With(@"{ ""power"": ""starting"" }"), TacSimFightAlertKind.Power),
                (FightFrames.Mk2().With(@"{ ""heat"": { ""heat"": 64, ""max"": 60, ""overheated"": true } }"), TacSimFightAlertKind.Heat), (FightFrames.Mk2(heat: 52), TacSimFightAlertKind.Heat),
                (FightFrames.Tank.With(@"{ ""heat"": { ""heat"": 52, ""max"": 60, ""overheated"": false } }"), TacSimFightAlertKind.Heat),
                (FightFrames.Mk2().With(@"{ ""immobile"": true }"), TacSimFightAlertKind.Move), (FightFrames.Mk2().With(@"{ ""immobile"": false, ""blocked"": true }"), TacSimFightAlertKind.Move),
                (FightFrames.Mk2().With(@"{ ""receiver"": { ""reach_percent"": 40 } }"), TacSimFightAlertKind.Jammed), (FightFrames.Tank.With(@"{ ""weapons_free"": false }"), TacSimFightAlertKind.HoldFire),
                (FightFrames.Mk2().With(@"{ ""lock"": ""2222222222222222"" }"), TacSimFightAlertKind.Target), (FightFrames.Tank, TacSimFightAlertKind.Armor),
                (Rounds(0), TacSimFightAlertKind.Empty), (Rounds(4), TacSimFightAlertKind.Low),
            })
            {
                var (read, guns) = (TacSimFightFrame.Read(frame), new TacSimGunNow.Memory());
                guns.Hear(read);
                var alert = TacSimFightState.Of(new TacSimFightState.Input { Frame = read, Guns = guns }).Alerts.First(one => one.Kind == kind);
                var act = alert.Act == null ? null : acts[alert.Act].Copy();
                if (kind == TacSimFightAlertKind.HoldFire) act.Label = "Free fire";
                Line(0, alert.Text, alert.IsBad, act);
            }
            foreach (string words in new[] { TacSimFightWords.LeavesCenter("RA"), TacSimFightWords.LeavesAndEnds + TacSimFightWords.NotScored, TacSimFightWords.LeavesOthers, TacSimFightWords.Leaves("RA"), TacSimFightWords.GivesUp("red"), TacSimFightWords.EndsForAll }) Line(1, words, isRed: true);
            Line(1, TacSimFightWords.IsNeutral("N1"), isRed: false);
            Line(1, TacSimFightWords.RuleWouldFire("N1"), isRed: false);
            Line(1, "Detachment changed; refresh the roster before ordering. ORDER refused: the squad that you named has another leader now, and orders go to the one who leads it.", isRed: true);
            Line(1, "Reconnecting. Next try in 9 s. Nothing can be sent until then.", isRed: true);
        }

        private static JsonNode Rounds(int cannon)
        {
            var frame = FightFrames.Mk2();
            frame["weapons"][0]["rounds"] = JsonNode.FromLong(cannon);
            return frame;
        }
    }
}
#endif
