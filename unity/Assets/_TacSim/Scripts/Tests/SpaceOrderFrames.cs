using System.Collections.Generic;
using TacSim.Core;
using TacSim.Space;
using TacSim.UI;
using UnityEngine;

namespace TacSim.Tests
{
    /// <summary>
    /// The orders of a `space.cockpit` for a test that is about something else. The server's own rows are in the
    /// samples of `web/src/lib/fixtures/space`.
    /// </summary>
    internal static class SpaceOrderFrames
    {
        private static readonly string[] Orders =
        {
            "+helm/station", "+helm/emcon", "+helm/decouple", "+helm/dock", "+helm/heading", "+helm/roll", "+helm/guidance",
            "+helm/thrust", "+helm/thrust 0", "+helm/burn", "+helm/autopilot", "+helm/approach", "+helm/resume", "+helm/match", "+helm/repair",
            "+helm/coolant", "+helm/submit", "+helm/run", "+helm/tow", "+helm/tow release", "+helm/dock abort", "+mine/ping",
            "+mine/stake", "+mine/contest", "+mine/laser", "+mine/drones", "+tac/scan", "+tac/lock", "+tac/lock off",
            "+tac/hail", "+tac/beam", "+tac/torp", "+tac/railgun", "+tac/pdc", "+tac/decoy"
        };

        /// <summary>
        /// The frame with every order on, but for those of <paramref name="refused"/>: off with that reason, or not
        /// there when it is null. A frame that has rows, or that is for nobody aboard, stays as it is.
        /// </summary>
        public static JsonNode WithOrders(this JsonNode frame, params (string order, string reason)[] refused)
        {
            if (frame.ContainsKey("orders") || frame.Bool("refused", false) || !frame.Bool("active", true)) return frame;
            var reasons = new Dictionary<string, string>();
            foreach (var (order, reason) in refused) reasons[order] = reason;
            JsonNode rows = JsonNode.NewArray(), lines = JsonNode.NewArray();
            foreach (string order in Orders)
            {
                bool off = reasons.TryGetValue(order, out string reason);
                if (off && reason == null) continue;
                var row = JsonNode.NewObject();
                row["order"] = JsonNode.FromString(order);
                row["can_give"] = JsonNode.FromBool(!off);
                if (off)
                {
                    row["refusal"] = JsonNode.FromLong(lines.Count);
                    lines.Add(JsonNode.FromString(reason));
                }
                rows.Add(row);
            }
            frame["orders"] = rows;
            frame["order_refusals"] = lines;
            return frame;
        }

        /// <summary>Every order refused with one reason: a wreck, or a person whose station gives none of them.</summary>
        public static JsonNode WithNoOrders(this JsonNode frame, string reason) =>
            frame.WithOrders(System.Array.ConvertAll(Orders, order => (order, reason)));

        public const string Wrecked = "Your ship is out of action.";
        public const string Dry = "The tanks are empty.";
        private static readonly string[] Burns =
        {
            "+helm/thrust", "+helm/burn", "+helm/autopilot", "+helm/approach", "+helm/match", "+helm/dock", "+helm/run"
        };

        /// <summary>
        /// Applies a frame with every order on, for a test that is about something else. As from the server, a wreck
        /// gives no orders and empty tanks give no burn.
        /// </summary>
        public static void ApplyCockpitWithOrders(this SpaceFlightController space, JsonNode frame)
        {
            if (frame.Bool("disabled", false) || frame.Int("hull_pct", 100) <= 0) frame.WithNoOrders(Wrecked);
            else if (frame.Int("delta_v_mps", 1) <= 0) frame.WithOrders(System.Array.ConvertAll(Burns, order => (order, Dry)));
            space.ApplyCockpitFeed(frame.WithOrders());
        }

        public static void ApplyBridgeWithOrders(this SpaceFlightController space, JsonNode frame) =>
            space.ApplyBridgeState(frame.WithOrders());

        /// <summary>Opens a docking session. A test without a cockpit frame gets one that allows it.</summary>
        public static void StartDockingWithOrders(this SpaceFlightController space, JsonNode session)
        {
            if (!space.HasOrderFrame) space.AllowOrders();
            space.StartDockingFromFeed(session);
        }

        /// <summary>Gives the HUD a space stage whose orders are all on.</summary>
        public static SpaceFlightController BindOpenSpaceStage(this TacSimHudController hud, GameObject root)
        {
            var space = root.AddComponent<SpaceFlightController>();
            space.BuildSpaceStage(null);
            hud.BindSpaceStage(space);
            space.AllowOrders();
            return space;
        }

        /// <summary>Every order is on, and nothing else is known.</summary>
        public static void AllowOrders(this SpaceFlightController space) => space.ApplyBridgeWithOrders(JsonNode.NewObject());
    }
}
