#if !UNITY_5_3_OR_NEWER
using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>A player in a fight with the real cards of the orders, the squad and the drawer. What goes out to the server is in <see cref="Sent"/>.</summary>
    public abstract class TacSimFightCommandSeat
    {
        private GameObject _root;
        private protected TacSimGameCoordinator Game { get; private set; }
        private protected List<string> Sent { get; } = new List<string>();
        private protected TacSimHudController Hud => Game.Hud;
        private protected TacSimFight Fight => Hud.Fight;
        private protected TacSimOrderToMe ToMe => (TacSimOrderToMe)Fight.PartOf(TacSimFightPlace.Order);
        private protected TacSimSquadCard Squad => (TacSimSquadCard)Fight.PartOf(TacSimFightPlace.Squad);
        private protected TacSimRulesDrawer Drawer => (TacSimRulesDrawer)Fight.PartOf(TacSimFightPlace.Drawer);
        private protected TacSimCommandPalette Palette => Hud.CommandPalette;

        [SetUp]
        public void SetUp()
        {
            Time.unscaledTime = 100f;
            _root = new GameObject("FightCommand");
            Game = _root.AddComponent<TacSimGameCoordinator>();
            Game.EnsureSubsystems();
            Hud.ShowLoginOverlay(false);
            Game.ArenaStage.OnLiveCockpitVerbRequested += line =>
            {
                Sent.Add(line);
                Fight.HearSent(line);
            };
            Hud.HudSizeForTests = new Vector2(1600f, 900f);
            Sent.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            TacSimSecondPress.DropWaiting();
            Object.DestroyImmediate(_root);
            Time.unscaledTime = 0f;
        }

        private protected void Tick(float seconds = 0.02f)
        {
            Time.unscaledTime += seconds;
            ScreenStage.AMoment();
            Hud.LayOutChat();
            Hud.FollowHelm();
            Hud.FollowGround();
            Hud.FollowFight();
        }

        private protected void Push(JsonNode frame)
        {
            Game.ArenaStage.ApplyLiveCockpitFrame(frame);
            Tick();
        }

        private protected void Sit(JsonNode frame, bool hasGround = true)
        {
            FightStandIn.Fill(Hud);
            Game.ArenaStage.ApplyLiveCockpitFrame(frame);
            if (hasGround)
            {
                var ground = FightFrames.Ground;
                ground["match"] = frame["match"];
                Game.ArenaStage.ApplyLiveArenaMap(ground);
            }
            Hud.Stage = TacSimActiveStage.SimulatorArena;
            Palette.SetActiveStage(TacSimActiveStage.SimulatorArena);
            Tick();
            Tick(1.1f);
            Sent.Clear();
        }

        /// <summary>A line of the server, with its tag.</summary>
        private protected void Says(string line, string tag = "arena")
        {
            Fight.HearLine(TacSimLogLine.OfServer(tag, line, line));
            Tick();
        }

        private protected void LoseConnection()
        {
            const System.Reflection.BindingFlags hidden = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
            var ws = (MushWsClient)typeof(TacSimGameCoordinator).GetField("_ws", hidden).GetValue(Game);
            typeof(MushWsClient).GetProperty("State").SetValue(ws, MushWsConnectionState.Reconnecting);
            typeof(MushWsClient).GetField("_isConnected", hidden).SetValue(ws, false);
            typeof(MushWsClient).GetField("_hasAttemptedConnect", hidden).SetValue(ws, true);
            typeof(TacSimHudController).GetField("_boundWs", hidden).SetValue(Hud, ws);
            Assert.IsNotNull(Hud.WhyNothingGoes);
            Tick();
        }

        private protected static string[] Lines(string words) => words.Split('\n');
        /// <summary>A lead of `red-1` with RB and RC and of `red-2` with RD, under the callsign RA, with BA locked.</summary>
        private protected static JsonNode Lead(string change = "{}") => FightFrames.Mk2().With(@"{ ""leads"": true, ""callsign"": ""RA"", ""command"": { ""squads"": [{ ""id"": ""red-1"", ""units"": [""RB"", ""RC""] }, { ""id"": ""red-2"", ""units"": [""RD""] }], ""wingman"": null } }").With(change);

        private protected const string Prefix = "ORDER DT:7:2:1 ";

        /// <summary>A detachment of four: RA, which the player flies as Aster, two machines and one of another player.</summary>
        private protected static JsonNode Practice(int? leader = 1, string order = "null", string change = "{}") => FightFrames.Mk2().With($@"{{ ""callsign"": ""RA"", ""command"": null, ""leads"": true, ""detachment"": {{
            ""id"": ""7"", ""revision"": ""2"", ""term"": ""1"", ""leader_slot"": {(leader == null ? "null" : leader.ToString())}, ""all_order_prefill"": ""{Prefix}ALL "", ""my_order"": {order},
            ""wilco_command"": {(order == "null" ? "null" : @"""WILCO DT:7:2 3""")}, ""negative_command"": {(order == "null" ? "null" : @"""NEGATIVE DT:7:2 3""")},
            ""slots"": [{Slot(1, "RA", @"""Aster""")}, {Slot(2, "RB", "null")}, {Slot(3, "RC", @"""Margit Søndergaard-Achebe""")}, {Slot(4, "RD", "null")}] }} }}").With(change);

        private protected static string OrderOf(string objective, string response = null) => $@"{{ ""sequence"": ""3"", ""from"": ""Margit Søndergaard-Achebe"", ""objective"": ""{objective}"", ""response"": {(response == null ? "null" : $@"""{response}""")} }}";
        private static string Slot(int slot, string call, string pilot) => $@"{{ ""slot"": {slot}, ""callsign"": ""{call}"", ""pilot"": {pilot}, ""controller"": ""{(pilot == "null" ? "automated" : "player")}"", ""order_prefill"": ""{Prefix}{slot} "" }}";
    }
}
#endif
