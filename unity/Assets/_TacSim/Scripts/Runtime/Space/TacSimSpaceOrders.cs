using System;
using TacSim.Core;
using TacSim.Net;

namespace TacSim.Space
{
    /// <summary>
    /// What the player may order on the bridge, read from the `orders` of `space.cockpit` (doc 53 unit CL.8e,
    /// Q-53-1). The server answers each row with the check of the command itself, so a control asks for its line here
    /// and works nothing out by itself. The rows are described in `docs/interface/08-panel-feeds.md`, "What the
    /// reader may order". The web (`spaceOrders.ts`) and the terminal (`space_orders.rs`) hold the same rule, and all
    /// three read `web/src/lib/fixtures/space/bridge_orders.json` in their tests.
    /// </summary>
    public static class TacSimSpaceOrders
    {
        public const string NoSuchOrder = "There is no such order to give now.";

        private static readonly PortGateButton Open = new PortGateButton(true, true, null);
        /// <summary>No frame has come, or this one could not judge the order.</summary>
        private static readonly PortGateButton Unknown = PortGateButton.From(JsonNode.Null, "can_give");
        /// <summary>The frame has no such order: it makes no sense for the player now.</summary>
        private static readonly PortGateButton None = new PortGateButton(false, false, NoSuchOrder);

        /// <summary>The rows that stand for one whole line. The plain row of the same command says nothing of them.</summary>
        private static readonly string[] WholeLines = { "+helm/thrust 0", "+tac/lock off", "+helm/tow release" };
        /// <summary>These only read, so they have no row.</summary>
        private static readonly string[] Reads = { "+helm/status", "+tac/status", "+mine", "+mine/status" };

        /// <summary>Whether <paramref name="line"/> is an order of the bridge, which the rows answer for.</summary>
        public static bool IsOrder(string line)
        {
            string text = (line ?? string.Empty).TrimStart();
            return text.StartsWith("+helm/", StringComparison.Ordinal)
                || text.StartsWith("+tac/", StringComparison.Ordinal)
                || text.StartsWith("+mine/", StringComparison.Ordinal);
        }

        /// <summary>The control of one order. <paramref name="frame"/> is the last `space.cockpit`, or null.</summary>
        public static PortGateButton Gate(JsonNode frame, string line)
        {
            string[] words = (line ?? string.Empty).Split((char[])null, StringSplitOptions.RemoveEmptyEntries);
            string command = words.Length > 0 ? words[0] : string.Empty;
            string rest = words.Length > 1 ? string.Join(" ", words, 1, words.Length - 1) : string.Empty;
            if (Array.IndexOf(Reads, command) >= 0) return Open;
            var rows = frame != null && frame.IsObject ? frame["orders"] : JsonNode.Null;
            if (!rows.IsArray) return Unknown;
            // These two have their answer in `bridge`, and so no row.
            var bridge = frame["bridge"];
            if (command == "+helm/guidance" && (rest == "intercept" || rest == "match"))
                return bridge.IsObject ? PortGateButton.From(bridge, "can_" + rest) : None;
            if (command == "+helm/station" && rest == "off")
                return bridge.IsObject && bridge.Bool("assigned", false) ? Open : None;

            JsonNode row;
            string first = words.Length > 1 ? words[1] : string.Empty;
            if (command == "+helm/dock" && (first == "abort" || first == "tape" || first == "DOCK"))
                row = Row(rows, "+helm/dock abort");
            else if (Array.IndexOf(WholeLines, command + " " + rest) >= 0)
                row = Row(rows, command + " " + rest);
            else
                row = Row(rows, command) ?? (IsDerelict(frame, rest) ? Row(rows, command + " derelict") : null);
            if (row == null) return None;
            if (row["can_give"].Kind != JsonKind.Bool) return Unknown;
            if (row.Bool("can_give", false)) return Open;
            var lines = frame["order_refusals"];
            int at = row.Int("refusal", -1);
            string reason = lines.IsArray && at >= 0 && at < lines.Count ? lines[at].AsString() : null;
            return new PortGateButton(true, false, reason);
        }

        private static JsonNode Row(JsonNode rows, string order)
        {
            for (int i = 0; i < rows.Count; i++)
                if (rows[i].Str("order", string.Empty) == order) return rows[i];
            return null;
        }

        /// <summary>In a bubble `+helm/approach` and `+helm/dock` take a derelict and nothing else.</summary>
        private static bool IsDerelict(JsonNode frame, string id)
        {
            var contacts = frame["contacts"];
            for (int i = 0; contacts.IsArray && i < contacts.Count; i++)
            {
                if (contacts[i].Str("kind", string.Empty) == "derelict" &&
                    string.Equals(contacts[i].Str("id", string.Empty), id, StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }
    }
}
