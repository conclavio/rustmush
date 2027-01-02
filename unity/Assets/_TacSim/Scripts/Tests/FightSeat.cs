#if !UNITY_5_3_OR_NEWER
using System.Collections.Generic;
using NUnit.Framework;
using TacSim.Core;
using TacSim.Net;
using TacSim.UI;
using TacSim.World;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>A player at the controls of a machine in a fight, with the real parts of the left column and boxes in the other places.</summary>
    public abstract class FightSeat
    {
        private GameObject _root;
        private protected TacSimGameCoordinator Game;
        private protected readonly List<string> Sent = new List<string>();
        private protected TacSimHudController Hud => Game.Hud;
        private protected TacSimFight Fight => Hud.Fight;

        [SetUp]
        public void SitDown()
        {
            Time.unscaledTime = 100f;
            _root = new GameObject("FightSeat");
            Game = _root.AddComponent<TacSimGameCoordinator>();
            Game.EnsureSubsystems();
            Hud.ShowLoginOverlay(false);
            Game.ArenaStage.OnLiveCockpitVerbRequested += line =>
            {
                Sent.Add(line);
                Fight.HearSent(line);
            };
            Hud.HudSizeForTests = new Vector2(1600f, 900f);
            FightStandIn.Fill(Hud);
            Sent.Clear();
        }

        [TearDown]
        public void GetUp()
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
            Hud.FollowFight();
        }

        private protected void Push(JsonNode frame, JsonNode ground = null)
        {
            Game.ArenaStage.ApplyLiveCockpitFrame(frame);
            if (ground != null)
            {
                ground["match"] = frame["match"];
                Game.ArenaStage.ApplyLiveArenaMap(ground);
            }
            Hud.Stage = TacSimActiveStage.SimulatorArena;
            Tick();
        }
    }
}
#endif
