using System.Linq;
using TacSim.Core;
using TacSim.World;

namespace TacSim.Tests
{
    /// <summary>
    /// The frames of the ground that the server wrote (`mining_lode.rs`), by their names: of an ordinary site `ramp`, `ramp_status`, `rest`, `whole`, `run`, `run_status`, `ended`
    /// and `plan`, and of the trial site `ask` and `ask_status`. Each call gives a copy of its own. And those of a site of 512 cells.
    /// </summary>
    internal static class TacSimGroundFrames
    {
        internal static JsonNode Site(string name) => RecordedPortServer.InRepository("web/src/lib/fixtures/site/ground_site.json")[name];
        internal static JsonNode Trial(string name) => RecordedPortServer.InRepository("web/src/lib/fixtures/site/ground_trial.json")[name];
        internal static JsonNode Of512(string name) => JsonNode.Parse(TacSimEditModeTests.ReadRustFixtureJson($"site_map_512_{name}.json"));
        internal static JsonNode Refused => JsonNode.Parse(TacSimEditModeTests.ReadRustFixtureJson("site_map_refused.json"));

        internal static JsonNode Rig(this JsonNode frame, int slot = 1) => frame["site"]["rigs"].AsArray().Single(row => row.Int("slot") == slot);

        /// <summary>A rig board that has heard these rigs, and then this frame, at this second of the game.</summary>
        internal static TacSimRigBoard Board(JsonNode frame, double nowIc, params (int Slot, string State)[] rigs)
        {
            var board = new TacSimRigBoard { SiteOfShip = () => "ahuna_port" };
            board.ReadRoom(rigs, "#412");
            board.Clock.Read(nowIc, 0);
            if (frame != null) board.ReadMap(frame["site"], 0);
            return board;
        }
    }
}
