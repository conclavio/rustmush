#if UNITY_EDITOR || TACSIM_CATALOG_RUNNER
using System.Linq;
using TacSim.Core;
using TacSim.UI;

namespace TacSim.Tests
{
    /// <summary>The pictures of the filed sailing plan and of what is about to be filed.</summary>
    internal static partial class ScreenPictures
    {
        // A method, since the order of static fields over two files is not defined.
        private static ScreenPicture[] PlanPictures() => new[]
        {
            Sailing("sailing-plan", TacSimSailingPage.Plan, Take("port.fleet", "port_fleet_plan.json", "hulls"), "Sailing plan of the", "Sailing plan of the"),
            Sailing("sailing-plan-held", TacSimSailingPage.Plan, Take("port.fleet", "port_fleet_held.json", "hulls"), "Sailing plan of the", "Sailing plan of the"),
            Sailing("trade-journeys", TacSimSailingPage.Plan, stage =>
            {
                stage.Take("port.fleet", "port_fleet_under_way.json", "hulls");
                var hulls = stage.Server.Frames["port.fleet"]["hulls"];
                hulls["rows"].Add(RecordedPortServer.Sample("port_fleet_stopped.json")["hulls"]["rows"][0]);
                hulls["total"] = JsonNode.FromLong(hulls["rows"].Count);
            }, "Her passage stopped:", "The passage of the Passenger Moth"),
            Draft("sailing-draft", "port_plan.json", "Trade run"),
            Draft("sailing-draft-refused", "port_plan_refused.json", "Trade run"),
        };

        /// <summary>A run of orders that the player is about to file, and the server's check of it.</summary>
        private static ScreenPicture Draft(string id, string file, string words) => new ScreenPicture
        {
            Id = id, At = "trade Sailing", Words = words, Top = words,
            Go = Ways(Press(Board), Named("TradeTab_Sailing"), Named($"{TacSimSailingDesk.ViewsName}_{TacSimSailingPage.Plan}"), stage =>
            {
                var frame = RecordedPortServer.Sample(file);
                stage.Hud.PlanDraft.Add("Trade run", frame["orders"].AsArray().Select(row => $"+ship/order {row.Str("typed_text")}").ToList());
                stage.Hud.PlanDraft.Check();
                // The sample is of another ship than the one of the stage, and of another revision of its plan.
                frame["hull_id"] = JsonNode.FromString(stage.Hud.SailingPlan.HullId);
                if (stage.Hud.SailingPlan.Rev is long rev) frame["rev"] = JsonNode.FromLong(rev);
                frame["act"] = JsonNode.FromString("check");
                frame["filed"] = JsonNode.FromBool(false);
                stage.Push("port.plan", frame);
            }),
        };
    }
}
#endif
