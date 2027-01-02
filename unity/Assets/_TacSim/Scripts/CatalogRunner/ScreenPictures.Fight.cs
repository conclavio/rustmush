#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
namespace TacSim.Tests
{
    internal static partial class ScreenPictures
    {
        // ---- A fight on the ground: header, machine, map and view -------------------------------------------

        private static ScreenPicture[] FightPictures() => new[]
        {
            new ScreenPicture { Id = "cockpit-seat", Room = "simulator", At = "SimulatorArena", Words = "LIVE MATCH", Go = Ways(Seat) },
        };

        /// <summary>The player sits in a tank of the simulator.</summary>
        private static void Seat(ScreenStage stage)
        {
            stage.Push("arena.map", ScreenStage.Fixture("cockpit/arena_map.json"));
            stage.Push("arena.cockpit", ScreenStage.Fixture("cockpit/cockpit_frame.json"));
        }
    }
}
#endif
